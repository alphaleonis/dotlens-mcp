using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;
using DotLens.Infrastructure;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using ModelContextProtocol.Server;

namespace DotLens.Tools.Analysis;

#region Response Types

/// <summary>
/// A single diagnostic entry with location.
/// </summary>
public record DiagnosticEntry
{
   [Description("Diagnostic code (e.g., CS0103, CA2007).")]
   public required string Id { get; init; }

   [Description("Severity level: error, warning, info, or hidden.")]
   public required DiagnosticSeverityDto Severity { get; init; }

   [Description("Human-readable diagnostic message.")]
   public required string Message { get; init; }

   [Description("Source location of the diagnostic.")]
   public required SourceSpan Location { get; init; }

   [Description("""
      Projects that report the diagnostic, e.g. MyLib(net8.0). Present only when a project read that compiles its file
      does not report it. For a diagnostic outside the source files, only the other target frameworks of its project count.
      """)]
   [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
   public IReadOnlyList<string>? Projects { get; init; }
}

/// <summary>
/// Result from GetDiagnostics tool.
/// </summary>
public record GetDiagnosticsResponse
{
   [Description("Number of error-level diagnostics.")]
   public required int ErrorCount { get; init; }

   [Description("Number of warning-level diagnostics.")]
   public required int WarningCount { get; init; }

   [Description("List of diagnostics found.")]
   public required IReadOnlyList<DiagnosticEntry> Diagnostics { get; init; }
}

#endregion

/// <summary>
/// Get compiler errors, warnings, and info messages.
/// </summary>
[McpServerToolType]
[DotLensWorkerTool]
public class GetDiagnosticsTool
{
   private static readonly string[] SuggestedNextToolsWithDiagnostics = ["get_code_actions for a diagnostic to see available fixes", "apply_code_action to apply a fix automatically"];
   private static readonly string[] SuggestedNextToolsNoDiagnostics = ["No diagnostics found - solution is healthy"];
   private static readonly string[] SuggestedNextToolsWithLoadWarning =
      ["reload_solution after dotnet restore, so every project resolves its framework references"];

   private readonly IReadOnlyWorkspace _workspaceManager;

   public GetDiagnosticsTool(IReadOnlyWorkspace workspaceManager)
   {
      _workspaceManager = workspaceManager;
   }

   [McpServerTool(Name = "get_diagnostics", ReadOnly = true, OpenWorld = false)]
   [Description("Get compiler errors, warnings, and info messages. Set includeAnalyzers=true for code analysis rules (CA* codes).")]
   public async Task<ToolResult<GetDiagnosticsResponse>> GetDiagnosticsAsync(
      [Description("Path to specific file. Omit for all files.")]
      string? filePath = null,
      [Description("Path to specific project.")]
      string? projectPath = null,
      [Description("Filter by severity level.")]
      DiagnosticSeverityDto? severity = null,
      [Description("Filter by diagnostic ID pattern. Supports wildcards: * (any chars), ? (single char). Examples: CA*, CS0*, IDE????")]
      string? idPattern = null,
      [Description("Include hidden diagnostics.")]
      bool includeHidden = false,
      [Description("Include analyzer diagnostics (CA* codes). Slower but more thorough.")]
      bool includeAnalyzers = false,
      CancellationToken cancellationToken = default)
   {
      var solution = _workspaceManager.EnsureSolutionLoaded();

      List<ProjectDiagnostic> allDiagnostics;
      var projectsRead = new HashSet<ProjectId>();
      if (!string.IsNullOrEmpty(filePath))
         allDiagnostics = await CollectFileDiagnosticsAsync(solution, filePath, includeAnalyzers, projectsRead, cancellationToken);
      else if (!string.IsNullOrEmpty(projectPath))
         allDiagnostics = await CollectProjectDiagnosticsAsync(
            solution, projectPath, includeAnalyzers, projectsRead, cancellationToken);
      else
         allDiagnostics = await CollectSolutionDiagnosticsAsync(solution, includeAnalyzers, projectsRead, cancellationToken);

      return BuildResult(solution, allDiagnostics, projectsRead, severity, idPattern, includeHidden, LoadWarningFor(projectsRead));
   }

   /// <returns>The load warnings of the projects read, joined, or null when they have none.</returns>
   /// <remarks>
   /// The filters do not apply to them, because each says that diagnostics of its project are missing.
   /// </remarks>
   private string? LoadWarningFor(HashSet<ProjectId> projectsRead)
   {
      var messages = _workspaceManager.LoadWarnings
         .Where(w => w.ProjectId is { } projectId && projectsRead.Contains(projectId))
         .Select(w => w.Message)
         .ToList();
      return messages.Count > 0 ? string.Join(" ", messages) : null;
   }

   /// <summary>
   /// Reads the file's document in every project that compiles it, one per target framework of a multi-target project.
   /// </summary>
   private async Task<List<ProjectDiagnostic>> CollectFileDiagnosticsAsync(
      Solution solution,
      string filePath,
      bool includeAnalyzers,
      HashSet<ProjectId> projectsRead,
      CancellationToken cancellationToken)
   {
      var document = await _workspaceManager.TryGetDocumentAsync(filePath, cancellationToken);
      if (document?.FilePath is not { } documentPath)
      {
         throw new ToolException(
            ErrorCodes.FileNotInSolution,
            $"File not found in solution: {filePath}",
            "Check the file path or reload the solution");
      }

      var diagnostics = new List<ProjectDiagnostic>();
      foreach (var copy in GetDocumentsWithFilePath(solution, documentPath))
      {
         cancellationToken.ThrowIfCancellationRequested();
         projectsRead.Add(copy.Project.Id);

         var semanticModel = await copy.GetSemanticModelAsync(cancellationToken);
         if (semanticModel == null)
            continue;

         Add(diagnostics, copy.Project, semanticModel.GetDiagnostics(cancellationToken: cancellationToken));
         if (includeAnalyzers)
            Add(diagnostics, copy.Project, await GetAnalyzerDiagnosticsAsync(copy.Project, semanticModel, cancellationToken));
      }

      return diagnostics;
   }

   /// <summary>
   /// Reads every project loaded from the project file, one per target framework of a multi-target project.
   /// </summary>
   private static async Task<List<ProjectDiagnostic>> CollectProjectDiagnosticsAsync(
      Solution solution,
      string projectPath,
      bool includeAnalyzers,
      HashSet<ProjectId> projectsRead,
      CancellationToken cancellationToken)
   {
      var projects = solution.Projects.Where(p => string.Equals(p.FilePath, projectPath, PathUtils.PathComparison)).ToList();
      if (projects.Count == 0)
      {
         throw new ToolException(
            ErrorCodes.ProjectNotFound,
            $"Project not found: {projectPath}",
            "Check the project path or use get_project_structure to list available projects");
      }

      var diagnostics = new List<ProjectDiagnostic>();
      foreach (var project in projects)
         await AddProjectDiagnosticsAsync(project, includeAnalyzers, diagnostics, projectsRead, cancellationToken);

      return diagnostics;
   }

   private static async Task<List<ProjectDiagnostic>> CollectSolutionDiagnosticsAsync(
      Solution solution,
      bool includeAnalyzers,
      HashSet<ProjectId> projectsRead,
      CancellationToken cancellationToken)
   {
      var diagnostics = new List<ProjectDiagnostic>();
      foreach (var project in solution.Projects)
         await AddProjectDiagnosticsAsync(project, includeAnalyzers, diagnostics, projectsRead, cancellationToken);

      return diagnostics;
   }

   private static async Task AddProjectDiagnosticsAsync(
      Project project,
      bool includeAnalyzers,
      List<ProjectDiagnostic> diagnostics,
      HashSet<ProjectId> projectsRead,
      CancellationToken cancellationToken)
   {
      cancellationToken.ThrowIfCancellationRequested();
      projectsRead.Add(project.Id);

      var compilation = await project.GetCompilationAsync(cancellationToken);
      if (compilation == null)
         return;

      Add(diagnostics, project, compilation.GetDiagnostics(cancellationToken));
      if (includeAnalyzers)
         Add(diagnostics, project, await GetAnalyzerDiagnosticsAsync(project, compilation, cancellationToken));
   }

   private static void Add(List<ProjectDiagnostic> diagnostics, Project project, ImmutableArray<Diagnostic> reported)
   {
      foreach (var diagnostic in reported)
         diagnostics.Add(new ProjectDiagnostic(diagnostic, project));
   }

   /// <summary>
   /// Returns the regular documents with the file path, one for each project that compiles the file.
   /// </summary>
   /// <remarks>
   /// The solution's document IDs for a path also name its additional documents, which are left out. Roslyn matches the
   /// path ignoring letter case (see <see cref="ReferenceSearch.HaveSameDeclaration"/>), so the documents are filtered
   /// again by <see cref="PathUtils.PathComparison"/>, which <see cref="IReadOnlyWorkspace.TryGetDocumentAsync"/> uses.
   /// </remarks>
   private static IEnumerable<Document> GetDocumentsWithFilePath(Solution solution, string filePath) =>
      solution.GetDocumentIdsWithFilePath(filePath)
         .Select(solution.GetDocument)
         .OfType<Document>()
         .Where(document => string.Equals(document.FilePath, filePath, PathUtils.PathComparison));

   /// <remarks>
   /// The filters apply before the merge. The cap and the counts apply after it, so they count a merged entry once.
   /// </remarks>
   private ToolResult<GetDiagnosticsResponse> BuildResult(
      Solution solution,
      List<ProjectDiagnostic> allDiagnostics,
      HashSet<ProjectId> projectsRead,
      DiagnosticSeverityDto? severity,
      string? idPattern,
      bool includeHidden,
      string? loadWarning)
   {
      var idMatcher = new GlobMatcher(idPattern);

      var filteredDiagnostics = allDiagnostics
         .Where(d => severity == null || d.Diagnostic.Severity == ToRoslynSeverity(severity.Value))
         .Where(d => includeHidden || d.Diagnostic.Severity != DiagnosticSeverity.Hidden)
         .Where(d => idMatcher.IsMatch(d.Diagnostic.Id));

      var diagnosticList = new List<DiagnosticEntry>();
      int errorCount = 0;
      int warningCount = 0;

      foreach (var merged in Merge(solution, filteredDiagnostics, projectsRead).Take(_workspaceManager.MaxDiagnostics))
      {
         var d = merged.Diagnostic;
         var dtoSeverity = d.Severity.ToDtoSeverity();

         if (dtoSeverity == DiagnosticSeverityDto.Error)
            errorCount++;
         else if (dtoSeverity == DiagnosticSeverityDto.Warning)
            warningCount++;

         diagnosticList.Add(new DiagnosticEntry
         {
            Id = d.Id,
            Severity = dtoSeverity,
            Message = merged.Message,
            Location = d.Location.GetLineSpan().ToSourceSpan(_workspaceManager.SolutionPath, _workspaceManager.UseAbsolutePaths),
            Projects = ReportingProjectsUnlessAll(solution, merged, projectsRead)
         });
      }

      return ToolResult.Create(
         new GetDiagnosticsResponse
         {
            ErrorCount = errorCount,
            WarningCount = warningCount,
            Diagnostics = diagnosticList
         },
         loadWarning is not null ? SuggestedNextToolsWithLoadWarning
            : errorCount > 0 || warningCount > 0 ? SuggestedNextToolsWithDiagnostics
            : SuggestedNextToolsNoDiagnostics,
         diagnosticList.Count,
         diagnosticList.Count,
         warning: loadWarning);
   }

   /// <summary>
   /// Returns one entry per <see cref="MergeKey"/>, in the order the keys were first reported.
   /// </summary>
   private static List<MergedDiagnostic> Merge(
      Solution solution, IEnumerable<ProjectDiagnostic> diagnostics, HashSet<ProjectId> projectsRead)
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
   private static List<string>? ReportingProjectsUnlessAll(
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

   private static ImmutableArray<DiagnosticAnalyzer> GetAnalyzers(Project project) =>
      project.AnalyzerReferences
         .SelectMany(r => r.GetAnalyzers(LanguageNames.CSharp))
         .ToImmutableArray();

   private static async Task<ImmutableArray<Diagnostic>> GetAnalyzerDiagnosticsAsync(
      Project project,
      SemanticModel semanticModel,
      CancellationToken cancellationToken)
   {
      var analyzers = GetAnalyzers(project);
      if (analyzers.Length == 0)
         return [];

      var compilationWithAnalyzers = semanticModel.Compilation.WithAnalyzers(analyzers, options: null);
      return await compilationWithAnalyzers
         .GetAnalyzerSemanticDiagnosticsAsync(semanticModel, filterSpan: null, cancellationToken);
   }

   private static async Task<ImmutableArray<Diagnostic>> GetAnalyzerDiagnosticsAsync(
      Project project,
      Compilation compilation,
      CancellationToken cancellationToken)
   {
      var analyzers = GetAnalyzers(project);
      if (analyzers.Length == 0)
         return [];

      var compilationWithAnalyzers = compilation.WithAnalyzers(analyzers, options: null);
      return await compilationWithAnalyzers.GetAnalyzerDiagnosticsAsync(cancellationToken);
   }

   private static DiagnosticSeverity ToRoslynSeverity(DiagnosticSeverityDto dto) => dto switch
   {
      DiagnosticSeverityDto.Hidden => DiagnosticSeverity.Hidden,
      DiagnosticSeverityDto.Info => DiagnosticSeverity.Info,
      DiagnosticSeverityDto.Warning => DiagnosticSeverity.Warning,
      DiagnosticSeverityDto.Error => DiagnosticSeverity.Error,
      _ => DiagnosticSeverity.Warning
   };

   private readonly record struct ProjectDiagnostic(Diagnostic Diagnostic, Project Project);

   /// <summary>
   /// A diagnostic as first reported, with the projects that report it.
   /// </summary>
   /// <param name="Compiling">The projects read that compile the diagnostic's file as a regular document.</param>
   /// <param name="Group">The group of the reporting projects, or null when <paramref name="Compiling"/> is not empty.</param>
   private sealed record MergedDiagnostic(
      Diagnostic Diagnostic, string Message, List<ProjectId> Compiling, ProjectGroup? Group, HashSet<ProjectId> Projects);

   /// <summary>
   /// The projects loaded from one project file, one per target framework, or a single project that has no file.
   /// </summary>
   private readonly record struct ProjectGroup(string? ProjectFile, ProjectId? ProjectWithoutFile)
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
