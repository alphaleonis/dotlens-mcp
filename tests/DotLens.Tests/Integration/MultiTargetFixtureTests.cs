using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Analysis;
using DotLens.Tools.Search;
using DotLens.Tools.Shared;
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
   public async Task FindUnusedCode_StaticClassUsedOnlyByItsOwnMembers_ReportedInEachProject()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var result = await tool.FindUnusedCodeAsync(verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

      Assert.Equal(
         [
            (typeof(ClassSymbolResponse), "InternalOnly", "InternalOnly.cs", 3),
            (typeof(MethodSymbolResponse), "Outer", "InternalOnly.cs", 5),
            (typeof(ClassSymbolResponse), "InternalOnly", "InternalOnly.cs", 3),
            (typeof(MethodSymbolResponse), "Outer", "InternalOnly.cs", 5),
         ],
         result.Data.UnusedSymbols.Select(s => (s.GetType(), s.Name, s.Location?.FilePath, s.Location?.Line ?? 0)));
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
            (typeof(ClassSymbolResponse), "InternalOnly", "InternalOnly.cs", 3),
            (typeof(MethodSymbolResponse), "Outer", "InternalOnly.cs", 5),
         ],
         result.Data.UnusedSymbols.Select(s => (s.GetType(), s.Name, s.Location?.FilePath, s.Location?.Line ?? 0)));
   }

   [Fact]
   public async Task FindUnusedCode_PlainNameOfMultiTargetProject_ThrowsProjectNotFound()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      await AssertPlainNameNotFoundAsync(() => tool.FindUnusedCodeAsync(projectName: PlainName, cancellationToken: CT));
   }

   [Fact]
   public async Task GetProjectPackages_PlainNameOfMultiTargetProject_ThrowsProjectNotFound()
   {
      var tool = new GetProjectPackagesTool(_fixture.Workspace);

      await AssertPlainNameNotFoundAsync(() => tool.GetProjectPackagesAsync(CT, projectName: PlainName));
   }

   [Fact]
   public async Task FindStringLiterals_PlainNameOfMultiTargetProject_ThrowsProjectNotFound()
   {
      var tool = new FindStringLiteralsTool(_fixture.Workspace);

      await AssertPlainNameNotFoundAsync(() => tool.FindStringLiteralsAsync(projectName: PlainName, cancellationToken: CT));
   }

   [Fact]
   public async Task SearchSymbols_PlainNameOfMultiTargetProject_ThrowsProjectNotFound()
   {
      var tool = new SearchSymbolsTool(_fixture.Workspace);

      await AssertPlainNameNotFoundAsync(() => tool.SearchSymbolsAsync("InternalOnly", project: PlainName, cancellationToken: CT));
   }

   [Fact]
   public async Task FindSymbols_PlainNameOfMultiTargetProject_ThrowsProjectNotFound()
   {
      var tool = new FindSymbolsTool(_fixture.Workspace);

      await AssertPlainNameNotFoundAsync(() => tool.FindSymbolsAsync(kinds: [SymbolKindFilter.Class], project: PlainName, cancellationToken: CT));
   }

   private const string PlainName = "MultiTargetTestProject";

   private static async Task AssertPlainNameNotFoundAsync(Func<Task> action)
   {
      var ex = await Assert.ThrowsAsync<ToolException>(action);

      Assert.Equal(
         (ErrorCodes.ProjectNotFound, $"Project not found: {PlainName}", "Available projects: MultiTargetTestProject(net10.0), MultiTargetTestProject(net11.0)"),
         (ex.Code, ex.Message, ex.Hint));
   }
}
