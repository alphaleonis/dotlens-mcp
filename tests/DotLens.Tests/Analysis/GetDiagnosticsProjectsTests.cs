using DotLens.Infrastructure;
using DotLens.Tools.Analysis;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Analysis.Tests;

/// <summary>
/// Covers how get_diagnostics merges a diagnostic without a source location and names its projects, on in-memory
/// solutions where Lib(net10.0) and Lib(net11.0) share a project file, as the target frameworks of one project do.
/// </summary>
/// <remarks>
/// A console application without a Main method reports CS5001, which has no source location.
/// </remarks>
public class GetDiagnosticsProjectsTests
{
   private static readonly string LibPath = Path.Combine(Path.GetTempPath(), "Lib", "Lib.csproj");
   private static readonly string AppPath = Path.Combine(Path.GetTempPath(), "App", "App.csproj");
   private static readonly string ToolPath = Path.Combine(Path.GetTempPath(), "Tool", "Tool.csproj");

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
