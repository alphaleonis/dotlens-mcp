using System.Globalization;
using DotLens.Infrastructure;

namespace DotLens.Tools.Shared;

/// <summary>
/// A diagnostic with the project that reported it.
/// </summary>
internal readonly record struct ReportedDiagnostic(Diagnostic Diagnostic, Project Project);

/// <summary>
/// A diagnostic as first reported, with the projects that report it.
/// </summary>
/// <param name="Compiling">The projects read that compile the diagnostic's file as a regular document.</param>
/// <param name="Group">The group of the reporting projects, or null when <paramref name="Compiling"/> is not empty.</param>
internal sealed record MergedDiagnostic(
   Diagnostic Diagnostic,
   string Message,
   List<ProjectId> Compiling,
   DiagnosticMerge.ProjectGroup? Group,
   HashSet<ProjectId> Projects);

/// <summary>
/// Merges the diagnostics that several projects report for the same source into one entry each, as the projects of a
/// multi-target project report for the file that each target framework compiles.
/// </summary>
internal static class DiagnosticMerge
{
   /// <summary>
   /// Returns the regular documents with the file path, one for each project that compiles the file.
   /// </summary>
   /// <remarks>
   /// The solution's document IDs for a path also name its additional documents, which are left out. Roslyn matches the
   /// path ignoring letter case, see
   /// <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Workspaces/Core/Portable/Workspace/Solution/SolutionState.CachingFilePathComparer.cs#L32">CachingFilePathComparer</see>.
   /// So the documents are filtered again by <see cref="PathUtils.PathComparison"/>, which
   /// <see cref="IReadOnlyWorkspace.TryGetDocumentAsync"/> uses.
   /// </remarks>
   public static IEnumerable<Document> GetDocumentsWithFilePath(Solution solution, string filePath) =>
      solution.GetDocumentIdsWithFilePath(filePath)
         .Select(solution.GetDocument)
         .OfType<Document>()
         .Where(document => string.Equals(document.FilePath, filePath, PathUtils.PathComparison));

   /// <summary>
   /// Returns one entry per <see cref="MergeKey"/>, in the order the keys were first reported.
   /// </summary>
   /// <param name="projectsRead">The projects whose diagnostics <paramref name="diagnostics"/> holds.</param>
   public static List<MergedDiagnostic> Merge(
      Solution solution, IEnumerable<ReportedDiagnostic> diagnostics, HashSet<ProjectId> projectsRead)
   {
      var compilingByPath = new Dictionary<string, List<ProjectId>>(PathUtils.PathComparer);
      var byKey = new Dictionary<MergeKey, MergedDiagnostic>();
      var merged = new List<MergedDiagnostic>();
      foreach (var (diagnostic, project) in diagnostics)
      {
         var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
         var lineSpan = diagnostic.Location.GetLineSpan();
         var compiling = lineSpan.IsValid ? CompilingProjects(lineSpan.Path) : [];
         var group = compiling.Count > 0 ? (ProjectGroup?)null : ProjectGroup.Of(project);
         var key = lineSpan.IsValid
            ? new MergeKey(diagnostic.Id, diagnostic.Severity, message, lineSpan.Path, diagnostic.Location.SourceSpan, group)
            : new MergeKey(diagnostic.Id, diagnostic.Severity, message, null, default, group);
         if (!byKey.TryGetValue(key, out var entry))
         {
            entry = new MergedDiagnostic(diagnostic, message, compiling, group, []);
            byKey.Add(key, entry);
            merged.Add(entry);
         }
         else if (string.CompareOrdinal(lineSpan.Path, entry.Diagnostic.Location.GetLineSpan().Path) < 0)
         {
            // Spellings that differ in case merge where the platform ignores case; the ordinal-least one is shown.
            var index = merged.IndexOf(entry);
            entry = entry with { Diagnostic = diagnostic };
            byKey[key] = entry;
            merged[index] = entry;
         }

         entry.Projects.Add(project.Id);
      }

      return merged;

      List<ProjectId> CompilingProjects(string path)
      {
         if (!compilingByPath.TryGetValue(path, out var compiling))
         {
            compiling = [.. GetDocumentsWithFilePath(solution, path).Select(d => d.Project.Id).Where(projectsRead.Contains)];
            compilingByPath.Add(path, compiling);
         }

         return compiling;
      }
   }

   /// <summary>
   /// Returns the names of the projects that report the diagnostic, ordered by name.
   /// </summary>
   /// <returns>
   /// The names, or null when every project read that could report the diagnostic does. Those are the projects that
   /// compile its file. For a diagnostic outside every regular document, such as one without a location or in generated
   /// code, they are the projects of its <see cref="ProjectGroup"/>.
   /// </returns>
   public static List<string>? ReportingProjectsUnlessAll(
      Solution solution, MergedDiagnostic merged, HashSet<ProjectId> projectsRead)
   {
      var couldReport = merged.Group is { } group
         ? projectsRead.Where(id => solution.GetProject(id) is { } project && ProjectGroup.Of(project) == group)
         : merged.Compiling;
      if (couldReport.All(merged.Projects.Contains))
         return null;

      return merged.Projects
         .Select(solution.GetProject)
         .OfType<Project>()
         .Select(project => project.Name)
         .Order(StringComparer.Ordinal)
         .ToList();
   }

   /// <summary>
   /// The projects loaded from one project file, one per target framework, or a single project that has no file.
   /// </summary>
   internal readonly record struct ProjectGroup(string? ProjectFile, ProjectId? ProjectWithoutFile)
   {
      public static ProjectGroup Of(Project project) =>
         project.FilePath is { } path ? new ProjectGroup(path, null) : new ProjectGroup(null, project.Id);
   }

   /// <summary>
   /// The identity of a diagnostic across projects: ID, severity, message, file path, span and project group.
   /// </summary>
   /// <remarks>
   /// File paths compare by <see cref="PathUtils.PathComparison"/>, as in <see cref="GetDocumentsWithFilePath"/>. A
   /// diagnostic without a source location has no path and an empty span. A diagnostic outside every regular document
   /// of the projects read keys on its project's <see cref="ProjectGroup"/>, so it merges only with the copies that the
   /// other frameworks of that project report.
   /// </remarks>
   private readonly record struct MergeKey(
      string Id, DiagnosticSeverity Severity, string Message, string? FilePath, TextSpan Span, ProjectGroup? Group)
   {
      public bool Equals(MergeKey other) =>
         Id == other.Id
         && Severity == other.Severity
         && Message == other.Message
         && string.Equals(FilePath, other.FilePath, PathUtils.PathComparison)
         && Span == other.Span
         && Group == other.Group;

      public override int GetHashCode() =>
         HashCode.Combine(
            Id, Severity, Message, FilePath is null ? 0 : PathUtils.PathComparer.GetHashCode(FilePath), Span, Group);
   }
}
