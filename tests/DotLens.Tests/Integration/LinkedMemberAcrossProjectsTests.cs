using System.Reflection;
using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Navigation;
using DotLens.Tools.Refactoring;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers find_references, analyze_change_impact, analyze_method, find_callers and rename_symbol on an interface member
/// that a class links to a member of a project that does not depend on the searched member's project.
/// </summary>
public class LinkedMemberAcrossProjectsTests
{
   private static CancellationToken CT => TestContext.Current.CancellationToken;

   private const string InterfaceA = """
namespace A;
public interface IA { void M(); }
public static class UsesA { public static void Run(IA x) => x.M(); }
""";

   private const string InterfaceB = """
namespace B;
public interface IB { void M(); }
public static class UsesB { public static void Run(IB x) => x.M(); }
""";

   private const string BothOfAB = """
namespace C;
public sealed class Both : A.IA, B.IB { public void M() { } }
public static class UsesC
{
    public static void Run(Both b) => b.M();
    public static void Run2(A.IA a) => a.M();
}
""";

   private const string FirstClear = """
namespace Shared;
public interface IClear { void Clear(); }
public static class FirstUses { public static void Run(IClear c) => c.Clear(); }
""";

   private const string SecondClear = """
namespace Shared;
public interface IClear { void Clear(); }
public static class SecondUses { public static void Run(IClear c) => c.Clear(); }
""";

   private const string BothOfAliases = """
extern alias AA;
extern alias BB;
namespace Third;
public sealed class Both : AA::Shared.IClear, BB::Shared.IClear { public void Clear() { } }
public static class ThirdUses
{
    public static void Run(Both b) => b.Clear();
    public static void Run2(AA::Shared.IClear a) => a.Clear();
}
""";

   /// <summary>
   /// The layouts by name. In DependentInterfaces, B depends on A, so Roslyn searches B for IA.M but links IB.M only
   /// when it reaches C.
   /// </summary>
   public static TheoryData<string> Layouts => ["Interfaces", "DependentInterfaces", "Aliases"];

   [Theory]
   [MemberData(nameof(Layouts))]
   public async Task FindReferencesAnalyzeChangeImpactAndAnalyzeMethod_InterfaceMemberLinkedToAnotherProjectsMember_ListTheUsesInThatProject(string layout)
   {
      var (solution, lookup, _) = CreateLayout(layout);
      await AssertNoErrorsAsync(solution);
      var view = FakeReadOnlyWorkspace(solution);
      string[] expected = layout != "Aliases"
         ? ["A.cs:3:63", "B.cs:3:63", "C.cs:5:41", "C.cs:6:42"]
         : ["First.cs:3:71", "Second.cs:3:72", "Third.cs:7:41", "Third.cs:8:55"];

      var references = await new FindReferencesTool(view, new SymbolLookupService(view)).FindReferencesAsync(lookup, cancellationToken: CT);
      var impact = await new AnalyzeChangeImpactTool(view, new SymbolLookupService(view)).AnalyzeChangeImpactAsync(lookup, ChangeType.Rename, "Renamed", cancellationToken: CT);
      var analysis = await new AnalyzeMethodTool(view, new SymbolLookupService(view)).AnalyzeMethodAsync(lookup, cancellationToken: CT);

      Assert.Equivalent(
         expected,
         (references.Data.References ?? throw new InvalidOperationException("Compact verbosity lists references")).Select(site => Site(site.FilePath, site.Line, site.Column)),
         strict: true);
      Assert.Equal(4, references.Data.TotalReferences);
      Assert.Equivalent(
         expected,
         (impact.Data.ImpactedLocations ?? throw new InvalidOperationException("Compact verbosity lists locations")).Select(site => Site(site.FilePath, site.Line, site.Column)),
         strict: true);
      Assert.Equal(4, impact.Data.ReferenceCount);
      Assert.Equivalent(
         expected,
         (analysis.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers")).Select(site => Site(site.FilePath, site.Line, site.Column)),
         strict: true);
      Assert.Equal(4, analysis.Data.CallerCount);
   }

   /// <summary>
   /// find_callers lists the other project's call through the member that it binds to, as Both.M implements both
   /// members, see ReferenceSearch.FindSharedMembersAsync.
   /// </summary>
   [Theory]
   [MemberData(nameof(Layouts))]
   public async Task FindCallers_InterfaceMemberLinkedToAnotherProjectsMember_ListsTheCallOfThatMemberThroughIt(string layout)
   {
      var (solution, lookup, _) = CreateLayout(layout);
      var view = FakeReadOnlyWorkspace(solution);
      (string, string?)[] expected = layout != "Aliases"
         ? [("A.cs:3:63", null), ("B.cs:3:63", "B.IB"), ("C.cs:5:41", "C.Both"), ("C.cs:6:42", null)]
         : [("First.cs:3:71", null), ("Second.cs:3:72", "Shared.IClear"), ("Third.cs:7:41", "Third.Both"), ("Third.cs:8:55", null)];

      var callers = await new FindCallersTool(view, new SymbolLookupService(view)).FindCallersAsync(lookup, cancellationToken: CT);

      Assert.Equivalent(
         expected,
         (callers.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers"))
            .Select(caller => (Site(caller.Location.FilePath, caller.Location.Line, caller.Location.Column), caller.Through?.ContainingType)),
         strict: true);
      Assert.Equal(4, callers.Data.TotalCallers);
   }

   [Theory]
   [MemberData(nameof(Layouts))]
   public async Task RenameSymbol_InterfaceMemberLinkedToAnotherProjectsMember_RenamesTheUsesInThatProject(string layout)
   {
      var (solution, lookup, files) = CreateLayout(layout);

      var (renamed, preview) = await RenameAsync(solution, lookup, "Renamed");

      var name = layout != "Aliases" ? "M" : "Clear";
      var expected = files.ToDictionary(file => file.File, file => file.Code
         .Replace($"void {name}()", "void Renamed()", StringComparison.Ordinal)
         .Replace($".{name}()", ".Renamed()", StringComparison.Ordinal));
      Assert.Equal(expected, preview);
      Assert.Equal(expected, await GetTextsAsync(renamed, solution));
      await AssertNoErrorsAsync(renamed);
   }

   /// <summary>
   /// OwnB in B implements IB, so B compiles only when the rename also reaches OwnB.M, which no search from IA.M's
   /// project finds.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_LinkedMemberImplementedInItsOwnProject_RenamesTheImplementation()
   {
      var ownB = InterfaceB + """

public sealed class OwnB : IB { public void M() { } public static void Call(OwnB o) => o.M(); }
""";
      var solution = CreateInterfaces(ownB, out var files);
      await AssertNoErrorsAsync(solution);
      var lookup = new LookupByName { Name = "IA.M", Project = "A" };
      var view = FakeReadOnlyWorkspace(solution);

      var references = await new FindReferencesTool(view, new SymbolLookupService(view)).FindReferencesAsync(lookup, cancellationToken: CT);
      var (renamed, preview) = await RenameAsync(solution, lookup, "Renamed");

      Assert.Equivalent(
         new[] { "A.cs:3:63", "B.cs:3:63", "B.cs:4:90", "C.cs:5:41", "C.cs:6:42" },
         (references.Data.References ?? throw new InvalidOperationException("Compact verbosity lists references")).Select(site => Site(site.FilePath, site.Line, site.Column)),
         strict: true);
      var expected = files.ToDictionary(file => file.File, file => file.Code
         .Replace("void M()", "void Renamed()", StringComparison.Ordinal)
         .Replace(".M()", ".Renamed()", StringComparison.Ordinal));
      Assert.Equal(expected, preview);
      Assert.Equal(expected, await GetTextsAsync(renamed, solution));
      await AssertNoErrorsAsync(renamed);
   }

   /// <summary>
   /// Both links IA.Dispose to IB.Dispose, and OwnB.Dispose in B implements both IB.Dispose and IDisposable.Dispose.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_LinkedMemberImplementedAlongAMemberFromMetadata_RefusesTheRename(bool preview)
   {
      var solution = new AdhocWorkspace().CurrentSolution;
      (solution, var aId) = AddProject(solution, "A", ("A.cs", """
namespace A;
public interface IA { void Dispose(); }
public static class UsesA { public static void Run(IA x) => x.Dispose(); }
"""), []);
      (solution, var bId) = AddProject(solution, "B", ("B.cs", """
namespace B;
public interface IB { void Dispose(); }
public sealed class OwnB : IB, System.IDisposable { public void Dispose() { } }
"""), []);
      (solution, _) = AddProject(solution, "C", ("C.cs", """
namespace C;
public sealed class Both : A.IA, B.IB { public void Dispose() { } }
"""), [new ProjectReference(aId), new ProjectReference(bId)]);
      await AssertNoErrorsAsync(solution);

      await AssertRenameRefusedAsync(
         solution,
         new LookupByName { Name = "IA.Dispose", Project = "A" },
         preview,
         "Cannot rename A.IA.Dispose(): it would also rename B.OwnB.Dispose(), which implements System.IDisposable.Dispose(). System.IDisposable.Dispose() is declared in metadata and keeps its name. Under another name, B.OwnB.Dispose() would no longer implement System.IDisposable.Dispose(). Nothing was renamed.");
   }

   /// <summary>
   /// First and Second each declare IClear, which List&lt;int&gt;.Clear implements for their C, so a search of either
   /// IClear.Clear links the other and the calls of List&lt;int&gt;.Clear in Second and Third.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_SameNamedInterfacesThatAMemberFromMetadataImplements_RefusesTheRename(bool preview)
   {
      const string first = """
using System.Collections.Generic;
public interface IClear { void Clear(); }
public sealed class C : List<int>, IClear { }
public static class Uses
{
    public static void Run(C c, IClear m, List<int> l)
    {
        c.Clear();
        m.Clear();
        l.Clear();
    }
}
""";
      const string third = """
using System.Collections.Generic;
public static class ThirdUses
{
    public static void Run(List<int> l, Queue<int> q)
    {
        l.Clear();
        q.Clear();
    }
}
""";
      var solution = new AdhocWorkspace().CurrentSolution;
      (solution, var firstId) = AddProject(solution, "First", ("First.cs", first), []);
      (solution, var secondId) = AddProject(solution, "Second", ("Second.cs", first + "\npublic sealed class D : Queue<int>, IClear { }\n"), []);
      (solution, _) = AddProject(solution, "Third", ("Third.cs", third), [new ProjectReference(firstId), new ProjectReference(secondId)]);
      await AssertNoErrorsAsync(solution);

      await AssertRenameRefusedAsync(
         solution,
         new LookupByName { Name = "IClear.Clear", Project = "First" },
         preview,
         "Cannot rename IClear.Clear(): System.Collections.Generic.List<int>.Clear() implements it for C. System.Collections.Generic.List<int>.Clear() is declared in metadata and keeps its name. Under another name, IClear.Clear() would have no implementation in C, so the code would not compile. Nothing was renamed.");
   }

   /// <summary>
   /// D depends on B and E, and BothD links IB.M to IE.M. E depends on none of the others, so only a search from IB.M's
   /// links reaches E's call.
   /// </summary>
   [Fact]
   public async Task FindReferencesAndRenameSymbol_LinkThroughALinkedMember_ReachTheUsesOfEachLinkedMember()
   {
      const string interfaceE = """
namespace E;
public interface IE { void M(); }
public static class UsesE { public static void Run(IE x) => x.M(); }
""";
      const string bothOfBE = """
namespace D;
public sealed class BothD : B.IB, E.IE { public void M() { } }
""";
      var solution = CreateInterfaces(InterfaceB, out var files);
      (solution, var eId) = AddProject(solution, "E", ("E.cs", interfaceE), []);
      var bId = solution.Projects.Single(project => project.Name == "B").Id;
      (solution, _) = AddProject(solution, "D", ("D.cs", bothOfBE), [new ProjectReference(bId), new ProjectReference(eId)]);
      files = [.. files, ("E.cs", interfaceE), ("D.cs", bothOfBE)];
      await AssertNoErrorsAsync(solution);
      var lookup = new LookupByName { Name = "IA.M", Project = "A" };
      var view = FakeReadOnlyWorkspace(solution);

      var references = await new FindReferencesTool(view, new SymbolLookupService(view)).FindReferencesAsync(lookup, cancellationToken: CT);
      var (renamed, preview) = await RenameAsync(solution, lookup, "Renamed");

      Assert.Equivalent(
         new[] { "A.cs:3:63", "B.cs:3:63", "C.cs:5:41", "C.cs:6:42", "E.cs:3:63" },
         (references.Data.References ?? throw new InvalidOperationException("Compact verbosity lists references")).Select(site => Site(site.FilePath, site.Line, site.Column)),
         strict: true);
      var expected = files.ToDictionary(file => file.File, file => file.Code
         .Replace("void M()", "void Renamed()", StringComparison.Ordinal)
         .Replace(".M()", ".Renamed()", StringComparison.Ordinal));
      Assert.Equal(expected, preview);
      Assert.Equal(expected, await GetTextsAsync(renamed, solution));
      await AssertNoErrorsAsync(renamed);
   }

   /// <summary>
   /// A generator in B writes a call of IB.M. When B depends on A, Roslyn searches B for IA.M before it links IB.M,
   /// and the generated call is B's only use of IB.M.
   /// </summary>
   [Theory]
   [InlineData(false)]
   [InlineData(true)]
   public async Task FindReferencesAnalyzeChangeImpactAndAnalyzeMethod_GeneratedUseOfLinkedMember_ListTheGeneratedUse(bool bDependsOnA)
   {
      var solution = CreateInterfaces(bDependsOnA ? "namespace B;\npublic interface IB { void M(); }" : InterfaceB, out _, bDependsOnA);
      solution = AddGenerator(solution, "B");
      await AssertNoErrorsAsync(solution);
      var lookup = new LookupByName { Name = "IA.M", Project = "A" };
      var view = FakeReadOnlyWorkspace(solution);
      string[] expected = bDependsOnA
         ? ["A.cs:3:63", "Generated.g.cs:1:77", "C.cs:5:41", "C.cs:6:42"]
         : ["A.cs:3:63", "B.cs:3:63", "Generated.g.cs:1:77", "C.cs:5:41", "C.cs:6:42"];

      var references = await new FindReferencesTool(view, new SymbolLookupService(view)).FindReferencesAsync(lookup, cancellationToken: CT);
      var impact = await new AnalyzeChangeImpactTool(view, new SymbolLookupService(view)).AnalyzeChangeImpactAsync(lookup, ChangeType.Rename, "Renamed", cancellationToken: CT);
      var analysis = await new AnalyzeMethodTool(view, new SymbolLookupService(view)).AnalyzeMethodAsync(lookup, cancellationToken: CT);

      var sites = references.Data.References ?? throw new InvalidOperationException("Compact verbosity lists references");
      Assert.Equivalent(expected, sites.Select(site => Site(site.FilePath, site.Line, site.Column)), strict: true);
      Assert.Equal(expected.Length, references.Data.TotalReferences);
      Assert.Equal(["Generated.g.cs:1:77"], sites.Where(site => site.IsGenerated).Select(site => Site(site.FilePath, site.Line, site.Column)));
      Assert.Equivalent(
         expected,
         (impact.Data.ImpactedLocations ?? throw new InvalidOperationException("Compact verbosity lists locations")).Select(site => Site(site.FilePath, site.Line, site.Column)),
         strict: true);
      Assert.Equal(expected.Length, impact.Data.ReferenceCount);
      Assert.Equivalent(
         expected,
         (analysis.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers")).Select(site => Site(site.FilePath, site.Line, site.Column)),
         strict: true);
      Assert.Equal(expected.Length, analysis.Data.CallerCount);
   }

   /// <summary>
   /// A generator writes a call of IB.M in B, which only the search of the linked member reaches, or in C, which
   /// Roslyn's rename reaches. A rename edits no generated document, so the generator's call names the old member.
   /// </summary>
   [Theory]
   [InlineData("B")]
   [InlineData("C")]
   public async Task RenameSymbol_GeneratedUseOfLinkedMember_LeavesTheGeneratedUse(string generatorProject)
   {
      var solution = CreateInterfaces(InterfaceB, out var files);
      solution = AddGenerator(solution, generatorProject);

      var (renamed, preview) = await RenameAsync(solution, new LookupByName { Name = "IA.M", Project = "A" }, "Renamed");

      var expected = files.ToDictionary(file => file.File, file => file.Code
         .Replace("void M()", "void Renamed()", StringComparison.Ordinal)
         .Replace(".M()", ".Renamed()", StringComparison.Ordinal));
      Assert.Equal(expected, preview);
      Assert.Equal(expected, await GetTextsAsync(renamed, solution));
      var project = renamed.Projects.Single(project => project.Name == generatorProject);
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
      Assert.Equal(
         ["Generated.g.cs:1:77 CS1061"],
         compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic =>
         {
            var span = diagnostic.Location.GetLineSpan();
            return $"{Site(span.Path, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1)} {diagnostic.Id}";
         }));
   }

   private static (Solution Solution, LookupByName Lookup, (string File, string Code)[] Files) CreateLayout(string layout)
   {
      if (layout != "Aliases")
         return (CreateInterfaces(InterfaceB, out var files, layout == "DependentInterfaces"), new LookupByName { Name = "IA.M", Project = "A" }, files);

      var solution = new AdhocWorkspace().CurrentSolution;
      (solution, var firstId) = AddProject(solution, "First", ("First.cs", FirstClear), []);
      (solution, var secondId) = AddProject(solution, "Second", ("Second.cs", SecondClear), []);
      (solution, _) = AddProject(solution, "Third", ("Third.cs", BothOfAliases), [new ProjectReference(firstId, aliases: ["AA"]), new ProjectReference(secondId, aliases: ["BB"])]);
      return (solution, new LookupByName { Name = "IClear.Clear", Project = "First" }, [("First.cs", FirstClear), ("Second.cs", SecondClear), ("Third.cs", BothOfAliases)]);
   }

   /// <summary>
   /// Returns the solution with A, B with <paramref name="interfaceB"/>, and C, which depends on both.
   /// </summary>
   /// <param name="bDependsOnA">Whether B also depends on A.</param>
   private static Solution CreateInterfaces(string interfaceB, out (string File, string Code)[] files, bool bDependsOnA = false)
   {
      var solution = new AdhocWorkspace().CurrentSolution;
      (solution, var aId) = AddProject(solution, "A", ("A.cs", InterfaceA), []);
      (solution, var bId) = AddProject(solution, "B", ("B.cs", interfaceB), bDependsOnA ? [new ProjectReference(aId)] : []);
      (solution, _) = AddProject(solution, "C", ("C.cs", BothOfAB), [new ProjectReference(aId), new ProjectReference(bId)]);
      files = [("A.cs", InterfaceA), ("B.cs", interfaceB), ("C.cs", BothOfAB)];
      return solution;
   }

   /// <summary>
   /// Returns the solution that an applied rename writes, and the text of each file that its preview changes, by file
   /// name.
   /// </summary>
   private static async Task<(Solution Renamed, Dictionary<string, string> Preview)> RenameAsync(Solution solution, SymbolLookup target, string newName)
   {
      var workspace = FakeWorkspace(solution);
      Solution? applied = null;
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).ReturnsLazily((Solution newSolution, CancellationToken _) =>
      {
         applied = newSolution;
         return true;
      });
      var tool = new RenameSymbolTool(workspace, new SymbolLookupService(workspace));

      var preview = await tool.RenameSymbolAsync(target, newName, preview: true, verbosity: ToolResultVerbosity.Full, cancellationToken: CT);
      var apply = await tool.RenameSymbolAsync(target, newName, preview: false, verbosity: ToolResultVerbosity.Full, cancellationToken: CT);

      Assert.True(preview.Data.Preview);
      Assert.True(apply.Data.Applied);
      Assert.Equal(preview.Data.TotalFiles, preview.Data.Changes.Count);
      var texts = new Dictionary<string, string>();
      foreach (var file in preview.Data.Changes)
      {
         var document = solution.Projects.SelectMany(project => project.Documents).Single(document => document.FilePath == file.FilePath);
         var text = await document.GetTextAsync(CT);
         var changes = (file.Changes ?? throw new InvalidOperationException("Full verbosity lists the changes")).Select(change => new TextChange(
            TextSpan.FromBounds(Position(text, change.StartLine, change.StartColumn), Position(text, change.EndLine, change.EndColumn)),
            change.NewText ?? throw new InvalidOperationException("Full verbosity lists the new text")));
         texts.Add(document.Name, text.WithChanges(changes).ToString());
      }

      return (applied ?? throw new InvalidOperationException("The rename applies a solution"), texts);

      static int Position(SourceText text, int? line, int? column) =>
         text.Lines.GetPosition(new LinePosition(
            (line ?? throw new InvalidOperationException("Full verbosity lists the span")) - 1,
            (column ?? throw new InvalidOperationException("Full verbosity lists the span")) - 1));
   }

   private static async Task AssertRenameRefusedAsync(Solution solution, SymbolLookup target, bool preview, string expectedMessage)
   {
      var workspace = FakeWorkspace(solution);

      var exception = await Assert.ThrowsAsync<ToolException>(() => new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, "Renamed", preview, cancellationToken: CT));

      Assert.Equal(ErrorCodes.NotSupported, exception.Code);
      Assert.Equal(expectedMessage, exception.Message);
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).MustNotHaveHappened();
   }

   /// <summary>
   /// Returns the text of each document of <paramref name="renamed"/> that differs from <paramref name="solution"/>, by
   /// file name.
   /// </summary>
   private static async Task<Dictionary<string, string>> GetTextsAsync(Solution renamed, Solution solution)
   {
      var texts = new Dictionary<string, string>();
      foreach (var documentId in renamed.GetChanges(solution).GetProjectChanges().SelectMany(changes => changes.GetChangedDocuments()))
      {
         var document = renamed.GetDocument(documentId) ?? throw new InvalidOperationException("The renamed solution holds the document");
         texts.Add(document.Name, (await document.GetTextAsync(CT)).ToString());
      }

      return texts;
   }

   private static async Task AssertNoErrorsAsync(Solution solution)
   {
      foreach (var project in solution.Projects)
      {
         var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic.ToString()));
      }
   }

   private static string Site(string? filePath, int line, int column) => $"{Path.GetFileName(filePath)}:{line}:{column}";

   private static IReadOnlyWorkspace FakeReadOnlyWorkspace(Solution solution)
   {
      var view = A.Fake<IReadOnlyWorkspace>();
      A.CallTo(() => view.Solution).Returns(solution);
      A.CallTo(() => view.EnsureSolutionLoaded()).Returns(solution);
      A.CallTo(() => view.UseAbsolutePaths).Returns(true);
      A.CallTo(() => view.FormatPath(A<string?>._)).ReturnsLazily((string? path) => path ?? "");
      return view;
   }

   private static IWorkspace FakeWorkspace(Solution solution)
   {
      var workspace = A.Fake<IWorkspace>();
      A.CallTo(() => workspace.WriteLock).Returns(new AsyncLock());
      A.CallTo(() => workspace.Solution).Returns(solution);
      A.CallTo(() => workspace.EnsureSolutionLoaded()).Returns(solution);
      A.CallTo(() => workspace.IsSolutionLoaded).Returns(true);
      A.CallTo(() => workspace.UseAbsolutePaths).Returns(true);
      A.CallTo(() => workspace.FormatPath(A<string?>._)).ReturnsLazily((string? path) => path ?? "");
      return workspace;
   }

   private static (Solution Solution, ProjectId Project) AddProject(
      Solution solution, string name, (string File, string Code) file, ProjectReference[] references)
   {
      var projectId = ProjectId.CreateNewId();
      solution = solution.AddProject(ProjectInfo.Create(
         projectId,
         VersionStamp.Create(),
         name,
         name,
         LanguageNames.CSharp,
         compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
         parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
         metadataReferences: TestHelpers.CoreReferences,
         projectReferences: references));
      solution = solution.AddDocument(DocumentId.CreateNewId(projectId), file.File, SourceText.From(file.Code), filePath: Path.Combine(Path.GetTempPath(), "LinkedMember", name, file.File));
      return (solution, projectId);
   }

   /// <summary>
   /// Returns the solution with <see cref="CallOfIBGenerator"/> in <paramref name="projectName"/>.
   /// </summary>
   private static Solution AddGenerator(Solution solution, string projectName) =>
      solution.AddAnalyzerReference(
         solution.Projects.Single(project => project.Name == projectName).Id,
         new AnalyzerFileReference(typeof(CallOfIBGenerator).Assembly.Location, new LoadedAssemblyLoader()));

   private sealed class LoadedAssemblyLoader : IAnalyzerAssemblyLoader
   {
      public void AddDependencyLocation(string fullPath)
      {
      }

      public Assembly LoadFromPath(string fullPath) => typeof(CallOfIBGenerator).Assembly;
   }
}

// Only the tests' own process loads this generator, so the rules for a generator that a compiler loads do not apply.
#pragma warning disable RS1036, RS1038, RS1041
/// <summary>
/// Writes Generated.g.cs, which calls IB.M, in a compilation that sees B.IB.
/// </summary>
/// <remarks>
/// Every project that references the test assembly as an analyzer runs it; see <see cref="TestGenerators"/>.
/// </remarks>
[Generator]
internal sealed class CallOfIBGenerator : IIncrementalGenerator
#pragma warning restore RS1036, RS1038, RS1041
{
   public void Initialize(IncrementalGeneratorInitializationContext context) =>
      context.RegisterSourceOutput(
         context.CompilationProvider.Select((compilation, _) => compilation.GetTypeByMetadataName("B.IB") is not null),
         (output, seesIB) =>
         {
            if (seesIB)
               output.AddSource("Generated.g.cs", "public static class Generated { public static void Run(global::B.IB x) => x.M(); }");
         });
}
