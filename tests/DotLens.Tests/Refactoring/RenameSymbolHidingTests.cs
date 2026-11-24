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
   /// of the file gets the edits of both projects, so the #if block is renamed in the copy that leaves it out too.
   /// </summary>
   [Theory]
   [InlineData(false, true)]
   [InlineData(true, true)]
   [InlineData(false, false)]
   [InlineData(true, false)]
   public async Task RenameSymbol_FileThatTwoProjectsCompileWithAHidingMemberUseInAnIfBlock_RenamesTheBlockInEachCopy(bool firstDefinesX, bool preview)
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

      var renamed = await RenameCopiesAsync(solution, new LookupByName { Name = "Base.M" }, "Renamed", preview);

      var expected = source
         .Replace("public virtual void M()", "public virtual void Renamed()", StringComparison.Ordinal)
         .Replace("b.M();", "b.Renamed();", StringComparison.Ordinal);
      Assert.Equal([("Shared.cs", expected), ("Shared.cs", expected)], renamed);
   }

   /// <summary>
   /// Only App(a) defines X, so Roslyn renames the call in the #if X block in App(a)'s copy and the call in the #if !X
   /// block in App(b)'s copy.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_FileThatTwoProjectsCompileWithACallInEachIfBlock_RenamesEveryBlockInEachCopy(bool preview)
   {
      const string source = """
public class Base
{
    public virtual void M() { }
}
public static class Uses
{
    public static void Run(Base b)
    {
        b.M();
#if X
        b.M();
#endif
#if !X
        b.M();
#endif
    }
}

""";
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App(a)", [("Shared.cs", source)], assemblyName: "App", symbols: ["X"]).Solution;
      solution = AddProject(solution, "App(b)", [("Shared.cs", source)], assemblyName: "App").Solution;

      var renamed = await RenameCopiesAsync(solution, new LookupByName { Name = "Base.M" }, "Renamed", preview);

      var expected = source.Replace("M()", "Renamed()", StringComparison.Ordinal);
      Assert.Equal([("Shared.cs", expected), ("Shared.cs", expected)], renamed);
   }

   /// <summary>
   /// Only App(a) defines X, so the local there takes the new name of the method, and Roslyn qualifies the call in
   /// App(a)'s copy only. The two copies edit the call differently. A new name that starts with the old one makes a text
   /// diff split the two edits differently.
   /// </summary>
   [Theory]
   [InlineData("M", "N", true)]
   [InlineData("M", "N", false)]
   [InlineData("M", "MN", true)]
   [InlineData("M", "MN", false)]
   [InlineData("Value", "ValueX", true)]
   [InlineData("Value", "ValueX", false)]
   public async Task RenameSymbol_FileWhoseCopiesTheRenameEditsDifferently_RefusesTheRename(string name, string newName, bool preview)
   {
      var source = $$"""
public class Base { public virtual void {{name}}() { } }
public class Derived : Base
{
    public void Run()
    {
#if X
        int {{newName}} = 0;
#endif
        {{name}}();
    }
}

""";
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App(a)", [("Shared.cs", source)], assemblyName: "App", symbols: ["X"]).Solution;
      solution = AddProject(solution, "App(b)", [("Shared.cs", source)], assemblyName: "App").Solution;
      var workspace = FakeWorkspace(solution);

      var exception = await Assert.ThrowsAsync<ToolException>(() => new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(new LookupByName { Name = $"Base.{name}" }, newName, preview, cancellationToken: CT));

      Assert.Equal(ErrorCodes.NotSupported, exception.Code);
      Assert.Equal(
         $"Cannot rename Base.{name}(): the projects that compile {Path.Combine(Path.GetTempPath(), "RenameHiding", "App", "Shared.cs")} edit it differently at line 9, so no single text of the file holds the rename of each project. Nothing was renamed.",
         exception.Message);
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).MustNotHaveHappened();
   }

   /// <summary>
   /// Only App(a) defines X, so its copy compiles a member under #if X that M() binds to instead of Base.M, a local
   /// function or an overload of Derived. Roslyn renames the call in App(b)'s copy only.
   /// </summary>
   [Theory]
   [InlineData("""
    public void Run()
    {
#if X
        void M() { System.Console.WriteLine(1); }
#endif
""", true)]
   [InlineData("""
    public void Run()
    {
#if X
        void M() { System.Console.WriteLine(1); }
#endif
""", false)]
   [InlineData("""
#if X
    public void M(int x = 0) { }
#endif
    public void Run()
    {
""", true)]
   [InlineData("""
#if X
    public void M(int x = 0) { }
#endif
    public void Run()
    {
""", false)]
   public async Task RenameSymbol_FileWhoseCallOneProjectBindsToAnotherMember_RefusesTheRename(string declarations, bool preview)
   {
      var source = $$"""
public class Base { public virtual void M() { } }
public class Derived : Base
{
{{declarations}}
        M();
    }
}

""";
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App(a)", [("Shared.cs", source)], assemblyName: "App", symbols: ["X"]).Solution;
      solution = AddProject(solution, "App(b)", [("Shared.cs", source)], assemblyName: "App").Solution;
      var workspace = FakeWorkspace(solution);

      var exception = await Assert.ThrowsAsync<ToolException>(() => new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(new LookupByName { Name = "Base.M" }, "Renamed", preview, cancellationToken: CT));

      Assert.Equal(ErrorCodes.NotSupported, exception.Code);
      Assert.Equal(
         $"Cannot rename Base.M(): at line 9 of {Path.Combine(Path.GetTempPath(), "RenameHiding", "App", "Shared.cs")}, project App(b) renames a name that project App(a) compiles and leaves alone, so no single text of the file holds the rename of each project. Nothing was renamed.",
         exception.Message);
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).MustNotHaveHappened();
   }

   /// <summary>
   /// The call sits at column 0 on the first line of a branch that only one project compiles, so the rename's insertion
   /// of A before M directly follows the directive's line ending.
   /// </summary>
   [Theory]
   [InlineData("#if X\nM();\n#endif", false, true)]
   [InlineData("#if X\nM();\n#endif", false, false)]
   [InlineData("#if X\nM();\n#endif", true, true)]
   [InlineData("#if X\nM();\n#endif", true, false)]
   [InlineData("#if X\n#else\nM();\n#endif", false, true)]
   [InlineData("#if X\n#else\nM();\n#endif", false, false)]
   [InlineData("#if X\n#else\nM();\n#endif", true, true)]
   [InlineData("#if X\n#else\nM();\n#endif", true, false)]
   [InlineData("#if Y\n#elif X\nM();\n#endif", false, true)]
   [InlineData("#if Y\n#elif X\nM();\n#endif", false, false)]
   [InlineData("#if Y\n#elif X\nM();\n#endif", true, true)]
   [InlineData("#if Y\n#elif X\nM();\n#endif", true, false)]
   public async Task RenameSymbol_NameAtTheStartOfABranchThatOneProjectCompiles_RenamesBothCopies(string branch, bool crlf, bool preview)
   {
      var source = $$"""
public class Base { public virtual void M() { } }
public class Derived : Base
{
    public void Run()
    {
{{branch}}
    }
}

""";
      if (crlf)
         source = source.Replace("\n", "\r\n", StringComparison.Ordinal);
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App(a)", [("Shared.cs", source)], assemblyName: "App", symbols: ["X"]).Solution;
      solution = AddProject(solution, "App(b)", [("Shared.cs", source)], assemblyName: "App").Solution;

      var renamed = await RenameCopiesAsync(solution, new LookupByName { Name = "Base.M" }, "AM", preview);

      var expected = source.Replace("M(", "AM(", StringComparison.Ordinal);
      Assert.Equal([("Shared.cs", expected), ("Shared.cs", expected)], renamed);
   }

   /// <summary>
   /// The edit inserts A at column 0 on the first line of a branch. Where the project compiles the branch, it widens to
   /// the token M and not back onto the directive. Where the project leaves the branch out, it keeps its own span.
   /// </summary>
   [Theory]
   [InlineData("#if X\nM();\n#endif", true, false)]
   [InlineData("#if X\nM();\n#endif", false, false)]
   [InlineData("#if X\nM();\n#endif", true, true)]
   [InlineData("#if X\nM();\n#endif", false, true)]
   [InlineData("#if X\n#else\nM();\n#endif", true, false)]
   [InlineData("#if X\n#else\nM();\n#endif", false, false)]
   [InlineData("#if X\n#else\nM();\n#endif", true, true)]
   [InlineData("#if X\n#else\nM();\n#endif", false, true)]
   public void WidenToTokens_InsertionAtTheStartOfABranch_WidensOnlyToTheNameItPrecedes(string branch, bool defineX, bool crlf)
   {
      var source = $$"""
class C
{
    void Run()
    {
{{branch}}
    }
}
""";
      if (crlf)
         source = source.Replace("\n", "\r\n", StringComparison.Ordinal);
      var text = SourceText.From(source);
      var root = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(preprocessorSymbols: defineX ? ["X"] : [])).GetRoot(CT);
      var name = source.IndexOf("M()", StringComparison.Ordinal);
      var compiled = branch.Contains("#else", StringComparison.Ordinal) ? !defineX : defineX;

      var widened = RenameSymbolTool.WidenToTokens(text, root, [new TextChange(new TextSpan(name, 0), "A")]);

      Assert.Equal([compiled ? new TextChange(new TextSpan(name, 1), "AM") : new TextChange(new TextSpan(name, 0), "A")], widened);
   }

   /// <summary>
   /// The edit inserts text at the start of the #endif line, which follows the last line of the block, whether or not
   /// the project compiles the block.
   /// </summary>
   [Theory]
   [InlineData(true, false)]
   [InlineData(false, false)]
   [InlineData(true, true)]
   [InlineData(false, true)]
   public void WidenToTokens_InsertionRightBeforeEndif_KeepsItsOwnSpan(bool defineX, bool crlf)
   {
      var source = """
class C
{
    void Run()
    {
#if X
        M();
#endif
    }
}
""";
      if (crlf)
         source = source.Replace("\n", "\r\n", StringComparison.Ordinal);
      var text = SourceText.From(source);
      var root = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(preprocessorSymbols: defineX ? ["X"] : [])).GetRoot(CT);
      var endif = source.IndexOf("#endif", StringComparison.Ordinal);

      var widened = RenameSymbolTool.WidenToTokens(text, root, [new TextChange(new TextSpan(endif, 0), "A")]);

      Assert.Equal([new TextChange(new TextSpan(endif, 0), "A")], widened);
   }

   /// <summary>
   /// The edit of M inserts N after it. In compiled code it widens to the tokens on both sides, M and the parenthesis,
   /// and in text that an #if leaves out it keeps its own span.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public void WidenToTokens_EditOfAName_WidensToTheTokenOnlyInCompiledCode(bool defineX)
   {
      const string source = """
class C
{
#if X
    void M() { }
#endif
    void N() { }
}
""";
      var text = SourceText.From(source);
      var root = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(preprocessorSymbols: defineX ? ["X"] : [])).GetRoot(CT);
      var name = source.IndexOf("M()", StringComparison.Ordinal);

      var widened = RenameSymbolTool.WidenToTokens(text, root, [new TextChange(new TextSpan(name + 1, 0), "N")]);

      Assert.Equal([defineX ? new TextChange(new TextSpan(name, 2), "MN(") : new TextChange(new TextSpan(name + 1, 0), "N")], widened);
   }

   /// <summary>
   /// Only App(a) parses documentation comments, so only its edit of M at column 0 widens back onto the end of the ///
   /// comment above it.
   /// </summary>
   [Theory]
   [InlineData(false, true)]
   [InlineData(false, false)]
   [InlineData(true, true)]
   [InlineData(true, false)]
   public async Task RenameSymbol_NameAtColumn0AfterADocumentationComment_RenamesBothCopies(bool crlf, bool preview)
   {
      var source = """
public class Base { public virtual void M() { } }
public class Derived : Base
{
    public void Run()
    {
/// <summary>Doc</summary>
M();
    }
}

""";
      if (crlf)
         source = source.Replace("\n", "\r\n", StringComparison.Ordinal);
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App(a)", [("Shared.cs", source)], assemblyName: "App").Solution;
      solution = AddProject(solution, "App(b)", [("Shared.cs", source)], assemblyName: "App", documentation: DocumentationMode.None).Solution;

      var renamed = await RenameCopiesAsync(solution, new LookupByName { Name = "Base.M" }, "AM", preview);

      var expected = source.Replace("M(", "AM(", StringComparison.Ordinal);
      Assert.Equal([("Shared.cs", expected), ("Shared.cs", expected)], renamed);
   }

   private const string MergeSource = """
class C
{
    void Run()
    {
        F(M());
#if X
        M();
#endif
    }
}
""";

   /// <summary>
   /// One copy inserts A after the parenthesis, widened to the parenthesis and M, and the other replaces M. Both give
   /// the parenthesis and M the same text.
   /// </summary>
   [Fact]
   public void MergeEdits_InsertionAndReplacementThatGiveTheSameText_MergesIntoOneEdit()
   {
      var (text, root) = ParseMergeSource(defineX: false);
      var name = MergeSource.IndexOf("M()", StringComparison.Ordinal);

      var result = RenameSymbolTool.MergeEdits(text,
      [
         (root, [new TextChange(new TextSpan(name - 1, 2), "(AM")]),
         (root, [new TextChange(new TextSpan(name, 1), "AM")]),
      ]);

      Assert.Equal(new TextChange(new TextSpan(name - 1, 2), "(AM"), Assert.Single(Assert.IsType<RenameSymbolTool.CopyMerge.Merged>(result).Edits));
   }

   /// <summary>
   /// The copies' edits overlap at M, so the merge reports the start of the second distinct edit, the replacement of M.
   /// </summary>
   [Theory]
   [InlineData("(BM")]
   [InlineData("(base.AM")]
   [InlineData("((AM")]
   public void MergeEdits_OverlappingEditsThatGiveDifferentText_Differ(string widened)
   {
      var (text, root) = ParseMergeSource(defineX: false);
      var name = MergeSource.IndexOf("M()", StringComparison.Ordinal);

      var result = RenameSymbolTool.MergeEdits(text,
      [
         (root, [new TextChange(new TextSpan(name - 1, 2), widened)]),
         (root, [new TextChange(new TextSpan(name, 1), "AM")]),
      ]);

      Assert.Equal(new RenameSymbolTool.CopyMerge.Differ(name), result);
   }

   /// <summary>
   /// Only the first copy edits M under #if X, which the second copy leaves out of its compilation unless it defines X.
   /// </summary>
   [Theory]
   [InlineData(false)]
   [InlineData(true)]
   public void MergeEdits_EditThatOneCopyMakes_MergesOnlyWhereTheOtherCopyLeavesItsTextOut(bool otherDefinesX)
   {
      var (text, compiled) = ParseMergeSource(defineX: true);
      var (_, other) = ParseMergeSource(otherDefinesX);
      var name = MergeSource.IndexOf("M();", StringComparison.Ordinal);
      var edit = new TextChange(new TextSpan(name, 1), "AM");

      var result = RenameSymbolTool.MergeEdits(text, [(compiled, [edit]), (other, [])]);

      Assert.Equal(
         otherDefinesX ? new RenameSymbolTool.CopyMerge.Unmade(name, 0, 1) : new RenameSymbolTool.CopyMerge.Merged([edit]),
         result,
         MergeComparer.Instance);
   }

   private static (SourceText Text, SyntaxNode Root) ParseMergeSource(bool defineX)
   {
      var text = SourceText.From(MergeSource);
      return (text, CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(preprocessorSymbols: defineX ? ["X"] : [])).GetRoot(CT));
   }

   /// <summary>
   /// Compares merge results by their edits, which the records compare by reference.
   /// </summary>
   private sealed class MergeComparer : IEqualityComparer<RenameSymbolTool.CopyMerge>
   {
      public static MergeComparer Instance { get; } = new();

      public bool Equals(RenameSymbolTool.CopyMerge? x, RenameSymbolTool.CopyMerge? y) => (x, y) switch
      {
         (RenameSymbolTool.CopyMerge.Merged first, RenameSymbolTool.CopyMerge.Merged second) => first.Edits.SequenceEqual(second.Edits),
         _ => object.Equals(x, y),
      };

      public int GetHashCode(RenameSymbolTool.CopyMerge obj) => 0;
   }

   /// <summary>
   /// Only App(a) defines X and declares Hide.M. App(b)'s own Hide has an M that the rename does not reach, so h.M()
   /// keeps its name in both copies.
   /// </summary>
   [Theory]
   [InlineData("public void M(int x = 0) { }", true)]
   [InlineData("public static void M(object o = null) { }", true)]
   [InlineData("public void M(int x = 0) { }", false)]
   [InlineData("public static void M(object o = null) { }", false)]
   public async Task RenameSymbol_FileWhoseKeptNameAnotherProjectBindsToAnUnrelatedMember_KeepsTheNameInBothCopies(string otherMember, bool preview)
   {
      const string source = """
public class Base
{
    public virtual void M() { }
}
#if X
public class Hide : Base
{
    public new virtual void M() { }
}
#endif
public static class Uses
{
    public static void Run(Base b, Hide h) { b.M(); h.M(); }
}

""";
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App(a)", [("Shared.cs", source)], assemblyName: "App", symbols: ["X"]).Solution;
      solution = AddProject(solution, "App(b)", [("Shared.cs", source), ("Other.cs", $"public class Hide {{ {otherMember} }}\n")], assemblyName: "App").Solution;

      var renamed = await RenameCopiesAsync(solution, new LookupByName { Name = "Base.M", Project = "App(a)" }, "Renamed", preview);

      var expected = source
         .Replace("public virtual void M()", "public virtual void Renamed()", StringComparison.Ordinal)
         .Replace("b.M();", "b.Renamed();", StringComparison.Ordinal);
      Assert.Equal([("Shared.cs", expected), ("Shared.cs", expected)], renamed);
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
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_FileWhoseHidingMemberOnlyOneProjectCompiles_RefusesTheRename(bool preview)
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
         .RenameSymbolAsync(new LookupByName { Name = "Base.M" }, "Renamed", preview, cancellationToken: CT));

      Assert.Equal(ErrorCodes.NotSupported, exception.Code);
      Assert.Equal(
         $"Cannot rename Base.M(): the name at line 13 of {Path.Combine(Path.GetTempPath(), "RenameHiding", "App", "Shared.cs")} keeps its name in one project, where it names a member that only hides Base.M(), and takes the new name in project App(b), which compiles the same file. No single text of the file is right for both projects. Nothing was renamed.",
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
   /// Hide declares its own P with new, and its positional parameter P initializes it.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_VirtualPropertyThatAPositionalRecordHidesWithNew_LeavesTheRecord()
   {
      const string source = """
public record Base
{
    public virtual int P { get; init; }
}
public record Hide(int P) : Base
{
    public new virtual int P { get; init; } = P;
}
public static class Uses
{
    public static int Run(Base b, Hide h) => b.P + h.P;
}

""";
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App", [("App.cs", source)]).Solution;

      var renamed = await RenameAsync(solution, "Base.P", "Renamed");

      var expected = source
         .Replace("public virtual int P", "public virtual int Renamed", StringComparison.Ordinal)
         .Replace("b.P", "b.Renamed", StringComparison.Ordinal);
      Assert.Equal(new Dictionary<string, string> { ["App.cs"] = expected }, renamed);
   }

   [Fact]
   public async Task RenameSymbol_PartialVirtualPropertyThatAPropertyHidesWithNew_RenamesBothPartsAndLeavesTheHidingProperty()
   {
      const string source = """
public partial class Base
{
    public virtual partial int P { get; set; }
}
public partial class Base
{
    private int _p;
    public virtual partial int P { get => _p; set => _p = value; }
}
public class Hide : Base
{
    public new virtual int P { get; set; }
}
public static class Uses
{
    public static int Run(Base b, Hide h) => b.P + h.P;
}

""";
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App", [("App.cs", source)]).Solution;

      var renamed = await RenameAsync(solution, "Base.P", "Renamed");

      var expected = source
         .Replace("public virtual partial int P", "public virtual partial int Renamed", StringComparison.Ordinal)
         .Replace("b.P", "b.Renamed", StringComparison.Ordinal);
      Assert.Equal(new Dictionary<string, string> { ["App.cs"] = expected }, renamed);
   }

   /// <summary>
   /// The hiding member's declaration and one of its uses spell its name @M, and each keeps its own spelling.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_HidingMemberWhoseNameIsEscapedInSomeUses_KeepsEachSpelling()
   {
      const string source = """
public class Base
{
    public virtual void M() { }
}
public class Hide : Base
{
    public new virtual void @M() { }
}
public static class Uses
{
    public static void Run(Base b, Hide h) { b.M(); h.M(); h.@M(); }
}

""";
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App", [("App.cs", source)]).Solution;

      var renamed = await RenameAsync(solution, "Base.M", "Renamed");

      var expected = source
         .Replace("public virtual void M()", "public virtual void Renamed()", StringComparison.Ordinal)
         .Replace("b.M();", "b.Renamed();", StringComparison.Ordinal);
      Assert.Equal(new Dictionary<string, string> { ["App.cs"] = expected }, renamed);
   }

   /// <summary>
   /// Tool.M is not virtual, so the rename keeps no names and has no copies to merge, and Hide.M, which hides it, keeps
   /// its name as Roslyn leaves it.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_NonVirtualMemberInAFileOfOneProject_RenamesItAndItsUses()
   {
      const string source = """
public class Tool
{
    public void M() { }
}
public class Hide : Tool
{
    public new void M() { }
}
public static class Uses
{
    public static void Run(Tool t, Hide h) { t.M(); h.M(); }
}

""";
      var solution = AddProject(new AdhocWorkspace().CurrentSolution, "App", [("App.cs", source)]).Solution;

      var renamed = await RenameAsync(solution, "Tool.M", "Renamed");

      var expected = source
         .Replace("""
            public class Tool
            {
                public void M() { }
            """, """
            public class Tool
            {
                public void Renamed() { }
            """, StringComparison.Ordinal)
         .Replace("t.M();", "t.Renamed();", StringComparison.Ordinal);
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
   /// Returns the text of each document that the rename changes, each with its file name, so a file that several projects
   /// compile is listed once for each project. A preview's text comes from the changes it lists, and an applied rename's
   /// from the solution that it applies.
   /// </summary>
   private static async Task<List<(string File, string Text)>> RenameCopiesAsync(Solution solution, SymbolLookup target, string newName, bool preview = true)
   {
      var workspace = FakeWorkspace(solution);
      Solution? applied = null;
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).ReturnsLazily((Solution newSolution, CancellationToken _) =>
      {
         applied = newSolution;
         return true;
      });
      var result = await new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, newName, preview, verbosity: ToolResultVerbosity.Full, cancellationToken: CT);

      Assert.Equal(preview, result.Data.Preview);
      if (!preview)
      {
         var appliedSolution = applied ?? throw new InvalidOperationException("The rename applies a solution");
         var copies = new List<(string File, string Text)>();
         foreach (var documentId in appliedSolution.GetChanges(solution).GetProjectChanges().SelectMany(changes => changes.GetChangedDocuments()))
         {
            var document = appliedSolution.GetDocument(documentId) ?? throw new InvalidOperationException("The applied solution holds the document");
            copies.Add((document.Name, (await document.GetTextAsync(CT)).ToString()));
         }

         Assert.Equal(result.Data.TotalFiles, copies.Count);
         return copies;
      }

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
      Solution solution, string name, (string File, string Code)[] files, ProjectId? reference = null, string? assemblyName = null, string[]? symbols = null,
      DocumentationMode documentation = DocumentationMode.Diagnose)
   {
      var projectId = ProjectId.CreateNewId();
      solution = solution.AddProject(ProjectInfo.Create(
         projectId,
         VersionStamp.Create(),
         name,
         assemblyName ?? name,
         LanguageNames.CSharp,
         compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
         parseOptions: new CSharpParseOptions(LanguageVersion.Latest, documentation, preprocessorSymbols: symbols),
         metadataReferences: TestHelpers.CoreReferences,
         projectReferences: reference is null ? [] : [new ProjectReference(reference)]));
      foreach (var (fileName, code) in files)
         solution = solution.AddDocument(DocumentId.CreateNewId(projectId), fileName, SourceText.From(code), filePath: Path.Combine(Path.GetTempPath(), "RenameHiding", assemblyName ?? name, fileName));

      return (solution, projectId);
   }
}
