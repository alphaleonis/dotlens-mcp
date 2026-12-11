using System.Text;
using DotLens.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace DotLens.Tools.Refactoring;

/// <summary>
/// The file renames and moves of a code action, rewritten to a solution that the workspace can apply.
/// </summary>
/// <remarks>
/// A rename and a move become the removal of the old document and the addition of a new one. The old document is
/// removed from every target framework of its project file, because the project files cannot express a removal from
/// some of them.
/// </remarks>
internal sealed class FileMovePlan
{
   private readonly List<FileMove> _moves;
   private readonly List<string> _otherAddedPaths;

   private FileMovePlan(Solution solution, List<FileMove> moves, List<string> otherAddedPaths)
   {
      Solution = solution;
      _moves = moves;
      _otherAddedPaths = otherAddedPaths;
   }

   /// <summary>
   /// The code action's solution with its renames and moves rewritten.
   /// </summary>
   public Solution Solution { get; }

   /// <summary>
   /// Plans the renames and moves that <paramref name="newSolution"/> makes to <paramref name="oldSolution"/>.
   /// </summary>
   /// <remarks>
   /// A document is renamed when its name changes. It is moved when the same project gains a document with its name and
   /// text, and no other removed or added document of the project has both. The plan leaves every other removal and
   /// addition as it is.
   /// </remarks>
   public static async Task<FileMovePlan> CreateAsync(Solution oldSolution, Solution newSolution, CancellationToken cancellationToken)
   {
      var solution = newSolution;
      var moves = new List<FileMove>();
      var movedDocumentIds = new HashSet<DocumentId>();
      foreach (var changes in newSolution.GetChanges(oldSolution).GetProjectChanges())
      {
         foreach (var (oldDocument, newDocument) in RenamedDocuments(changes).Concat(await MovedDocumentsAsync(changes, cancellationToken)))
         {
            if (oldDocument.FilePath is not { } documentPath)
               continue;

            var oldPath = Path.GetFullPath(documentPath);
            var projectPath = newDocument.Project.FilePath;
            var newPath = projectPath is null ? null : DocumentChangePlan.WorkspaceAddedPath(newDocument, projectPath);
            var oldCopies = CopiesOf(solution, oldDocument, oldPath).Where(copy => oldSolution.ContainsDocument(copy.Id));
            solution = solution.RemoveDocuments([.. oldCopies.Select(copy => copy.Id)]);

            // One new document is enough, because DocumentChangePlan finds every target framework that compiles the file.
            if (moves.Any(move => move.IsSameAs(projectPath, oldPath, newPath)))
            {
               if (solution.ContainsDocument(newDocument.Id))
                  solution = solution.RemoveDocument(newDocument.Id);
               continue;
            }

            var text = await TextWithEncodingOfFileAsync(oldPath, oldDocument, newDocument, cancellationToken);
            var isRename = oldDocument.Id == newDocument.Id;
            var newId = isRename ? DocumentId.CreateNewId(newDocument.Project.Id) : newDocument.Id;
            if (isRename)
            {
               // The new document has no file path, as Roslyn's move leaves it. A case-only rename would otherwise
               // match the removed path, because GetDocumentIdsWithFilePath ignores case.
               solution = solution.AddDocument(newId, newDocument.Name, text, newDocument.Folders);
            }
            else
            {
               solution = solution.WithDocumentText(newId, text);
            }

            movedDocumentIds.Add(newId);
            if (projectPath is not null && newPath is not null)
            {
               var oldProjects = CopiesOf(oldSolution, oldDocument, oldPath).Select(copy => copy.Project.Id).ToHashSet();
               moves.Add(new FileMove(projectPath, oldPath, newPath, isRename, newId, oldProjects));
            }
         }
      }

      var otherAddedPaths =
         from changes in solution.GetChanges(oldSolution).GetProjectChanges()
         from id in changes.GetAddedDocuments()
         where !movedDocumentIds.Contains(id)
         let document = changes.NewProject.GetDocument(id)
         let path = document is { Project.FilePath: { } projectPath } ? DocumentChangePlan.WorkspaceAddedPath(document, projectPath) : null
         where path is not null
         select path;
      return new FileMovePlan(solution, moves, [.. otherAddedPaths]);
   }

   /// <summary>
   /// Refuses a rename or move that would overwrite a file or another file of the action, and a rename that would put
   /// the file in another directory.
   /// </summary>
   /// <exception cref="ToolException">A rename or move is refused.</exception>
   public void ThrowIfUnsafe(Func<string?, string> formatPath)
   {
      foreach (var move in _moves)
      {
         var (_, oldPath, newPath, isRename, _, _) = move;
         ToolException Refuse(string reason, string hint) => move.Refusal(formatPath, reason, hint);

         if (isRename && !PathUtils.PathComparer.Equals(Path.GetDirectoryName(oldPath), Path.GetDirectoryName(newPath)))
         {
            throw Refuse(
               "the project links the file from another directory, so the rename would also move it",
               "Rename the file on disk, edit the project file and call reload_solution.");
         }

         if (Path.Exists(newPath))
         {
            throw PathUtils.NameSameFile(oldPath, newPath)
               ? Refuse("the file system ignores letter case, so both paths name one file", "Rename the file on disk and call reload_solution.")
               : Refuse($"{formatPath(newPath)} already exists", "Rename or delete that file first.");
         }

         const string OnePathHint = "Rename or move the files on disk and call reload_solution.";
         if (_moves.FirstOrDefault(other => !PathUtils.NameSameFile(other.OldPath, oldPath) && PathUtils.NameSameFile(other.NewPath, newPath)) is { } conflict)
            throw Refuse($"the action also {conflict.Verb}s {formatPath(conflict.OldPath)} to that path", OnePathHint);
         if (_otherAddedPaths.Any(path => PathUtils.NameSameFile(path, newPath)))
            throw Refuse("the action also adds a file at that path", OnePathHint);
      }
   }

   /// <summary>
   /// Applies <see cref="Solution"/> to the workspace, after the checks of <see cref="ThrowIfUnsafe"/>.
   /// </summary>
   /// <remarks>
   /// It also refuses a rename or move that would change which target frameworks compile the file. That check needs
   /// MSBuild's evaluation of the project, which the workspace runs as it applies the change.
   /// </remarks>
   /// <returns>
   /// The result of
   /// <see cref="IWorkspace.ApplyChanges(Solution, Action{IReadOnlyDictionary{DocumentId, List{ProjectId}}}, CancellationToken)"/>.
   /// </returns>
   /// <exception cref="ToolException">
   /// A rename or move is refused, which writes nothing, or the workspace failed to apply the change.
   /// </exception>
   public bool ApplyTo(IWorkspace workspace, CancellationToken cancellationToken)
   {
      ThrowIfUnsafe(workspace.FormatPath);
      return workspace.ApplyChanges(Solution, compiling => ThrowIfFrameworksChange(compiling, workspace.FormatPath), cancellationToken);
   }

   /// <summary>
   /// Refuses a rename or move that would change which projects of the project file compile the file.
   /// </summary>
   /// <remarks>
   /// A file's name or folder often decides which target frameworks compile it, and the build can break when a
   /// framework gains or loses the file.
   /// </remarks>
   /// <param name="projectsCompilingAddedDocuments">
   /// The projects that would compile each added file, as <see cref="DocumentChangePlan.ProjectsCompilingAddedDocuments"/> holds them.
   /// </param>
   /// <exception cref="ToolException">A rename or move is refused.</exception>
   private void ThrowIfFrameworksChange(
      IReadOnlyDictionary<DocumentId, List<ProjectId>> projectsCompilingAddedDocuments, Func<string?, string> formatPath)
   {
      foreach (var move in _moves)
      {
         if (!projectsCompilingAddedDocuments.TryGetValue(move.NewDocumentId, out var newProjects))
            throw new InvalidOperationException($"No projects were planned to compile {move.NewPath}");
         if (move.OldProjects.SetEquals(newProjects))
            continue;

         throw move.Refusal(
            formatPath,
            $"it is compiled for {ProjectNames(move.OldProjects)} and would be compiled for {ProjectNames(newProjects)}",
            $"{(move.IsRename ? "Rename" : "Move")} the file on disk, edit the project file and call reload_solution.");
      }
   }

   private string ProjectNames(IEnumerable<ProjectId> projectIds) =>
      string.Join(", ", projectIds.Select(id => Solution.GetProject(id)?.Name ?? id.Id.ToString()).Order(StringComparer.Ordinal));

   private static IEnumerable<(Document Old, Document New)> RenamedDocuments(ProjectChanges changes) =>
      from id in changes.GetChangedDocuments()
      let oldDocument = changes.OldProject.GetDocument(id)
      let newDocument = changes.NewProject.GetDocument(id)
      where oldDocument is not null && newDocument is not null && oldDocument.Name != newDocument.Name
      select (oldDocument, newDocument);

   private static async Task<List<(Document Old, Document New)>> MovedDocumentsAsync(ProjectChanges changes, CancellationToken cancellationToken)
   {
      var removed = changes.GetRemovedDocuments().Select(changes.OldProject.GetDocument).OfType<Document>().ToList();
      var added = changes.GetAddedDocuments().Select(changes.NewProject.GetDocument).OfType<Document>().ToList();
      var pairs = new List<(Document Old, Document New)>();
      foreach (var oldDocument in removed)
      {
         foreach (var newDocument in added.Where(document => document.Name == oldDocument.Name))
         {
            var oldText = await oldDocument.GetTextAsync(cancellationToken);
            if (oldText.ContentEquals(await newDocument.GetTextAsync(cancellationToken)))
               pairs.Add((oldDocument, newDocument));
         }
      }

      return [.. pairs.Where(pair => pairs.Count(other => other.Old == pair.Old || other.New == pair.New) == 1)];
   }

   /// <summary>
   /// Returns the documents in <paramref name="solution"/> of the file of <paramref name="oldDocument"/>, in every
   /// project of its project file.
   /// </summary>
   private static IEnumerable<Document> CopiesOf(Solution solution, Document oldDocument, string filePath)
   {
      var project = oldDocument.Project;
      return solution.Projects
         .Where(other => other.Id == project.Id || (project.FilePath is not null && PathUtils.PathComparer.Equals(other.FilePath, project.FilePath)))
         .SelectMany(other => other.Documents)
         .Where(document => document.Id == oldDocument.Id
            || (document.FilePath is { } path && PathUtils.PathComparer.Equals(Path.GetFullPath(path), filePath)));
   }

   /// <summary>
   /// Returns the new document's text with an encoding that writes the bytes of the old file, apart from what the action edits.
   /// </summary>
   /// <remarks>
   /// The encoding comes from the file, because the encoding of a loaded text can have a byte order mark that the file
   /// lacks. The text comes from the file too, unless the action edits it, so an edit that sync_documents has not read
   /// is kept.
   /// </remarks>
   private static async Task<SourceText> TextWithEncodingOfFileAsync(
      string filePath, Document oldDocument, Document newDocument, CancellationToken cancellationToken)
   {
      var oldText = await oldDocument.GetTextAsync(cancellationToken);
      var newText = await newDocument.GetTextAsync(cancellationToken);
      byte[] bytes;
      try
      {
         bytes = await File.ReadAllBytesAsync(filePath, cancellationToken);
      }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
      {
         return newText;
      }

      // UTF-8 without a byte order mark would also read a file that has one, with the mark as a character.
      Encoding?[] encodings =
      [
         new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
         new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
         new UnicodeEncoding(bigEndian: false, byteOrderMark: true),
         new UnicodeEncoding(bigEndian: true, byteOrderMark: true),
         oldText.Encoding,
         Encoding.Latin1,
      ];
      foreach (var encoding in encodings.OfType<Encoding>())
      {
         var preamble = encoding.GetPreamble();
         if (!bytes.AsSpan().StartsWith(preamble))
            continue;

         var fileText = encoding.GetString(bytes.AsSpan(preamble.Length));
         if (bytes.AsSpan(preamble.Length).SequenceEqual(encoding.GetBytes(fileText)))
            return SourceText.From(newText.ContentEquals(oldText) ? fileText : newText.ToString(), encoding, newText.ChecksumAlgorithm);
      }

      throw new InvalidOperationException("Latin-1 did not round-trip the file's bytes");
   }

   /// <summary>
   /// A file that the action renames or moves.
   /// </summary>
   /// <param name="ProjectPath">The full path of the project file.</param>
   /// <param name="OldPath">The full path of the file.</param>
   /// <param name="NewPath">The full path where the workspace writes the new file.</param>
   /// <param name="IsRename">Whether the action renames the file. It moves the file otherwise.</param>
   /// <param name="NewDocumentId">The id of the document that the plan adds for the new file.</param>
   /// <param name="OldProjects">The projects of the project file that compile the file.</param>
   private sealed record FileMove(
      string ProjectPath, string OldPath, string NewPath, bool IsRename, DocumentId NewDocumentId, HashSet<ProjectId> OldProjects)
   {
      public string Verb => IsRename ? "rename" : "move";

      public ToolException Refusal(Func<string?, string> formatPath, string reason, string hint) => new(
         ErrorCodes.ApplyChangesFailed, $"Cannot {Verb} {formatPath(OldPath)} to {formatPath(NewPath)}: {reason}.", hint);

      public bool IsSameAs(string? projectPath, string oldPath, string? newPath) =>
         PathUtils.PathComparer.Equals(ProjectPath, projectPath)
         && PathUtils.PathComparer.Equals(OldPath, oldPath)
         && PathUtils.PathComparer.Equals(NewPath, newPath);
   }
}
