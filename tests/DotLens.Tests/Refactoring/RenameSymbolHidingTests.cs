using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Refactoring;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Rename;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Refactoring;

/// <summary>
/// Covers rename_symbol, find_references and analyze_change_impact on members that hide a virtual member with new: a
/// rename of the hidden member leaves them, their overrides and their uses alone, see
/// ReferenceSearch.FindHidingOnlyMembersAsync.
/// </summary>
public class RenameSymbolHidingTests
{
   private static CancellationToken CT => TestContext.Current.CancellationToken;

   private const string HidingSource = """
public class Base
{
    public virtual void M() { }
}
public class Hide : Base
{
    public new virtual void M() => base.M();
}
public class Hide2 : Hide
{
    public override void M() { }
}
public abstract class HideAbs : Base
{
    public new abstract void M();
}
public class HideAbs2 : HideAbs
{
    public override void M() { }
}
public class HidePlain : Base
{
    public new void M() { }
}
/// <see cref="Hide.M"/>
public static class Uses
{
    public static void Run(Base b, Hide h, Hide2 h2, HideAbs a, HidePlain p)
    {
        b.M();
        h.M();
        h2.M();
        a.M();
        p.M();
        System.Action act = h.M;
    }
}

""";

   private const string OverrideSource = """
public class Over : Base
{
    public override void M() { }
}
public static class OverUses
{
    public static void Run(Over o) => o.M();
}

""";

   /// <summary>
   /// Without Over, nothing overrides Base.M, and Roslyn's rename of Base.M then also renames the members that hide it.
   /// </summary>
   [Theory]
   [InlineData(false)]
   [InlineData(true)]
   public async Task RenameSymbol_VirtualMemberThatMembersHideWithNew_LeavesTheHidingMembersAndTheirUses(bool withOverride)
   {
      var source = HidingSource + (withOverride ? OverrideSource : "");
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App", [("App.cs", source)]).Solution;

      var renamed = await RenameAsync(solution, "Base.M", "Renamed");

      var expected = source
         .Replace("public virtual void M()", "public virtual void Renamed()", StringComparison.Ordinal)
         .Replace("base.M()", "base.Renamed()", StringComparison.Ordinal)
         .Replace("b.M();", "b.Renamed();", StringComparison.Ordinal);
      if (withOverride)
      {
         expected = expected
            .Replace("""
               public class Over : Base
               {
                   public override void M() { }
               """, """
               public class Over : Base
               {
                   public override void Renamed() { }
               """, StringComparison.Ordinal)
            .Replace("o.M();", "o.Renamed();", StringComparison.Ordinal);
      }

      Assert.Equal(new Dictionary<string, string> { ["App.cs"] = expected }, renamed);
   }

   /// <summary>
   /// Hide.M hides Base.M, so its own rename reaches its override and its uses, and not Base.M or base.M().
   /// </summary>
   [Fact]
   public async Task RenameSymbol_MemberThatHidesWithNew_RenamesItsOverridesAndTheirUses()
   {
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App", [("App.cs", HidingSource)]).Solution;

      var renamed = await RenameAsync(solution, "Hide.M", "Renamed");

      var expected = HidingSource
         .Replace("public new virtual void M()", "public new virtual void Renamed()", StringComparison.Ordinal)
         .Replace("""
            public class Hide2 : Hide
            {
                public override void M() { }
            """, """
            public class Hide2 : Hide
            {
                public override void Renamed() { }
            """, StringComparison.Ordinal)
         .Replace("cref=\"Hide.M\"", "cref=\"Hide.Renamed\"", StringComparison.Ordinal)
         .Replace("h.M();", "h.Renamed();", StringComparison.Ordinal)
         .Replace("h2.M();", "h2.Renamed();", StringComparison.Ordinal)
         .Replace("act = h.M;", "act = h.Renamed;", StringComparison.Ordinal);
      Assert.Equal(new Dictionary<string, string> { ["App.cs"] = expected }, renamed);
   }

   [Fact]
   public async Task RenameSymbol_VirtualMemberThatAMemberInAnotherProjectHides_LeavesTheHidingMember()
   {
      const string library = """
public class Base
{
    public virtual void M() { }
}

""";
      const string app = """
public class Hide : Base
{
    public new virtual void M() { }
}
public class Hide2 : Hide
{
    public override void M() { }
}
public static class Uses
{
    public static void Run(Base b, Hide h) { b.M(); h.M(); }
}

""";
      var (solution, libraryId) = AddProject(new AdhocWorkspace().CurrentSolution, "Lib", [("Lib.cs", library)]);
      solution = AddProject(solution, "App", [("App.cs", app)], libraryId).Solution;

      var renamed = await RenameAsync(solution, "Base.M", "Renamed");

      Assert.Equal(
         new Dictionary<string, string>
         {
            ["Lib.cs"] = library.Replace("void M()", "void Renamed()", StringComparison.Ordinal),
            ["App.cs"] = app.Replace("b.M();", "b.Renamed();", StringComparison.Ordinal),
         },
         renamed);
   }

   /// <summary>
   /// ReSocket implements IPlug again, so its P implements IPlug.P. NewSocket.P only hides Socket.P.
   /// </summary>
   [Theory]
   [InlineData("IPlug.P")]
   [InlineData("Socket.P")]
   public async Task RenameSymbol_InterfaceMemberThatAHidingMemberImplementsAgain_RenamesItAndLeavesTheOtherHidingMember(string name)
   {
      const string source = """
public interface IPlug
{
    void P();
}
public class Socket : IPlug
{
    public virtual void P() { }
}
public class NewSocket : Socket
{
    public new virtual void P() { }
}
public class ReSocket : Socket, IPlug
{
    public new virtual void P() { }
}
public static class Uses
{
    public static void Run(IPlug i, Socket s, NewSocket n, ReSocket r) { i.P(); s.P(); n.P(); r.P(); }
}

""";
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App", [("App.cs", source)]).Solution;

      var renamed = await RenameAsync(solution, name, "Renamed");

      const string expected = """
public interface IPlug
{
    void Renamed();
}
public class Socket : IPlug
{
    public virtual void Renamed() { }
}
public class NewSocket : Socket
{
    public new virtual void P() { }
}
public class ReSocket : Socket, IPlug
{
    public new virtual void Renamed() { }
}
public static class Uses
{
    public static void Run(IPlug i, Socket s, NewSocket n, ReSocket r) { i.Renamed(); s.Renamed(); n.P(); r.Renamed(); }
}

""";
      Assert.Equal(new Dictionary<string, string> { ["App.cs"] = expected }, renamed);
   }

   /// <summary>
   /// Hide.M implements IOther.M, which Other.M implements too. They relate to Base.M only through Hide.M.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_VirtualMemberHiddenByAnInterfaceImplementation_LeavesTheInterfaceAndItsImplementations()
   {
      const string source = """
public interface IOther
{
    void M();
}
public class Base
{
    public virtual void M() { }
}
public class Hide : Base, IOther
{
    public new virtual void M() { }
}
public class Other : IOther
{
    public void M() { }
}
public static class Uses
{
    public static void Run(Base b, IOther o, Other x) { b.M(); o.M(); x.M(); }
}

""";
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App", [("App.cs", source)]).Solution;

      var renamed = await RenameAsync(solution, "Base.M", "Renamed");

      var expected = source
         .Replace("public virtual void M()", "public virtual void Renamed()", StringComparison.Ordinal)
         .Replace("b.M();", "b.Renamed();", StringComparison.Ordinal);
      Assert.Equal(new Dictionary<string, string> { ["App.cs"] = expected }, renamed);
   }

   [Fact]
   public async Task RenameSymbol_VirtualPropertyThatAPropertyHidesWithNew_LeavesTheHidingProperty()
   {
      const string source = """
public class Base
{
    public virtual int P { get; set; }
}
public class Hide : Base
{
    public new virtual int P { get; set; }
}
public static class Uses
{
    public static int Run(Base b, Hide h) { b.P = 1; h.P = 2; return b.P + h.P; }
}

""";
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App", [("App.cs", source)]).Solution;

      var renamed = await RenameAsync(solution, "Base.P", "Renamed");

      var expected = source
         .Replace("public virtual int P", "public virtual int Renamed", StringComparison.Ordinal)
         .Replace("b.P", "b.Renamed", StringComparison.Ordinal);
      Assert.Equal(new Dictionary<string, string> { ["App.cs"] = expected }, renamed);
   }

   /// <summary>
   /// Two projects compile one file, as the projects of a multi-targeted project do, and only one defines X. Each copy
   /// of the file gets the rename that the copy which compiles the #if block gets.
   /// </summary>
   [Theory]
   [InlineData(false)]
   [InlineData(true)]
   public async Task RenameSymbol_FileThatTwoProjectsCompileWithAHidingMemberUseInAnIfBlock_RenamesEachCopyAlike(bool firstDefinesX)
   {
      const string source = """
public class Base
{
    public virtual void M() { }
}
public class Hide : Base
{
    public new virtual void M() { }
}
public static class Uses
{
    public static void Run(Base b, Hide h)
    {
        b.M();
#if X
        h.M();
        b.M();
#endif
    }
}

""";
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App(a)", [("Shared.cs", source)], assemblyName: "App", symbols: firstDefinesX ? ["X"] : []).Solution;
      solution = AddProject(solution, "App(b)", [("Shared.cs", source)], assemblyName: "App", symbols: firstDefinesX ? [] : ["X"]).Solution;

      var renamed = await RenameCopiesAsync(solution, new LookupByName { Name = "Base.M" }, "Renamed");

      var referenceSource = source
         .Replace("public new virtual void M()", "public new virtual void N()", StringComparison.Ordinal)
         .Replace("h.M();", "h.N();", StringComparison.Ordinal);
      var reference = AddProject(new AdhocWorkspace().CurrentSolution, "App(a)", [("Shared.cs", referenceSource)], assemblyName: "App", symbols: firstDefinesX ? ["X"] : []);
      var referenceSolution = AddProject(reference.Solution, "App(b)", [("Shared.cs", referenceSource)], assemblyName: "App", symbols: firstDefinesX ? [] : ["X"]).Solution;
      var compilation = await (referenceSolution.GetProject(reference.Project) ?? throw new InvalidOperationException("The solution holds the project")).GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The project compiles");
      var hidden = Assert.Single(compilation.GetTypeByMetadataName("Base")?.GetMembers("M") ?? []);
      var plain = await Renamer.RenameSymbolAsync(referenceSolution, hidden, new SymbolRenameOptions(), "Renamed", CT);
      var expected = new List<(string File, string Text)>();
      foreach (var project in plain.Projects)
      {
         var text = (await project.Documents.Single().GetTextAsync(CT)).ToString();
         expected.Add(("Shared.cs", text.Replace("void N()", "void M()", StringComparison.Ordinal).Replace("h.N();", "h.M();", StringComparison.Ordinal)));
      }

      Assert.Equal(expected.Select(copy => copy.File), renamed.Select(copy => copy.File));
      Assert.Equal(expected[0].Text, renamed[0].Text);
      Assert.Equal(expected[1].Text, renamed[1].Text);
      Assert.Equal(
         source
            .Replace("public virtual void M()", "public virtual void Renamed()", StringComparison.Ordinal)
            .Replace("b.M();", "b.Renamed();", StringComparison.Ordinal),
         renamed[firstDefinesX ? 0 : 1].Text);
   }

   /// <summary>
   /// Two projects compile one file with no #if, so both copies keep Hide.M and its use.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_FileThatTwoProjectsCompileAlike_RenamesBothCopiesAndKeepsTheHidingMember()
   {
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App(a)", [("Shared.cs", HidingSource)], assemblyName: "App").Solution;
      solution = AddProject(solution, "App(b)", [("Shared.cs", HidingSource)], assemblyName: "App").Solution;

      var renamed = await RenameCopiesAsync(solution, new LookupByName { Name = "Base.M" }, "Renamed");

      var expected = HidingSource
         .Replace("public virtual void M()", "public virtual void Renamed()", StringComparison.Ordinal)
         .Replace("base.M()", "base.Renamed()", StringComparison.Ordinal)
         .Replace("b.M();", "b.Renamed();", StringComparison.Ordinal);
      Assert.Equal(["Shared.cs", "Shared.cs"], renamed.Select(copy => copy.File));
      Assert.All(renamed, copy => Assert.Equal(expected, copy.Text));
   }

   /// <summary>
   /// Only App(a) defines X, so h.M() calls Hide.M there and Base.M in App(b), and no one text of the file fits both.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_FileWhoseHidingMemberOnlyOneProjectCompiles_RefusesTheRename()
   {
      const string source = """
public class Base
{
    public virtual void M() { }
}
public class Hide : Base
{
#if X
    public new virtual void M() { }
#endif
}
public static class Uses
{
    public static void Run(Base b, Hide h) { b.M(); h.M(); }
}

""";
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App(a)", [("Shared.cs", source)], assemblyName: "App", symbols: ["X"]).Solution;
      solution = AddProject(solution, "App(b)", [("Shared.cs", source)], assemblyName: "App").Solution;
      var workspace = FakeWorkspace(solution);

      var exception = await Assert.ThrowsAsync<ToolException>(() => new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(new LookupByName { Name = "Base.M" }, "Renamed", preview: false, cancellationToken: CT));

      Assert.Equal(ErrorCodes.NotSupported, exception.Code);
      Assert.Equal(
         $"Cannot rename Base.M(): the name at line 13 of {Path.Combine(Path.GetTempPath(), "RenameHiding", "App", "Shared.cs")} names a member that only hides it in one project, and it names another member in project App(b), which compiles the same file. No single text of the file is right for both projects. Nothing was renamed.",
         exception.Message);
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).MustNotHaveHappened();
   }

   /// <summary>
   /// The project also lists App.cs in AdditionalFiles, so an additional document shares the source file's path.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_SourceFileThatIsAlsoAnAdditionalFile_LeavesTheHidingMember()
   {
      var (solution, projectId) = AddProject(new AdhocWorkspace().CurrentSolution, "App", [("App.cs", HidingSource)]);
      solution = solution.AddAdditionalDocument(DocumentId.CreateNewId(projectId), "App.cs", SourceText.From(HidingSource), filePath: Path.Combine(Path.GetTempPath(), "RenameHiding", "App", "App.cs"));

      var renamed = await RenameAsync(solution, "Base.M", "Renamed");

      var expected = HidingSource
         .Replace("public virtual void M()", "public virtual void Renamed()", StringComparison.Ordinal)
         .Replace("base.M()", "base.Renamed()", StringComparison.Ordinal)
         .Replace("b.M();", "b.Renamed();", StringComparison.Ordinal);
      Assert.Equal(new Dictionary<string, string> { ["App.cs"] = expected }, renamed);
   }

   /// <summary>
   /// Exp's explicit implementation of IFoo.M renames IFoo.M and Base.M, which Hide.M only hides.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_ExplicitImplementationOfAMemberThatAMemberHides_LeavesTheHidingMember()
   {
      const string source = """
public interface IFoo
{
    void M();
}
public class Exp : IFoo
{
    void IFoo.M() { }
}
public class Base : IFoo
{
    public virtual void M() { }
}
public class Hide : Base
{
    public new virtual void M() { }
}
public static class Uses
{
    public static void Run(IFoo f, Base b, Hide h) { f.M(); b.M(); h.M(); }
}

""";
      var (solution, projectId) = AddProject(new AdhocWorkspace().CurrentSolution, "App", [("App.cs", source)]);
      var document = (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).Documents.Single();

      var renamed = await RenameCopiesAsync(solution, new LookupByPosition { FilePath = document.FilePath ?? "", Line = 7, Column = 15 }, "Renamed");

      const string expected = """
public interface IFoo
{
    void Renamed();
}
public class Exp : IFoo
{
    void IFoo.Renamed() { }
}
public class Base : IFoo
{
    public virtual void Renamed() { }
}
public class Hide : Base
{
    public new virtual void M() { }
}
public static class Uses
{
    public static void Run(IFoo f, Base b, Hide h) { f.Renamed(); b.Renamed(); h.M(); }
}

""";
      Assert.Equal("App.cs", Assert.Single(renamed).File);
      Assert.Equal(expected, renamed[0].Text);
   }

   /// <summary>
   /// find_references and analyze_change_impact list the code that the rename of Base.M changes: its declaration's
   /// uses, and none of the hiding members of HidingSource.
   /// </summary>
   [Fact]
   public async Task FindReferencesAndAnalyzeChangeImpact_VirtualMemberThatMembersHideWithNew_ListOnlyTheUsesThatTheRenameChanges()
   {
      var (solution, projectId) = AddProject(new AdhocWorkspace().CurrentSolution, "App", [("App.cs", HidingSource)]);
      var compilation = await (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The project compiles");
      var member = Assert.Single(compilation.GetTypeByMetadataName("Base")?.GetMembers("M") ?? []);
      var workspace = FakeWorkspace(solution);

      var references = await ReferenceSearch.FindReferencesAsync(member, solution, CT);
      var impact = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(new LookupByName { Name = "Base.M" }, ChangeType.Rename, "Renamed", cancellationToken: CT);

      (int Line, int Column)[] expected = [(7, 41), (30, 11)];
      Assert.Equivalent(
         expected,
         references.Select(reference => reference.Location.GetLineSpan().StartLinePosition).Select(position => (position.Line + 1, position.Character + 1)),
         strict: true);
      Assert.Equal(2, impact.Data.ReferenceCount);
      Assert.Equivalent(
         expected,
         (impact.Data.ImpactedLocations ?? throw new InvalidOperationException("Compact verbosity lists locations")).Select(location => (location.Line, location.Column)),
         strict: true);
   }

   /// <summary>
   /// Returns the text of each file that a preview of the rename changes, by file name.
   /// </summary>
   private static async Task<Dictionary<string, string>> RenameAsync(Solution solution, string name, string newName) =>
      (await RenameCopiesAsync(solution, new LookupByName { Name = name }, newName)).ToDictionary(copy => copy.File, copy => copy.Text);

   /// <summary>
   /// Returns the text of each document that a preview of the rename changes, each with its file name, so a file that
   /// several projects compile is listed once for each project.
   /// </summary>
   private static async Task<List<(string File, string Text)>> RenameCopiesAsync(Solution solution, SymbolLookup target, string newName)
   {
      var workspace = FakeWorkspace(solution);
      var result = await new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, newName, preview: true, verbosity: ToolResultVerbosity.Full, cancellationToken: CT);

      Assert.True(result.Data.Preview);
      Assert.Equal(result.Data.TotalFiles, result.Data.Changes.Count);
      var texts = new List<(string File, string Text)>();
      foreach (var file in result.Data.Changes)
      {
         var document = solution.Projects.SelectMany(project => project.Documents).First(document => document.FilePath == file.FilePath);
         var text = await document.GetTextAsync(CT);
         var changes = (file.Changes ?? throw new InvalidOperationException("Full verbosity lists the changes")).Select(change => new TextChange(
            TextSpan.FromBounds(Position(text, change.StartLine, change.StartColumn), Position(text, change.EndLine, change.EndColumn)),
            change.NewText ?? throw new InvalidOperationException("Full verbosity lists the new text")));
         texts.Add((Path.GetFileName(file.FilePath), text.WithChanges(changes).ToString()));
      }

      return texts;

      static int Position(SourceText text, int? line, int? column) =>
         text.Lines.GetPosition(new LinePosition(
            (line ?? throw new InvalidOperationException("Full verbosity lists the span")) - 1,
            (column ?? throw new InvalidOperationException("Full verbosity lists the span")) - 1));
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
      A.CallTo(() => workspace.GetDocumentAsync(A<string>._, A<CancellationToken>._)).ReturnsLazily((string path, CancellationToken _) =>
         solution.Projects.SelectMany(project => project.Documents).First(document => document.FilePath == path));
      return workspace;
   }

   private static (Solution Solution, ProjectId Project) AddProject(
      Solution solution, string name, (string File, string Code)[] files, ProjectId? reference = null, string? assemblyName = null, string[]? symbols = null)
   {
      var projectId = ProjectId.CreateNewId();
      solution = solution.AddProject(ProjectInfo.Create(
         projectId,
         VersionStamp.Create(),
         name,
         assemblyName ?? name,
         LanguageNames.CSharp,
         compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
         parseOptions: new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Diagnose, preprocessorSymbols: symbols),
         metadataReferences: TestHelpers.CoreReferences,
         projectReferences: reference is null ? [] : [new ProjectReference(reference)]));
      foreach (var (fileName, code) in files)
         solution = solution.AddDocument(DocumentId.CreateNewId(projectId), fileName, SourceText.From(code), filePath: Path.Combine(Path.GetTempPath(), "RenameHiding", assemblyName ?? name, fileName));

      return (solution, projectId);
   }
}
