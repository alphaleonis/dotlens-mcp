using DotLens.Infrastructure;
using DotLens.Infrastructure.Results;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Analysis;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Navigation;
using DotLens.Tools.Search;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Shared;

/// <summary>
/// Covers that the tools which merge results through <see cref="ReferenceSearch.DeclarationComparer"/>,
/// <see cref="ReferenceSearch.SiteComparer"/> or <see cref="ReferenceSearch.HaveSameDeclaration"/> keep apart the
/// results of Foo.cs and foo.cs, two files on a disk that respects letter case.
/// </summary>
/// <remarks>
/// The tests write the files to a temporary directory, because a checkout on Windows or macOS cannot hold both.
/// </remarks>
public sealed class FilesDifferingInCaseTests : IDisposable
{
   private readonly TempDirectory _directory = new();

   private const string TargetSource = """
      public static class Target
      {
         public static void Run(string text) { }
      }
      """;

   private const string UpperCallerSource = """class A { void M() { Target.Run("case"); } }""";

   private const string LowerCallerSource = """class B { void M() { Target.Run("case"); } }""";

   private const string WidgetSource = """
      public static class Widget
      {
         [System.Obsolete]
         public static void Run() { }

         private static void Unused() { }
      }
      """;

   private const string AppSource = """
      extern alias first;
      extern alias second;

      public class Caller
      {
         public void Call()
         {
            first::Widget.Run();
            second::Widget.Run();
         }
      }
      """;

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   public void Dispose() => _directory.Dispose();

   [Fact]
   public async Task FindReferences_CallsAtOneSpanOfFilesDifferingInCase_ListsBoth()
   {
      var workspace = await CreateCallSitesWorkspaceAsync();

      var result = await new FindReferencesTool(workspace, new SymbolLookupService(workspace)).FindReferencesAsync(
         new LookupByName { Name = "Target.Run" }, cancellationToken: CT);

      Assert.Equivalent(
         new[] { ("Foo.cs", 1, 29), ("foo.cs", 1, 29) },
         (result.Data.References ?? []).Select(r => (Path.GetFileName(r.FilePath), r.Line, r.Column)),
         strict: true);
      Assert.Equal(2, result.Data.TotalReferences);
   }

   [Fact]
   public async Task FindCallers_CallsAtOneSpanOfFilesDifferingInCase_ListsBoth()
   {
      var workspace = await CreateCallSitesWorkspaceAsync();

      var result = await new FindCallersTool(workspace, new SymbolLookupService(workspace)).FindCallersAsync(
         new LookupByName { Name = "Target.Run" }, cancellationToken: CT);

      Assert.Equivalent(
         new[] { ("A", "Foo.cs", 1, 29), ("B", "foo.cs", 1, 29) },
         (result.Data.Callers ?? []).Select(c => (
            c.CallingSymbol?.ContainingType, Path.GetFileName(c.Location.FilePath), c.Location.Line, c.Location.Column)),
         strict: true);
      Assert.Equal(2, result.Data.TotalCallers);
   }

   [Fact]
   public async Task AnalyzeMethod_CallsAtOneSpanOfFilesDifferingInCase_ListsBothCallers()
   {
      var workspace = await CreateCallSitesWorkspaceAsync();

      var result = await new AnalyzeMethodTool(workspace, new SymbolLookupService(workspace)).AnalyzeMethodAsync(
         new LookupByName { Name = "Target.Run" }, cancellationToken: CT);

      Assert.Equivalent(
         new[] { ("Foo.cs", 1, 29), ("foo.cs", 1, 29) },
         (result.Data.Callers ?? []).Select(c => (Path.GetFileName(c.FilePath), c.Line, c.Column)),
         strict: true);
      Assert.Equal(2, result.Data.CallerCount);
   }

   [Fact]
   public async Task AnalyzeChangeImpact_CallsAtOneSpanOfFilesDifferingInCase_ListsBoth()
   {
      var workspace = await CreateCallSitesWorkspaceAsync();

      var result = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace)).AnalyzeChangeImpactAsync(
         new LookupByName { Name = "Target.Run" }, ChangeType.Rename, newValue: "Go", cancellationToken: CT);

      Assert.Equivalent(
         new[] { ("Foo.cs", 1, 29), ("foo.cs", 1, 29) },
         (result.Data.ImpactedLocations ?? []).Select(l => (Path.GetFileName(l.FilePath), l.Line, l.Column)),
         strict: true);
      Assert.Equal(2, result.Data.ReferenceCount);
   }

   [Fact]
   public async Task FindStringLiterals_LiteralsAtOneSpanOfFilesDifferingInCase_ListsBoth()
   {
      var workspace = await CreateCallSitesWorkspaceAsync();

      var result = await new FindStringLiteralsTool(workspace).FindStringLiteralsAsync("case", exactMatch: true, cancellationToken: CT);

      Assert.Equivalent(
         new[] { ("Foo.cs", 1, 33), ("foo.cs", 1, 33) },
         result.Data.Select(l => (Path.GetFileName(l.FilePath), l.Line, l.Column)),
         strict: true);
   }

   [Fact]
   public async Task FindSymbols_DeclarationsAtOneSpanOfFilesDifferingInCase_ListsBoth()
   {
      var workspace = await CreateDeclarationsWorkspaceAsync();

      var result = await new FindSymbolsTool(workspace).FindSymbolsAsync(name: "Widget", cancellationToken: CT);

      Assert.Equivalent(new[] { ("Widget", "Foo.cs", 1), ("Widget", "foo.cs", 1) }, Positions(result.Data.Items), strict: true);
   }

   [Fact]
   public async Task SearchSymbols_DeclarationsAtOneSpanOfFilesDifferingInCase_ListsBoth()
   {
      var workspace = await CreateDeclarationsWorkspaceAsync();

      var result = await new SearchSymbolsTool(workspace).SearchSymbolsAsync("Widget", cancellationToken: CT);

      Assert.Equivalent(new[] { ("Widget", "Foo.cs", 1), ("Widget", "foo.cs", 1) }, Positions(result.Data.Items), strict: true);
   }

   [Fact]
   public async Task GetAttributes_DeclarationsAtOneSpanOfFilesDifferingInCase_ListsBoth()
   {
      var workspace = await CreateDeclarationsWorkspaceAsync();

      var result = await new GetAttributesTool(workspace).GetAttributesAsync("Obsolete", cancellationToken: CT);

      Assert.Equivalent(new[] { ("Run", "Foo.cs", 4), ("Run", "foo.cs", 4) }, Positions(result.Data), strict: true);
   }

   [Fact]
   public async Task FindUnusedCode_DeclarationsAtOneSpanOfFilesDifferingInCase_ListsBoth()
   {
      var workspace = await CreateDeclarationsWorkspaceAsync();

      var result = await new FindUnusedCodeTool(workspace).FindUnusedCodeAsync(verbosity: ToolResultVerbosity.Full, cancellationToken: CT);

      Assert.Equivalent(
         new[] { ("Unused", "Foo.cs", 6), ("Unused", "foo.cs", 6), ("Caller", "App.cs", 4), ("Call", "App.cs", 6) },
         Positions(result.Data.UnusedSymbols),
         strict: true);
   }

   [Fact]
   public async Task GetOutgoingCalls_CalleesAtOneSpanOfFilesDifferingInCase_ListsBoth()
   {
      var workspace = await CreateDeclarationsWorkspaceAsync();

      var result = await new GetOutgoingCallsTool(workspace, new SymbolLookupService(workspace)).GetOutgoingCallsAsync(
         new LookupByName { Name = "Caller.Call" }, cancellationToken: CT);

      Assert.Equivalent(
         new[] { ("Run", "Foo.cs", 4), ("Run", "foo.cs", 4) },
         Positions((result.Data.OutgoingCalls ?? []).Select(c => c.Symbol)),
         strict: true);
      Assert.Equal(2, result.Data.OutgoingCallCount);
   }

   private static List<(string Name, string? File, int Line)> Positions(IEnumerable<SymbolResponse> symbols) =>
      [.. symbols.Select(s => (s.Name, Path.GetFileName(s.Location?.FilePath), s.Location?.Line ?? 0))];

   /// <summary>
   /// Creates one project where class A in Foo.cs and class B in foo.cs call Target.Run with a literal, each at the
   /// same span.
   /// </summary>
   private async Task<IReadOnlyWorkspace> CreateCallSitesWorkspaceAsync()
   {
      SkipUnlessDiskRespectsCase();

      var (solution, _) = AddProject(
         new AdhocWorkspace().CurrentSolution,
         "CaseLib",
         [("Target.cs", TargetSource), ("Foo.cs", UpperCallerSource), ("foo.cs", LowerCallerSource)],
         []);
      return await CreateWorkspaceAsync(solution);
   }

   /// <summary>
   /// Creates First, which declares Widget in Foo.cs, Second, which declares it in foo.cs at the same span, and App,
   /// whose Caller.Call calls Widget.Run of each through an extern alias.
   /// </summary>
   private async Task<IReadOnlyWorkspace> CreateDeclarationsWorkspaceAsync()
   {
      SkipUnlessDiskRespectsCase();

      var (solution, first) = AddProject(new AdhocWorkspace().CurrentSolution, "First", [("Foo.cs", WidgetSource)], []);
      (solution, var second) = AddProject(solution, "Second", [("foo.cs", WidgetSource)], []);
      (solution, _) = AddProject(
         solution, "App", [("App.cs", AppSource)], [new ProjectReference(first, ["first"]), new ProjectReference(second, ["second"])]);
      return await CreateWorkspaceAsync(solution);
   }

   private void SkipUnlessDiskRespectsCase() =>
      Assert.SkipUnless(_directory.RespectsCase && !OperatingSystem.IsWindows(), "Needs a file system that respects letter case, off Windows.");

   private (Solution Solution, ProjectId Project) AddProject(
      Solution solution, string name, (string File, string Code)[] files, ProjectReference[] references)
   {
      var projectId = ProjectId.CreateNewId();
      solution = solution.AddProject(ProjectInfo.Create(
         projectId,
         VersionStamp.Create(),
         name,
         name,
         LanguageNames.CSharp,
         filePath: Path.Combine(_directory.FullPath, name, $"{name}.csproj"),
         compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
         parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
         metadataReferences: TestHelpers.CoreReferences,
         projectReferences: references));
      foreach (var (file, code) in files)
         solution = solution.AddDocument(DocumentId.CreateNewId(projectId), file, SourceText.From(code), filePath: _directory.Write(file, code));

      return (solution, projectId);
   }

   private static async Task<IReadOnlyWorkspace> CreateWorkspaceAsync(Solution solution)
   {
      foreach (var project in solution.Projects)
      {
         var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException($"{project.Name} compiles");
         Assert.Empty(compilation.GetDiagnostics(CT).Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => $"{project.Name}: {d}"));
      }

      var workspace = A.Fake<IReadOnlyWorkspace>();
      A.CallTo(() => workspace.Solution).Returns(solution);
      A.CallTo(() => workspace.EnsureSolutionLoaded()).Returns(solution);
      A.CallTo(() => workspace.UseAbsolutePaths).Returns(true);
      A.CallTo(() => workspace.FormatPath(A<string?>._)).ReturnsLazily((string? path) => path ?? "");
      return workspace;
   }
}
