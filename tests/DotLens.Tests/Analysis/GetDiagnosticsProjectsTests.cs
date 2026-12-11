using DotLens.Infrastructure;
using DotLens.Tools.Analysis;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Analysis.Tests;

/// <summary>
/// Covers how get_diagnostics merges a diagnostic without a source location and names its projects, on in-memory
/// solutions where Lib(net10.0) and Lib(net11.0) share a project file, as the target frameworks of one project do. Also
/// covers which project a relative or absolute <c>projectPath</c> selects.
/// </summary>
/// <remarks>
/// A console application without a Main method reports CS5001, which has no source location.
/// </remarks>
public class GetDiagnosticsProjectsTests
{
   private static readonly string LibPath = Path.Combine(Path.GetTempPath(), "Lib", "Lib.csproj");
   private static readonly string AppPath = Path.Combine(Path.GetTempPath(), "App", "App.csproj");
   private static readonly string ToolPath = Path.Combine(Path.GetTempPath(), "Tool", "Tool.csproj");

   private static readonly string RepoDirectory = Path.Combine(Path.GetTempPath(), "PathRoot", "Repo");
   private static readonly string RepoLibPath = Path.Combine(RepoDirectory, "src", "Lib", "Lib.csproj");
   private static readonly string RepoLibSourcePath = Path.Combine(RepoDirectory, "src", "Lib", "Lib.cs");
   private static readonly string SharedPath = Path.Combine(Path.GetTempPath(), "PathRoot", "Shared", "Shared.csproj");
   private static readonly string SharedSourcePath = Path.Combine(Path.GetTempPath(), "PathRoot", "Shared", "Shared.cs");

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   [Fact]
   public async Task GetDiagnostics_NoLocationInOneFramework_NamesThatFramework()
   {
      var workspace = CreateWorkspace(("Lib(net10.0)", LibPath, true), ("Lib(net11.0)", LibPath, false), ("App", AppPath, false));

      var (errorCount, entries) = await GetErrorsAsync(workspace);

      Assert.Equal([("CS5001", "Lib(net10.0)")], entries);
      Assert.Equal(1, errorCount);
   }

   [Fact]
   public async Task GetDiagnostics_NoLocationInEveryFramework_OmitsProjects()
   {
      var workspace = CreateWorkspace(("Lib(net10.0)", LibPath, true), ("Lib(net11.0)", LibPath, true), ("App", AppPath, false));

      var (errorCount, entries) = await GetErrorsAsync(workspace);

      Assert.Equal([("CS5001", (string?)null)], entries);
      Assert.Equal(1, errorCount);
   }

   /// <summary>
   /// Lib does not report the diagnostic, so App alone reports it in the solution.
   /// </summary>
   [Fact]
   public async Task GetDiagnostics_NoLocationInSingleTargetProject_OmitsProjects()
   {
      var workspace = CreateWorkspace(("Lib(net10.0)", LibPath, false), ("Lib(net11.0)", LibPath, false), ("App", AppPath, true));

      var (errorCount, entries) = await GetErrorsAsync(workspace);

      Assert.Equal([("CS5001", (string?)null)], entries);
      Assert.Equal(1, errorCount);
   }

   [Fact]
   public async Task GetDiagnostics_NoLocationInTwoSingleTargetProjects_ListsOneEntryPerProject()
   {
      var workspace = CreateWorkspace(("App", AppPath, true), ("Tool", ToolPath, true));

      var (errorCount, entries) = await GetErrorsAsync(workspace);

      Assert.Equal([("CS5001", (string?)null), ("CS5001", null)], entries);
      Assert.Equal(2, errorCount);
   }

   /// <summary>
   /// Projects without a project file share no file, so each is its own group.
   /// </summary>
   [Fact]
   public async Task GetDiagnostics_NoLocationInTwoProjectsWithoutFile_ListsOneEntryPerProject()
   {
      var workspace = CreateWorkspace(("First", null, true), ("Second", null, true));

      var (errorCount, entries) = await GetErrorsAsync(workspace);

      Assert.Equal([("CS5001", (string?)null), ("CS5001", null)], entries);
      Assert.Equal(2, errorCount);
   }

   [Fact]
   public async Task GetDiagnostics_NoLocationInEveryProject_ListsOneEntryPerProjectFile()
   {
      var workspace = CreateWorkspace(("Lib(net10.0)", LibPath, true), ("Lib(net11.0)", LibPath, true), ("App", AppPath, true));

      var (errorCount, entries) = await GetErrorsAsync(workspace);

      Assert.Equal([("CS5001", (string?)null), ("CS5001", null)], entries);
      Assert.Equal(2, errorCount);
   }

   [Fact]
   public async Task GetDiagnostics_NoLocationInSingleTargetProjectsAndOneFramework_NamesOnlyThatFramework()
   {
      var workspace = CreateWorkspace(
         ("Lib(net10.0)", LibPath, true), ("Lib(net11.0)", LibPath, false), ("App", AppPath, true), ("Tool", ToolPath, true));

      var (errorCount, entries) = await GetErrorsAsync(workspace);

      Assert.Equal([("CS5001", (string?)null), ("CS5001", null), ("CS5001", "Lib(net10.0)")], entries);
      Assert.Equal(3, errorCount);
   }

   /// <summary>
   /// Foo.cs and foo.cs are two files wherever <see cref="PathUtils.PathComparison"/> respects case, so the request for
   /// the error-free Foo.cs reads only Foo.cs. Where it ignores case, they are one file read twice.
   /// </summary>
   [Fact]
   public async Task GetDiagnostics_FileRequest_ReadsOnlyFilesWithTheSamePathUnderPlatformComparison()
   {
      var (workspace, fooPath) = CreateWorkspaceWithCaseVariants("class A { }", "class B { int M() => x; }");

      var result = await new GetDiagnosticsTool(workspace).GetDiagnosticsAsync(
         filePath: fooPath, severity: DiagnosticSeverityDto.Error, cancellationToken: CT);

      var expectedErrors = PathUtils.PathComparison == StringComparison.Ordinal ? 0 : 1;
      Assert.Equal(expectedErrors, result.Data.ErrorCount);
      Assert.Equal(expectedErrors, result.Data.Diagnostics.Count);
   }

   /// <summary>
   /// Both files report CS0103 at the same span, which merges into one entry only where the two paths are one file.
   /// </summary>
   [Fact]
   public async Task GetDiagnostics_SameErrorInFilesDifferingInCase_MergesOnlyUnderPlatformComparison()
   {
      var (workspace, _) = CreateWorkspaceWithCaseVariants("class A { int M() => x; }", "class B { int M() => x; }");

      var result = await new GetDiagnosticsTool(workspace).GetDiagnosticsAsync(
         severity: DiagnosticSeverityDto.Error, cancellationToken: CT);

      var expected = PathUtils.PathComparison == StringComparison.Ordinal
         ? new[] { ("CS0103", "Foo.cs"), ("CS0103", "foo.cs") }
         : [("CS0103", "Foo.cs")];
      Assert.Equal(
         expected,
         result.Data.Diagnostics.Select(d => (d.Id, Path.GetFileName(d.Location.FilePath))).OrderBy(d => d.Item2, StringComparer.Ordinal));
      Assert.Equal(expected.Length, result.Data.ErrorCount);
   }

   [Theory]
   [InlineData(false)]
   [InlineData(true)]
   public async Task Merge_SameErrorInFilesDifferingInCase_KeepsTheOrdinalLeastSpellingInEitherOrder(bool reversed)
   {
      var (workspace, _) = CreateWorkspaceWithCaseVariants("class A { int M() => x; }", "class B { int M() => x; }");
      var solution = workspace.EnsureSolutionLoaded();
      var project = Assert.Single(solution.Projects);
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
      var reported = compilation.GetDiagnostics(CT)
         .Where(diagnostic => diagnostic.Id == "CS0103")
         .OrderBy(diagnostic => diagnostic.Location.GetLineSpan().Path, StringComparer.Ordinal)
         .Select(diagnostic => new ReportedDiagnostic(diagnostic, project))
         .ToList();
      Assert.Equal(2, reported.Count);
      if (reversed)
         reported.Reverse();

      var merged = DiagnosticMerge.Merge(solution, reported, [project.Id]);

      var expected = PathUtils.PathComparison == StringComparison.Ordinal ? new[] { "Foo.cs", "foo.cs" } : ["Foo.cs"];
      Assert.Equal(
         expected,
         merged.Select(entry => Path.GetFileName(entry.Diagnostic.Location.GetLineSpan().Path)).Order(StringComparer.Ordinal));
   }

   [Theory]
   [InlineData("src/Lib/Lib.csproj")]
   [InlineData("./src/Lib/Lib.csproj")]
   [InlineData("src/App/../Lib/Lib.csproj")]
   [InlineData("../Repo/src/Lib/Lib.csproj")]
   public async Task GetDiagnostics_RelativeProjectPath_ReadsTheProjectUnderTheSolutionDirectory(string projectPath)
   {
      var result = await new GetDiagnosticsTool(CreateWorkspaceWithSolutionFile()).GetDiagnosticsAsync(
         projectPath: projectPath, cancellationToken: CT);

      Assert.Equal([("CS0103", PathUtils.NormalizePath(RepoLibSourcePath))], ErrorLocations(result.Data));
      Assert.Equal(1, result.Data.ErrorCount);
   }

   [Fact]
   public async Task GetDiagnostics_AbsoluteProjectPath_ReadsTheProject()
   {
      var result = await new GetDiagnosticsTool(CreateWorkspaceWithSolutionFile()).GetDiagnosticsAsync(
         projectPath: RepoLibPath, cancellationToken: CT);

      Assert.Equal([("CS0103", PathUtils.NormalizePath(RepoLibSourcePath))], ErrorLocations(result.Data));
      Assert.Equal(1, result.Data.ErrorCount);
   }

   public static TheoryData<string> OutsideProjectPaths => new() { "../Shared/Shared.csproj", SharedPath };

   /// <summary>
   /// Shared's project file lies beside the solution directory, as a project that a solution includes by <c>..</c> does.
   /// </summary>
   [Theory]
   [MemberData(nameof(OutsideProjectPaths))]
   public async Task GetDiagnostics_ProjectOutsideSolutionDirectory_ReadsTheProject(string projectPath)
   {
      var result = await new GetDiagnosticsTool(CreateWorkspaceWithSolutionFile()).GetDiagnosticsAsync(
         projectPath: projectPath, cancellationToken: CT);

      Assert.Equal([("CS0103", PathUtils.NormalizePath(SharedSourcePath))], ErrorLocations(result.Data));
      Assert.Equal(1, result.Data.ErrorCount);
   }

   /// <summary>
   /// Lib/Lib.csproj names Lib's project file only relative to src, not to the solution directory.
   /// </summary>
   [Theory]
   [InlineData("Lib/Lib.csproj")]
   [InlineData("src/Missing/Missing.csproj")]
   [InlineData("src/Lib/Lib\0.csproj")]
   public async Task GetDiagnostics_RelativeProjectPathNamingNoProject_ReportsProjectNotFound(string projectPath)
   {
      var tool = new GetDiagnosticsTool(CreateWorkspaceWithSolutionFile());

      var ex = await Assert.ThrowsAsync<ToolException>(() => tool.GetDiagnosticsAsync(projectPath: projectPath, cancellationToken: CT));

      Assert.Equal(ErrorCodes.ProjectNotFound, ex.Code);
      Assert.Equal($"Project not found: {projectPath}", ex.Message);
   }

   private static List<(string Id, string FilePath)> ErrorLocations(GetDiagnosticsResponse response) =>
      response.Diagnostics
         .Where(d => d.Severity == DiagnosticSeverityDto.Error)
         .Select(d => (d.Id, d.Location.FilePath))
         .ToList();

   /// <returns>
   /// A workspace whose solution file lies in Repo, with the projects Lib and App under Repo/src and Shared beside Repo.
   /// Each project reports CS0103 in its one source file.
   /// </returns>
   private static IReadOnlyWorkspace CreateWorkspaceWithSolutionFile()
   {
      var solution = new AdhocWorkspace().AddSolution(
         SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Create(), filePath: Path.Combine(RepoDirectory, "Repo.slnx")));
      solution = AddProjectWithError(solution, "Lib", RepoLibPath, RepoLibSourcePath);
      solution = AddProjectWithError(solution, "App", Path.Combine(RepoDirectory, "src", "App", "App.csproj"),
         Path.Combine(RepoDirectory, "src", "App", "App.cs"));
      solution = AddProjectWithError(solution, "Shared", SharedPath, SharedSourcePath);
      return CreateFakeWorkspace(solution);
   }

   private static Solution AddProjectWithError(Solution solution, string name, string projectPath, string sourcePath)
   {
      solution = AddProject(solution, name, projectPath, console: false);
      var projectId = solution.Projects.Single(p => p.Name == name).Id;
      return solution.AddDocument(
         DocumentId.CreateNewId(projectId), Path.GetFileName(sourcePath), SourceText.From("class C { int M() => x; }"), filePath: sourcePath);
   }

   /// <returns>The error count and the entries, ordered by the projects each names.</returns>
   private static async Task<(int ErrorCount, List<(string Id, string? Projects)> Entries)> GetErrorsAsync(IReadOnlyWorkspace workspace)
   {
      var result = await new GetDiagnosticsTool(workspace).GetDiagnosticsAsync(
         severity: DiagnosticSeverityDto.Error, cancellationToken: CT);

      var entries = result.Data.Diagnostics
         .Select(d => (d.Id, d.Projects is { } projects ? string.Join(", ", projects) : null))
         .OrderBy(d => d.Item2, StringComparer.Ordinal)
         .ToList();
      return (result.Data.ErrorCount, entries);
   }

   /// <param name="projects">Each project's name, its project file, and whether it is a console application.</param>
   private static IReadOnlyWorkspace CreateWorkspace(params (string Name, string? FilePath, bool Console)[] projects)
   {
      var solution = new AdhocWorkspace().CurrentSolution;
      foreach (var (name, filePath, console) in projects)
         solution = AddProject(solution, name, filePath, console);

      return CreateFakeWorkspace(solution);
   }

   private static IReadOnlyWorkspace CreateFakeWorkspace(Solution solution)
   {
      var workspace = A.Fake<IReadOnlyWorkspace>();
      A.CallTo(() => workspace.EnsureSolutionLoaded()).Returns(solution);
      A.CallTo(() => workspace.MaxDiagnostics).Returns(100);
      A.CallTo(() => workspace.UseAbsolutePaths).Returns(true);
      A.CallTo(() => workspace.LoadWarnings).Returns([]);
      return workspace;
   }

   /// <returns>A workspace whose one project compiles Foo.cs and foo.cs, and the path of Foo.cs.</returns>
   private static (IReadOnlyWorkspace Workspace, string FooPath) CreateWorkspaceWithCaseVariants(string fooCode, string lowerFooCode)
   {
      var directory = Path.Combine(Path.GetTempPath(), "CaseLib");
      var fooPath = Path.Combine(directory, "Foo.cs");
      var lowerFooPath = Path.Combine(directory, "foo.cs");

      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "CaseLib", Path.Combine(directory, "CaseLib.csproj"), console: false);
      var projectId = solution.ProjectIds[0];
      solution = solution
         .AddDocument(DocumentId.CreateNewId(projectId), "Foo.cs", SourceText.From(fooCode), filePath: fooPath)
         .AddDocument(DocumentId.CreateNewId(projectId), "foo.cs", SourceText.From(lowerFooCode), filePath: lowerFooPath);

      var workspace = CreateFakeWorkspace(solution);
      A.CallTo(() => workspace.TryGetDocumentAsync(A<string>._, A<CancellationToken>._))
         .ReturnsLazily((string path, CancellationToken _) => solution.Projects
            .SelectMany(project => project.Documents)
            .FirstOrDefault(document => string.Equals(document.FilePath, path, PathUtils.PathComparison)));
      return (workspace, fooPath);
   }

   private static Solution AddProject(Solution solution, string name, string? filePath, bool console) =>
      solution.AddProject(ProjectInfo.Create(
         ProjectId.CreateNewId(),
         VersionStamp.Create(),
         name,
         name,
         LanguageNames.CSharp,
         filePath: filePath,
         compilationOptions: new CSharpCompilationOptions(console ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary),
         metadataReferences: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]));
}
