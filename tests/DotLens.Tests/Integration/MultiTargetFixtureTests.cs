using System.Text.Json;
using System.Text.Json.Nodes;
using DotLens.Infrastructure;
using DotLens.Infrastructure.Results;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Analysis;
using DotLens.Tools.Search;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers DotLens tools on a project that targets two frameworks, which the workspace loads as two projects that
/// share each source file.
/// </summary>
public class MultiTargetFixtureTests : IClassFixture<MultiTargetFixtureWorkspace>
{
   private readonly MultiTargetFixtureWorkspace _fixture;

   public MultiTargetFixtureTests(MultiTargetFixtureWorkspace fixture)
   {
      _fixture = fixture;
   }

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   /// <summary>
   /// Each project's build references its own framework's assemblies, and both builds declare each source symbol.
   /// </summary>
   [Theory]
   [InlineData("System.String", null, "string")]
   [InlineData("System.Threading.Tasks.Task", null, "System.Threading.Tasks.Task")]
   [InlineData("System.Console.WriteLine", new[] { "string" }, "System.Console.WriteLine(string?)")]
   [InlineData("Program", null, "MultiTargetTestProject.Program")]
   [InlineData("MultiTargetTestProject", null, "MultiTargetTestProject")]
   public async Task LookupByName_SymbolInEachFrameworkBuild_FindsItOnce(string name, string[]? parameterTypes, string expected)
   {
      var service = new SymbolLookupService(_fixture.Workspace);

      var result = await service.FindSingleAsync<ISymbol>(new LookupByName { Name = name, ParameterTypes = parameterTypes }, cancellationToken: CT);

      Assert.Equal(expected, result.Symbol.ToDisplayString());
   }

   [Fact]
   public void Load_HasOneProjectPerTargetFramework()
   {
      var projects = _fixture.Workspace.EnsureSolutionLoaded().Projects;

      Assert.Equivalent(
         new[] { "MultiTargetTestProject(net10.0)", "MultiTargetTestProject(net11.0)" },
         projects.Select(p => p.Name),
         strict: true);
   }

   /// <summary>
   /// Find-references also returns the call from Outer to Inner in the other project's copy of InternalOnly.cs.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_StaticClassUsedOnlyByItsOwnMembers_ReportedOnce()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var result = await tool.FindUnusedCodeAsync(verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

      Assert.Equal(
         [
            (typeof(ClassSymbolResponse), "FrameworkSpecific", "FrameworkSpecific.cs", 3),
            (typeof(ClassSymbolResponse), "InternalOnly", "InternalOnly.cs", 3),
            (typeof(MethodSymbolResponse), "Legacy", "FrameworkSpecific.cs", 8),
            (typeof(MethodSymbolResponse), "Outer", "InternalOnly.cs", 5),
            (typeof(MethodSymbolResponse), "DeclaredOnlyUnderNet11", "FrameworkSpecific.cs", 23),
         ],
         Unused(result));
      Assert.Equal(new Dictionary<string, int> { ["Class"] = 2, ["Method"] = 3 }, result.Data.CountByKind);
   }

   [Fact]
   public async Task FindUnusedCode_EntryPointAndItsClass_NotReported()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var result = await tool.FindUnusedCodeAsync(verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

      Assert.Empty(result.Data.UnusedSymbols.Where(s => s.Location?.FilePath == "Program.cs").Select(s => s.Name));
   }

   [Fact]
   public async Task FindUnusedCode_TargetFrameworkProjectName_ReportsThatProjectOnly()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var result = await tool.FindUnusedCodeAsync(
         projectName: "MultiTargetTestProject(net10.0)", includeInternal: true, verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

      Assert.Equal(
         [
            (typeof(ClassSymbolResponse), "FrameworkSpecific", "FrameworkSpecific.cs", 3),
            (typeof(ClassSymbolResponse), "InternalOnly", "InternalOnly.cs", 3),
            (typeof(MethodSymbolResponse), "Legacy", "FrameworkSpecific.cs", 8),
            (typeof(MethodSymbolResponse), "Outer", "InternalOnly.cs", 5),
         ],
         Unused(result));
   }

   [Fact]
   public async Task FindUnusedCode_IncludeInternal_ListedOnce()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var result = await tool.FindUnusedCodeAsync(includeInternal: true, verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

      Assert.Equal(
         [
            (typeof(ClassSymbolResponse), "FrameworkSpecific", "FrameworkSpecific.cs", 3),
            (typeof(ClassSymbolResponse), "InternalOnly", "InternalOnly.cs", 3),
            (typeof(MethodSymbolResponse), "Legacy", "FrameworkSpecific.cs", 8),
            (typeof(MethodSymbolResponse), "Outer", "InternalOnly.cs", 5),
            (typeof(MethodSymbolResponse), "DeclaredOnlyUnderNet11", "FrameworkSpecific.cs", 23),
         ],
         Unused(result));
      Assert.Equal(new Dictionary<string, int> { ["Class"] = 2, ["Method"] = 3 }, result.Data.CountByKind);
   }

   /// <summary>
   /// The net10.0 project reports four symbols, so a cap of five shows whether the fifth slot goes to DeclaredOnlyUnderNet11
   /// or to the net11.0 copy of FrameworkSpecific.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_MaxResults_CountsEachSymbolOnce()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var result = await tool.FindUnusedCodeAsync(includeInternal: true, verbosity: ToolResultVerbosity.Full, maxResults: 5, cancellationToken: CT);

      Assert.Equal(
         [
            (typeof(ClassSymbolResponse), "FrameworkSpecific", "FrameworkSpecific.cs", 3),
            (typeof(ClassSymbolResponse), "InternalOnly", "InternalOnly.cs", 3),
            (typeof(MethodSymbolResponse), "Legacy", "FrameworkSpecific.cs", 8),
            (typeof(MethodSymbolResponse), "Outer", "InternalOnly.cs", 5),
            (typeof(MethodSymbolResponse), "DeclaredOnlyUnderNet11", "FrameworkSpecific.cs", 23),
         ],
         Unused(result));
   }

   /// <summary>
   /// The net10.0 build of UsedOnlyUnderNet11 has no caller, but the net11.0 build's Describe calls it.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_MemberCalledInFrameworkOnlyCode_NotReported()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var result = await tool.FindUnusedCodeAsync(
         projectName: "MultiTargetTestProject(net10.0)", includeInternal: true, symbolKindFilter: SymbolKindFilter.Method,
         verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

      Assert.Equal(
         [
            (typeof(MethodSymbolResponse), "Legacy", "FrameworkSpecific.cs", 8),
            (typeof(MethodSymbolResponse), "Outer", "InternalOnly.cs", 5),
         ],
         Unused(result));
   }

   [Fact]
   public async Task FindUnusedCode_MemberDeclaredInFrameworkOnlyCode_ReportedOnce()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var result = await tool.FindUnusedCodeAsync(
         includeInternal: true, symbolKindFilter: SymbolKindFilter.Method, verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

      Assert.Equal(
         [
            (typeof(MethodSymbolResponse), "Legacy", "FrameworkSpecific.cs", 8),
            (typeof(MethodSymbolResponse), "Outer", "InternalOnly.cs", 5),
            (typeof(MethodSymbolResponse), "DeclaredOnlyUnderNet11", "FrameworkSpecific.cs", 23),
         ],
         Unused(result));
   }

   /// <summary>
   /// The search text leaves out the literals of the assembly attributes that each framework's build generates.
   /// </summary>
   [Fact]
   public async Task FindStringLiterals_ListedOnce()
   {
      var tool = new FindStringLiteralsTool(_fixture.Workspace);

      var result = await tool.FindStringLiteralsAsync("literal", cancellationToken: CT);

      Assert.Equal(
         [
            ("shared literal", "FrameworkSpecific.cs", 5, 34, "Shared"),
            ("net11 literal", "FrameworkSpecific.cs", 23, 53, "DeclaredOnlyUnderNet11"),
         ],
         result.Data.Select(l => (l.Value, l.FilePath, l.Line, l.Column, l.ContainingMember)));
   }

   [Fact]
   public async Task FindStringLiterals_LiteralInFrameworkOnlyCode_ReportedOnce()
   {
      var tool = new FindStringLiteralsTool(_fixture.Workspace);

      var result = await tool.FindStringLiteralsAsync("net11", cancellationToken: CT);

      Assert.Equal([("net11 literal", 23, 53)], result.Data.Select(l => (l.Value, l.Line, l.Column)));
   }

   [Fact]
   public async Task SearchSymbols_ListedOnce()
   {
      var tool = new SearchSymbolsTool(_fixture.Workspace);

      var result = await tool.SearchSymbolsAsync("*", namespaceFilter: "MultiTargetTestProject", maxResults: 500, cancellationToken: CT);

      Assert.Equal(AllSymbols, ByPosition(result.Data.Items));
      Assert.False(result.Data.HasMore);
   }

   [Fact]
   public async Task FindSymbols_ListedOnce()
   {
      var tool = new FindSymbolsTool(_fixture.Workspace);

      var result = await tool.FindSymbolsAsync(kinds: [SymbolKindFilter.Method], maxResults: 500, cancellationToken: CT);

      Assert.Equal(AllMethods, ByPosition(result.Data.Items));
      Assert.False(result.Data.HasMore);
   }

   [Fact]
   public async Task FindSymbols_MemberDeclaredInFrameworkOnlyCode_ReportedOnce()
   {
      var tool = new FindSymbolsTool(_fixture.Workspace);

      var result = await tool.FindSymbolsAsync(name: "DeclaredOnlyUnderNet11", cancellationToken: CT);

      Assert.Equal([("DeclaredOnlyUnderNet11", "FrameworkSpecific.cs", 23)], ByPosition(result.Data.Items));
   }

   [Fact]
   public async Task GetAttributes_ListedOnce()
   {
      var tool = new GetAttributesTool(_fixture.Workspace);

      var result = await tool.GetAttributesAsync("Obsolete", cancellationToken: CT);

      Assert.Equal([("Legacy", "FrameworkSpecific.cs", 8)], ByPosition(result.Data));
   }

   [Theory]
   [InlineData(SymbolSortBy.Default)]
   [InlineData(SymbolSortBy.Name)]
   public async Task SearchSymbols_Paging_ListsEachSymbolOnce(SymbolSortBy sortBy)
   {
      var tool = new SearchSymbolsTool(_fixture.Workspace);

      var pages = await PageAsync(offset => tool.SearchSymbolsAsync(
         "*", namespaceFilter: "MultiTargetTestProject", maxResults: 1, offset: offset, sortBy: sortBy, cancellationToken: CT));

      Assert.Equal(AllSymbols, ByPosition(pages));
   }

   [Theory]
   [InlineData(SymbolSortBy.Default)]
   [InlineData(SymbolSortBy.Name)]
   public async Task FindSymbols_Paging_ListsEachSymbolOnce(SymbolSortBy sortBy)
   {
      var tool = new FindSymbolsTool(_fixture.Workspace);

      var pages = await PageAsync(offset => tool.FindSymbolsAsync(
         kinds: [SymbolKindFilter.Method], maxResults: 1, offset: offset, sortBy: sortBy, cancellationToken: CT));

      Assert.Equal(AllMethods, ByPosition(pages));
   }

   [Fact]
   public async Task FindUnusedCode_PlainNameOfMultiTargetProject_MatchesEveryFramework()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var named = await tool.FindUnusedCodeAsync(projectName: PlainName, includeInternal: true, verbosity: ToolResultVerbosity.Full, cancellationToken: CT);
      var unnamed = await tool.FindUnusedCodeAsync(includeInternal: true, verbosity: ToolResultVerbosity.Full, cancellationToken: CT);

      Assert.NotEmpty(unnamed.Data.UnusedSymbols);
      Assert.Equal(Json(unnamed.Data.UnusedSymbols), Json(named.Data.UnusedSymbols));
      Assert.Equal(unnamed.Data.CountByKind, named.Data.CountByKind);
   }

   /// <summary>
   /// The fixture references no packages, so the response cannot show which projects the name selected, and the test
   /// checks the selection that the tool uses directly.
   /// </summary>
   [Fact]
   public async Task GetProjectPackages_PlainNameOfMultiTargetProject_MatchesEveryFramework()
   {
      var tool = new GetProjectPackagesTool(_fixture.Workspace);

      var named = await tool.GetProjectPackagesAsync(CT, projectName: PlainName);
      var unnamed = await tool.GetProjectPackagesAsync(CT);

      Assert.Equal(
         ["MultiTargetTestProject(net10.0)", "MultiTargetTestProject(net11.0)"],
         ProjectFilter.Select(_fixture.Workspace.EnsureSolutionLoaded(), PlainName).Select(p => p.Name));
      Assert.Equal(0, named.Data.TotalPackages);
      Assert.Equal(Json(unnamed), Json(named));
   }

   [Fact]
   public async Task FindStringLiterals_PlainNameOfMultiTargetProject_MatchesEveryFramework()
   {
      var tool = new FindStringLiteralsTool(_fixture.Workspace);

      var named = await tool.FindStringLiteralsAsync(projectName: PlainName, cancellationToken: CT);
      var unnamed = await tool.FindStringLiteralsAsync(cancellationToken: CT);

      Assert.NotEmpty(unnamed.Data);
      Assert.Equal(Json(unnamed), Json(named));
   }

   [Fact]
   public async Task SearchSymbols_PlainNameOfMultiTargetProject_MatchesEveryFramework()
   {
      var tool = new SearchSymbolsTool(_fixture.Workspace);

      var named = await tool.SearchSymbolsAsync("*", project: PlainName, cancellationToken: CT);
      var unnamed = await tool.SearchSymbolsAsync("*", cancellationToken: CT);

      Assert.NotEmpty(unnamed.Data.Items);
      Assert.Equal(Json(unnamed), Json(named));
   }

   [Fact]
   public async Task SearchSymbols_PlainNameOfMultiTargetProjectInOtherCase_MatchesEveryFramework()
   {
      var tool = new SearchSymbolsTool(_fixture.Workspace);

      var named = await tool.SearchSymbolsAsync("*", project: "multitargettestproject", cancellationToken: CT);
      var unnamed = await tool.SearchSymbolsAsync("*", cancellationToken: CT);

      Assert.NotEmpty(unnamed.Data.Items);
      Assert.Equal(Json(unnamed), Json(named));
   }

   [Fact]
   public async Task FindSymbols_PlainNameOfMultiTargetProject_MatchesEveryFramework()
   {
      var tool = new FindSymbolsTool(_fixture.Workspace);

      var named = await tool.FindSymbolsAsync(kinds: [SymbolKindFilter.Method], project: PlainName, cancellationToken: CT);
      var unnamed = await tool.FindSymbolsAsync(kinds: [SymbolKindFilter.Method], cancellationToken: CT);

      Assert.NotEmpty(unnamed.Data.Items);
      Assert.Equal(Json(unnamed), Json(named));
   }

   [Fact]
   public async Task GetAttributes_PlainNameOfMultiTargetProject_MatchesEveryFramework()
   {
      var tool = new GetAttributesTool(_fixture.Workspace);

      var named = await tool.GetAttributesAsync("Obsolete", scope: new ProjectScope { Name = PlainName }, cancellationToken: CT);
      var unnamed = await tool.GetAttributesAsync("Obsolete", cancellationToken: CT);

      Assert.Equal([("Legacy", "FrameworkSpecific.cs", 8)], ByPosition(named.Data));
      Assert.Equal(Json(unnamed), Json(named));
   }

   [Fact]
   public async Task GetDiagnostics_MultiTarget_WholeSolution_ListsEachDiagnosticOnce()
   {
      var tool = new GetDiagnosticsTool(_fixture.Workspace);

      var result = await tool.GetDiagnosticsAsync(severity: DiagnosticSeverityDto.Warning, cancellationToken: CT);

      Assert.Equal(FrameworkDiagnosticsWarnings, Diagnostics(result));
      Assert.Equal(3, result.Data.WarningCount);
      Assert.Equal(0, result.Data.ErrorCount);
   }

   [Fact]
   public async Task GetDiagnostics_MultiTarget_FilePath_ReadsEveryFramework()
   {
      var tool = new GetDiagnosticsTool(_fixture.Workspace);

      var result = await tool.GetDiagnosticsAsync(
         filePath: _fixture.GetPath("FrameworkDiagnostics.cs"), severity: DiagnosticSeverityDto.Warning, cancellationToken: CT);

      Assert.Equal(FrameworkDiagnosticsWarnings, Diagnostics(result));
      Assert.Equal(3, result.Data.WarningCount);
      Assert.Equal(0, result.Data.ErrorCount);
   }

   [Fact]
   public async Task GetDiagnostics_MultiTarget_ProjectPath_ReadsEveryFramework()
   {
      var tool = new GetDiagnosticsTool(_fixture.Workspace);

      var result = await tool.GetDiagnosticsAsync(
         projectPath: Path.Combine(_fixture.ProjectDirectory, "MultiTargetTestProject.csproj"),
         severity: DiagnosticSeverityDto.Warning,
         cancellationToken: CT);

      Assert.Equal(FrameworkDiagnosticsWarnings, Diagnostics(result));
      Assert.Equal(3, result.Data.WarningCount);
      Assert.Equal(0, result.Data.ErrorCount);
   }

   /// <summary>
   /// The two frameworks report four warnings, three of them distinct, so a cap of three applied before the merge would
   /// leave two entries.
   /// </summary>
   [Fact]
   public async Task GetDiagnostics_MultiTarget_MaxDiagnostics_CountsEachMergedEntryOnce()
   {
      var workspace = A.Fake<IReadOnlyWorkspace>(options => options.Wrapping(_fixture.Workspace));
      A.CallTo(() => workspace.MaxDiagnostics).Returns(3);
      var tool = new GetDiagnosticsTool(workspace);

      var result = await tool.GetDiagnosticsAsync(severity: DiagnosticSeverityDto.Warning, cancellationToken: CT);

      Assert.Equal(FrameworkDiagnosticsWarnings, Diagnostics(result));
      Assert.Equal(3, result.Data.WarningCount);
   }

   [Fact]
   public async Task GetDiagnostics_MultiTarget_DiagnosticInEveryFramework_OmitsProjectsField()
   {
      var tool = new GetDiagnosticsTool(_fixture.Workspace);

      var result = await tool.GetDiagnosticsAsync(
         filePath: _fixture.GetPath("FrameworkDiagnostics.cs"), severity: DiagnosticSeverityDto.Warning, cancellationToken: CT);

      var entries = JsonSerializer.SerializeToNode(result.Data, DotLensJsonOptions.Default).GetArray("diagnostics")
         .Select(entry => Assert.IsType<JsonObject>(entry))
         .OrderBy(entry => entry.GetObject("location").GetInt("startLine"))
         .ToList();
      Assert.Equal(
         [
            (11, null),
            (13, """["MultiTargetTestProject(net11.0)"]"""),
            (15, """["MultiTargetTestProject(net10.0)"]"""),
         ],
         entries.Select(entry => (
            entry.GetObject("location").GetInt("startLine"),
            entry.ContainsKey("projects") ? entry["projects"]?.ToJsonString() : null)));
   }

   private const string PlainName = "MultiTargetTestProject";

   /// <summary>
   /// The warnings of FrameworkDiagnostics.cs, ordered by line, with the projects each names.
   /// </summary>
   private static readonly (string Id, string Message, string FilePath, int Line, int Column, string? Projects)[] FrameworkDiagnosticsWarnings =
   [
      ("CS0168", "The variable 'shared' is declared but never used", "FrameworkDiagnostics.cs", 11, 11, null),
      ("CS0168", "The variable 'only11' is declared but never used", "FrameworkDiagnostics.cs", 13, 11, "MultiTargetTestProject(net11.0)"),
      ("CS0168", "The variable 'only10' is declared but never used", "FrameworkDiagnostics.cs", 15, 11, "MultiTargetTestProject(net10.0)"),
   ];

   /// <summary>
   /// The fixture's types and members in source order: FrameworkDiagnostics.cs, FrameworkSpecific.cs, InternalOnly.cs,
   /// then Program.cs.
   /// </summary>
   private static readonly (string Name, string? FilePath, int Line)[] AllSymbols =
   [
      ("FrameworkDiagnostics", "FrameworkDiagnostics.cs", 5),
      ("DeclareUnusedLocals", "FrameworkDiagnostics.cs", 9),
      ("FrameworkSpecific", "FrameworkSpecific.cs", 3),
      ("Shared", "FrameworkSpecific.cs", 5),
      ("Legacy", "FrameworkSpecific.cs", 8),
      ("Describe", "FrameworkSpecific.cs", 11),
      ("UsedOnlyUnderNet11", "FrameworkSpecific.cs", 20),
      ("DeclaredOnlyUnderNet11", "FrameworkSpecific.cs", 23),
      ("InternalOnly", "InternalOnly.cs", 3),
      ("Outer", "InternalOnly.cs", 5),
      ("Inner", "InternalOnly.cs", 7),
      ("Program", "Program.cs", 3),
      ("Main", "Program.cs", 5),
   ];

   private static readonly (string Name, string? FilePath, int Line)[] AllMethods =
   [
      ("DeclareUnusedLocals", "FrameworkDiagnostics.cs", 9),
      ("Legacy", "FrameworkSpecific.cs", 8),
      ("Describe", "FrameworkSpecific.cs", 11),
      ("UsedOnlyUnderNet11", "FrameworkSpecific.cs", 20),
      ("DeclaredOnlyUnderNet11", "FrameworkSpecific.cs", 23),
      ("Outer", "InternalOnly.cs", 5),
      ("Inner", "InternalOnly.cs", 7),
      ("Main", "Program.cs", 5),
   ];

   /// <summary>
   /// Orders the entries by file and line, because the order of the framework projects is not fixed.
   /// </summary>
   private static List<(string Id, string Message, string FilePath, int Line, int Column, string? Projects)> Diagnostics(
      ToolResult<GetDiagnosticsResponse> result) =>
      result.Data.Diagnostics
         .Select(d => (
            d.Id, d.Message, d.Location.FilePath, d.Location.StartLine, d.Location.StartColumn,
            d.Projects is { } projects ? string.Join(", ", projects) : null))
         .OrderBy(d => d.FilePath, StringComparer.Ordinal)
         .ThenBy(d => d.StartLine)
         .ToList();

   private static List<(Type, string, string?, int)> Unused(ToolResult<FindUnusedCodeResponse> result) =>
      result.Data.UnusedSymbols.Select(s => (s.GetType(), s.Name, s.Location?.FilePath, s.Location?.Line ?? 0)).ToList();

   /// <summary>
   /// Orders symbols by file and line, so a duplicate sits beside its original.
   /// </summary>
   private static List<(string Name, string? FilePath, int Line)> ByPosition(IEnumerable<SymbolResponse> symbols) =>
      symbols
         .Select(s => (s.Name, s.Location?.FilePath, s.Location?.Line ?? 0))
         .OrderBy(s => s.FilePath, StringComparer.Ordinal)
         .ThenBy(s => s.Item3)
         .ToList();

   /// <summary>
   /// Returns the items of every page, requesting each page at the offset the previous one returned.
   /// </summary>
   private static async Task<List<SymbolResponse>> PageAsync(Func<int, Task<ToolResult<PagedResponse<SymbolResponse>>>> call)
   {
      var items = new List<SymbolResponse>();
      var offset = 0;
      while (true)
      {
         var page = (await call(offset)).Data;
         Assert.Single(page.Items);
         items.AddRange(page.Items);
         if (!page.HasMore)
         {
            Assert.Null(page.NextOffset);
            return items;
         }

         offset = page.NextOffset ?? throw new InvalidOperationException("A page with more results gave no next offset.");
         Assert.True(items.Count <= 100, "Paging did not end.");
      }
   }

   private static string Json<T>(T value) => JsonSerializer.Serialize(value, TestJsonOptions.CamelCase);
}
