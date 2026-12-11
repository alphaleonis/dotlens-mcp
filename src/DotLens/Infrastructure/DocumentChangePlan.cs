using System.Xml;
using Microsoft.CodeAnalysis;

namespace DotLens.Infrastructure;

/// <summary>
/// Writes the document additions and removals of a change to the project files and the disk.
/// </summary>
/// <remarks>
/// <see cref="Create"/> decides every write before the workspace applies the change, and refuses a change that the
/// project files cannot express. MSBuild's evaluation of each workspace project, which is one target framework of its
/// project file, decides how a file is included.
///
/// A removal takes the file out of the Compile item that the project file lists it in, and deletes the file when no
/// other project still compiles it. A file that the SDK's default glob includes is deleted with no edit to the
/// project file.
///
/// The workspace writes an added file and lists it in the project file. When the project already includes the file,
/// as the SDK's default glob does, <see cref="Apply"/> takes that item out again, because MSBuild fails the build on
/// a duplicate Compile item.
/// </remarks>
internal sealed class DocumentChangePlan
{
   private const string RemovalHint =
      "Remove the document from every project that compiles it, or edit the project file and call reload_solution.";

   private const string AdditionHint = "Write the files and call reload_solution, or add them to the project file first.";

   private readonly Dictionary<string, ProjectFileEdit> _projectFileEdits;
   private readonly List<string> _filesToDelete;
   private readonly Func<string?, string> _formatPath;

   private DocumentChangePlan(
      List<DocumentId> removedDocumentIds,
      Dictionary<DocumentId, List<ProjectId>> projectsCompilingAddedDocuments,
      Dictionary<string, ProjectFileEdit> projectFileEdits,
      List<string> filesToDelete,
      Func<string?, string> formatPath)
   {
      RemovedDocumentIds = removedDocumentIds;
      ProjectsCompilingAddedDocuments = projectsCompilingAddedDocuments;
      _projectFileEdits = projectFileEdits;
      _filesToDelete = filesToDelete;
      _formatPath = formatPath;
   }

   /// <summary>
   /// The documents that the change removes. The workspace must not apply their removal.
   /// </summary>
   public IReadOnlyList<DocumentId> RemovedDocumentIds { get; }

   /// <summary>
   /// The projects that compile each file that the change adds, by the id of one document of the file. They have the
   /// same project file, and the change itself adds the file to one or more of them.
   /// </summary>
   public IReadOnlyDictionary<DocumentId, List<ProjectId>> ProjectsCompilingAddedDocuments { get; }

   /// <summary>
   /// The project files that <see cref="Apply"/> edits and the files that it deletes.
   /// </summary>
   public IEnumerable<string> FilesItWrites => _projectFileEdits.Keys.Concat(_filesToDelete);

   /// <summary>
   /// Plans the document changes that <paramref name="newSolution"/> makes to <paramref name="oldSolution"/>.
   /// </summary>
   /// <param name="evaluationBudget">The time that all MSBuild evaluations of the plan share.</param>
   /// <exception cref="ToolException">A change cannot be written to the project files. Nothing was written then.</exception>
   /// <exception cref="OperationCanceledException">
   /// The cancellation token was canceled. Nothing was written then.
   /// </exception>
   public static DocumentChangePlan Create(
      Solution oldSolution,
      Solution newSolution,
      Func<string?, string> formatPath,
      TimeSpan evaluationBudget,
      CancellationToken cancellationToken)
   {
      var evaluatedItems = new EvaluatedCompileItems(evaluationBudget, cancellationToken);
      var removedDocumentIds = new List<DocumentId>();
      var projectsCompilingAddedDocuments = new Dictionary<DocumentId, List<ProjectId>>();
      var projectFileEdits = new Dictionary<string, ProjectFileEdit>(PathUtils.PathComparer);
      var filesToDelete = new List<string>();

      ProjectFileEdit EditOf(string projectPath, Func<string, ToolException> refuse)
      {
         if (projectFileEdits.TryGetValue(projectPath, out var edit))
            return edit;

         try
         {
            edit = new ProjectFileEdit(projectPath, ProjectFileCompileItems.Read(projectPath));
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
         {
            throw refuse($"the project file could not be read: {ex.Message}");
         }

         projectFileEdits[projectPath] = edit;
         return edit;
      }

      var projectChanges = newSolution.GetChanges(oldSolution).GetProjectChanges().ToList();
      foreach (var documentId in projectChanges.SelectMany(pc => pc.GetRemovedDocuments()))
      {
         removedDocumentIds.Add(documentId);
         var document = oldSolution.GetDocument(documentId)
            ?? throw new InvalidOperationException($"Removed document {documentId} is not in the old solution");
         if (document.FilePath is not { } documentPath)
            continue;

         var filePath = Path.GetFullPath(documentPath);
         var project = document.Project;
         ToolException Refuse(string reason) => new(
            ErrorCodes.ApplyChangesFailed,
            $"Cannot remove {formatPath(filePath)} from project {project.Name}: {reason}.",
            RemovalHint);

         if (project.FilePath is not { } projectPath)
            throw Refuse("the project has no project file");

         var remainingProjects = newSolution.GetDocumentIdsWithFilePath(documentPath)
            .Select(id => newSolution.GetProject(id.ProjectId))
            .OfType<Project>()
            .ToList();
         if (remainingProjects.FirstOrDefault(p => PathUtils.PathComparer.Equals(p.FilePath, projectPath)) is { } sameProjectFile)
         {
            throw Refuse(sameProjectFile.Id == project.Id
               ? "the change adds it to the project again"
               : $"project {sameProjectFile.Name} has the same project file and still compiles it");
         }

         var edit = EditOf(projectPath, Refuse);
         var itemsOfFile = Evaluate(evaluatedItems, project, reuse: true, Refuse)
            .Where(item => PathUtils.PathComparer.Equals(item.FullPath, filePath))
            .ToList();

         if (itemsOfFile.Count == 0)
            throw Refuse("MSBuild's evaluation of the project does not include it");
         if (itemsOfFile.Any(item => !item.IsFromSdkDefaultGlob && !PathUtils.PathComparer.Equals(item.DefiningProjectFullPath, projectPath)))
            throw Refuse("a file that the project imports includes it");

         // An item that the project file defines but does not list literally comes from a wildcard or a property.
         var definedByProjectFile = itemsOfFile.Any(item => PathUtils.PathComparer.Equals(item.DefiningProjectFullPath, projectPath));
         var listing = edit.Original.Find(filePath);
         bool includedByWildcard;
         switch (listing)
         {
            case CompileItemListing.Listed:
               edit.RemovedFiles.Add(filePath);
               includedByWildcard = itemsOfFile.Any(item => item.IsFromSdkDefaultGlob);
               break;
            case CompileItemListing.ListedWithOtherFiles:
               throw Refuse("the project file lists it in one Compile item with other files");
            case CompileItemListing.NotListed when definedByProjectFile && edit.Original.HasUnresolvedIncludes:
               throw Refuse("the project file has a Compile item that DotLens cannot evaluate");
            case CompileItemListing.NotListed:
               includedByWildcard = true;
               break;
            default:
               throw new InvalidOperationException($"Unexpected value: {listing}");
         }

         if (includedByWildcard && remainingProjects.Count > 0)
            throw Refuse($"the project includes it by a wildcard, and project {remainingProjects[0].Name} still compiles it");

         if (remainingProjects.Count == 0 && !filesToDelete.Contains(filePath, PathUtils.PathComparer))
            filesToDelete.Add(filePath);
      }

      var additionsByProjectPath = projectChanges
         .Where(pc => pc.NewProject.FilePath is not null && pc.GetAddedDocuments().Any())
         .GroupBy(pc => pc.NewProject.FilePath ?? "", PathUtils.PathComparer);
      foreach (var additions in additionsByProjectPath)
      {
         var projectName = additions.First().NewProject.Name;
         ToolException Refuse(string reason) => new(
            ErrorCodes.ApplyChangesFailed, $"Cannot add documents to project {projectName}: {reason}.", AdditionHint);

         var edit = EditOf(additions.Key, Refuse);
         PlanAdditions(newSolution, additions.Key, [.. additions], edit, evaluatedItems, projectsCompilingAddedDocuments, formatPath, Refuse);
      }

      foreach (var changes in projectChanges.Where(ChangesReferences))
      {
         if (changes.NewProject.FilePath is { } projectPath && projectFileEdits.TryGetValue(projectPath, out var edit))
            edit.HasReferenceChanges = true;
      }

      return new DocumentChangePlan(removedDocumentIds, projectsCompilingAddedDocuments, projectFileEdits, filesToDelete, formatPath);
   }

   /// <summary>
   /// Writes the planned changes after the workspace applied the rest of the change.
   /// </summary>
   /// <remarks>
   /// Every write runs even when an earlier one fails, so the result names each file that could not be written.
   /// </remarks>
   /// <param name="snapshot">The files before the workspace applied the change.</param>
   /// <returns>
   /// Each file that could not be written, as the formatPath of <see cref="Create"/> formats it, with the reason.
   /// </returns>
   public List<string> Apply(FileSnapshot snapshot)
   {
      var failures = new List<string>();
      foreach (var edit in _projectFileEdits.Values)
         Try(edit.ProjectPath, () => edit.Write(snapshot.BytesOf(edit.ProjectPath)));
      foreach (var filePath in _filesToDelete)
         Try(filePath, () => File.Delete(filePath));

      return failures;

      void Try(string path, Action write)
      {
         try
         {
            write();
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
         {
            failures.Add($"{_formatPath(path)} ({ex.Message})");
         }
      }
   }

   /// <summary>
   /// Decides which Compile items that the workspace adds for the documents are duplicates to take out again, and which
   /// projects then compile each document's file.
   /// </summary>
   /// <remarks>
   /// MSBuild includes only files that exist, so each added file that is missing gets a placeholder while the projects
   /// are evaluated, as <see cref="EvaluationPlaceholders"/> describes. The placeholders are deleted before the method
   /// returns.
   /// </remarks>
   private static void PlanAdditions(
      Solution newSolution,
      string projectPath,
      List<ProjectChanges> additions,
      ProjectFileEdit edit,
      EvaluatedCompileItems evaluatedItems,
      Dictionary<DocumentId, List<ProjectId>> projectsCompilingAddedDocuments,
      Func<string?, string> formatPath,
      Func<string, ToolException> refuse)
   {
      var addedByFilePath = new Dictionary<string, List<DocumentId>>(PathUtils.PathComparer);
      foreach (var changes in additions)
      {
         foreach (var documentId in changes.GetAddedDocuments())
         {
            if (newSolution.GetDocument(documentId) is not { } document || WorkspaceAddedPath(document, projectPath) is not { } filePath)
               continue;
            if (edit.Original.Find(filePath) != CompileItemListing.NotListed)
               throw refuse($"the project file already lists {formatPath(filePath)}");

            if (!addedByFilePath.TryGetValue(filePath, out var added))
               addedByFilePath[filePath] = added = [];
            added.Add(documentId);
         }
      }

      if (addedByFilePath.Count == 0)
         return;

      var siblings = newSolution.Projects.Where(p => PathUtils.PathComparer.Equals(p.FilePath, projectPath)).ToList();
      var includedBefore = new Dictionary<ProjectId, HashSet<string>>();
      var projectDirectory = Path.GetDirectoryName(projectPath) ?? throw refuse("the project file has no directory");
      using (var placeholders = EvaluationPlaceholders.Create(projectDirectory, addedByFilePath.Keys, refuse, formatPath))
      {
         foreach (var sibling in siblings)
         {
            includedBefore[sibling.Id] = Evaluate(evaluatedItems, sibling, reuse: false, refuse)
               .Select(item => item.FullPath)
               .ToHashSet(PathUtils.PathComparer);
         }

         placeholders.Delete();
      }

      foreach (var (filePath, added) in addedByFilePath)
      {
         if (added.All(id => includedBefore[id.ProjectId].Contains(filePath)))
         {
            edit.DuplicateFiles.Add(filePath);
            projectsCompilingAddedDocuments[added[0]] = [.. siblings.Select(s => s.Id).Where(id => includedBefore[id].Contains(filePath))];
            continue;
         }

         // The workspace's item has no condition, so it reaches every target framework of the project file.
         if (siblings.FirstOrDefault(s => includedBefore[s.Id].Contains(filePath)) is { } includingSibling)
         {
            throw refuse($"{formatPath(filePath)} needs a Compile item, but project {includingSibling.Name} already includes it, "
               + "so its build would report NETSDK1022");
         }

         edit.ListedOnceFiles.Add(filePath);
         projectsCompilingAddedDocuments[added[0]] = [.. siblings.Select(s => s.Id)];
      }
   }

   /// <summary>
   /// Returns whether the change adds or removes a reference, which MSBuildWorkspace writes to the project file.
   /// </summary>
   internal static bool ChangesReferences(ProjectChanges changes) =>
      changes.GetAddedMetadataReferences().Any() || changes.GetRemovedMetadataReferences().Any()
      || changes.GetAddedProjectReferences().Any() || changes.GetRemovedProjectReferences().Any()
      || changes.GetAddedAnalyzerReferences().Any() || changes.GetRemovedAnalyzerReferences().Any();

   /// <summary>
   /// Returns the full path where MSBuildWorkspace writes an added document, or null for a language that it does not
   /// add files for. MSBuildWorkspace builds the path from the document's folders and name, and ignores its file path.
   /// </summary>
   /// <remarks>
   /// https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Workspaces/MSBuild/Core/MSBuild/MSBuildWorkspace.cs#L476-L495
   /// </remarks>
   internal static string? WorkspaceAddedPath(Document document, string projectPath)
   {
      var extension = document.Project.Language switch
      {
         LanguageNames.CSharp => ".cs",
         LanguageNames.VisualBasic => ".vb",
         _ => null,
      };
      if (extension is null || Path.GetDirectoryName(projectPath) is not { } projectDirectory)
         return null;

      var fileName = Path.ChangeExtension(document.Name, extension);
      var relativePath = document.Folders.Count > 0 ? Path.Combine(Path.Combine([.. document.Folders]), fileName) : fileName;
      return Path.GetFullPath(Path.Combine(projectDirectory, relativePath));
   }

   private static IReadOnlyList<EvaluatedCompileItem> Evaluate(
      EvaluatedCompileItems evaluatedItems, Project project, bool reuse, Func<string, ToolException> refuse)
   {
      try
      {
         return evaluatedItems.Get(project, reuse);
      }
      catch (ProjectEvaluationException ex)
      {
         var refusal = refuse("MSBuild could not evaluate the project");
         throw new ToolException(refusal.Code, refusal.Message, refusal.Hint, ex.Message);
      }
   }

   /// <summary>
   /// The planned edit of one project file: the items that removed documents leave, and the items that the workspace
   /// adds for files the project already includes.
   /// </summary>
   private sealed class ProjectFileEdit(string projectPath, ProjectFileCompileItems original)
   {
      public string ProjectPath { get; } = projectPath;

      /// <summary>
      /// The project file before the workspace applied the change.
      /// </summary>
      public ProjectFileCompileItems Original { get; } = original;

      public List<string> RemovedFiles { get; } = [];

      public List<string> DuplicateFiles { get; } = [];

      /// <summary>
      /// The added files that the workspace lists once per target framework that adds them, and that need one item.
      /// </summary>
      public List<string> ListedOnceFiles { get; } = [];

      /// <summary>
      /// Whether the change adds or removes references of the project.
      /// </summary>
      public bool HasReferenceChanges { get; set; }

      /// <summary>
      /// Takes the planned items out of the project file.
      /// </summary>
      /// <remarks>
      /// The workspace reformats a project file that it saves, which it does for an added file or a changed reference.
      /// When the duplicate items are its only edits, the planned items are taken out of the bytes before that save.
      /// Otherwise, when the workspace saved the file, the text gets the original's line endings back, since the workspace
      /// writes the platform's.
      /// </remarks>
      /// <param name="bytesBeforeWorkspace">The project file's bytes before the workspace applied the change.</param>
      public void Write(byte[] bytesBeforeWorkspace)
      {
         var currentBytes = File.ReadAllBytes(ProjectPath);
         var workspaceSaved = DuplicateFiles.Count > 0 || ListedOnceFiles.Count > 0 || HasReferenceChanges;
         var undoesWorkspaceSave = DuplicateFiles.Count > 0 && ListedOnceFiles.Count == 0 && !HasReferenceChanges;
         var items = ProjectFileCompileItems.Parse(ProjectPath, undoesWorkspaceSave ? bytesBeforeWorkspace : currentBytes);
         var text = undoesWorkspaceSave
            ? items.TextWithout(RemovedFiles)
            : items.TextWithout([.. RemovedFiles, .. DuplicateFiles], ListedOnceFiles);
         if (workspaceSaved && !undoesWorkspaceSave)
            text = Original.WithLineEndingsOfThis(text);
         var bytes = items.Encode(text);
         if (!bytes.AsSpan().SequenceEqual(currentBytes))
            File.WriteAllBytes(ProjectPath, bytes);
      }
   }
}
