using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Xunit;
using static DotLens.Tests.Refactoring.RenameSymbolGeneratorNamespaceTests;

namespace DotLens.Tests.Refactoring;

/// <summary>
/// Covers rename_symbol and analyze_change_impact on a member that overriding or interface implementation links to a
/// generated member.
/// </summary>
public class RenameSymbolGeneratorLinkedMemberTests
{
   private static CancellationToken CT => TestContext.Current.CancellationToken;

   private static string Message(string symbol, string member, string file) =>
      $"Cannot rename {symbol}: it must also rename {member}, which is declared in generated code, in {file}, and its generator keeps that name. Nothing was renamed.";

   private const string Interface = "public interface II { void Do(); } public partial class C : II { }";
   private const string Virtual = "public class B0 { public virtual void Do() { } } public partial class C : B0 { }";

   private static readonly Dictionary<string, Case> Kept = new()
   {
      ["an implicit implementation of a method"] = new([App(Interface, "C.g.cs", "partial class C { public void Do() { } }")], "Do", Message("II.Do()", "C.Do()", "C.g.cs")),
      ["an implicit implementation of a property"] = new(
         [App("public interface II { int Size { get; } } public partial class C : II { }", "C.g.cs", "partial class C { public int Size => 1; }")],
         "Size",
         Message("II.Size", "C.Size", "C.g.cs")),
      ["an implicit implementation of an event"] = new(
         [App("public interface II { event System.Action Changed; } public partial class C : II { }", "C.g.cs", "partial class C { public event System.Action Changed { add { } remove { } } }")],
         "Changed",
         Message("II.Changed", "C.Changed", "C.g.cs")),
      ["an implementation in another project"] = new(
         [new("Lib", "public interface II { void Do(); }", []), new("App", "public partial class C : II { }", [("C.g.cs", "partial class C { public void Do() { } }")], "Lib")],
         "Do",
         Message("II.Do()", "C.Do()", "C.g.cs")),
      ["a generic method of a generic interface"] = new(
         [App("public interface II<T> { void Do<U>(T first, U second); } public partial class C : II<int> { }", "C.g.cs", "partial class C { public void Do<U>(int first, U second) { } }")],
         "Do",
         Message("II<T>.Do<U>(T, U)", "C.Do<U>(int, U)", "C.g.cs")),
      ["an implementation in a generic type"] = new(
         [App("public interface II<T> { void Do(T value); } public partial class Outer<T> { public partial class C<U> : II<U> { } }", "C.g.cs", "partial class Outer<T> { partial class C<U> { public void Do(U value) { } } }")],
         "Do",
         Message("II<T>.Do(T)", "Outer<T>.C<U>.Do(U)", "C.g.cs")),
      ["an explicit implementation of a method"] = new([App(Interface, "C.g.cs", "partial class C { void II.Do() { } }")], "Do", Message("II.Do()", "C.II.Do()", "C.g.cs")),
      ["an explicit implementation of a property"] = new(
         [App("public interface II { int Size { get; } } public partial class C : II { }", "C.g.cs", "partial class C { int II.Size => 1; }")],
         "Size",
         Message("II.Size", "C.II.Size", "C.g.cs")),
      ["an explicit implementation of a generic interface"] = new(
         [App("namespace N { public interface II<T> { void Do(T value); } public partial class C : II<int> { } }", "C.g.cs", "namespace N { partial class C { void II<int>.Do(int value) { } } }")],
         "Do",
         Message("N.II<T>.Do(T)", "N.C.N.II<int>.Do(int)", "C.g.cs")),
      ["an explicit implementation with constructed type arguments"] = new(
         [App("public interface II<T, U> { T Do<V>(U value, V other); } public class Box<T> { public class Nested<U> { } } public partial class C<T> : II<System.Collections.Generic.Dictionary<string, int[,]>, Box<T>.Nested<(int A, string B)>> { }", "C.g.cs", "partial class C<T> { System.Collections.Generic.Dictionary<string, int[,]> II<System.Collections.Generic.Dictionary<string, int[,]>, Box<T>.Nested<(int A, string B)>>.Do<V>(Box<T>.Nested<(int A, string B)> value, V other) => new(); }")],
         "Do",
         Message("II<T, U>.Do<V>(U, V)", "C<T>.II<System.Collections.Generic.Dictionary<string, int[*,*]>, Box<T>.Nested<(int A, string B)>>.Do<V>(Box<T>.Nested<(int A, string B)>, V)", "C.g.cs")),
      ["an implementation in a fully generated class"] = new([App("public interface II { void Do(); }", "G.g.cs", "class G : II { public void Do() { } }")], "Do", Message("II.Do()", "G.Do()", "G.g.cs")),
      ["an implementation in a file-local generated class"] = new([App("public interface II { void Do(); }", "G.g.cs", "file class G : II { public void Do() { } }")], "Do", Message("II.Do()", "G.Do()", "G.g.cs")),
      ["an override"] = new([App(Virtual, "C.g.cs", "partial class C { public override void Do() { } }")], "Do", Message("B0.Do()", "C.Do()", "C.g.cs")),
      ["the generated part of a partial override"] = new(
         [App("public class B0 { public virtual void Do() { } } public partial class C : B0 { public override partial void Do(); }", "C.g.cs", "partial class C { public override partial void Do() { } }")],
         "Do",
         Message("B0.Do()", "C.Do()", "C.g.cs")),
      ["another implementation of the interface member"] = new(
         [App("public interface II { void Do(); } public class S : II { public void Do() { } } public partial class C : II { }", "C.g.cs", "partial class C { public void Do() { } }")],
         "Do() {",
         Message("S.Do()", "C.Do()", "C.g.cs")),
      ["another implementation, from an explicit one"] = new(
         [App("public interface II { void Do(); } public class S : II { void II.Do() { } } public partial class C : II { }", "C.g.cs", "partial class C { public void Do() { } }")],
         "Do() {",
         Message("S.II.Do()", "C.Do()", "C.g.cs")),
      ["the overridden member of a fully generated class"] = new(
         [App("public class D : GB { public override void Do() { } }", "GB.g.cs", "public class GB { public virtual void Do() { } }")],
         "Do",
         Message("D.Do()", "GB.Do()", "GB.g.cs")),
      ["the member of a fully generated interface"] = new(
         [App("public class D : IG { public void Do() { } } class Uses { void U(IG item) => item.Do(); }", "IG.g.cs", "public interface IG { void Do(); }")],
         "Do",
         Message("D.Do()", "IG.Do()", "IG.g.cs")),
      ["the member of a generated interface that only a derived class implements"] = new(
         [App("public class B0 { public void Do() { } } public class D : B0, IG { }", "IG.g.cs", "public interface IG { void Do(); }")],
         "Do",
         Message("B0.Do()", "IG.Do()", "IG.g.cs")),
      ["the member of a generated interface that one class implements together with the renamed one"] = new(
         [App("public interface II { void Do(); } public class Both : II, IG { public void Do() { } }", "IG.g.cs", "public interface IG { void Do(); }")],
         "Do",
         Message("II.Do()", "IG.Do()", "IG.g.cs")),
      ["an implementation of a member with a default implementation"] = new(
         [App("public interface II { void Do() { } } public partial class C : II { }", "C.g.cs", "partial class C { public void Do() { } }")],
         "Do",
         Message("II.Do()", "C.Do()", "C.g.cs")),
      ["the first of several implementations by name"] = new(
         [new("App", "public interface II { void Do(); }", [.. new[] { "G3", "G1", "G5", "G2", "G4" }.Select(name => ($"{name}.g.cs", $"class {name} : II {{ public void Do() {{ }} }}"))])],
         "Do",
         Message("II.Do()", "G1.Do()", "G1.g.cs")),
      ["one of two implementations, as the generator of the other follows"] = new(
         [new("App", "public interface II { void Do(); }", [("A.g.cs", "class Second : II { public void Do() { } }"), ("B.g.cs", "class First : II { public void {II:method}() { } }")])],
         "Do",
         Message("II.Do()", "Second.Do()", "A.g.cs")),
      ["the renamed member itself, beside another implementation"] = new(
         [new("App", "public interface II { void Do(); } public partial class C : II { public partial void Do() ; }", [("C.g.cs", "partial class C { public partial void Do() { } }"), ("A.g.cs", "class A : II { public void Do() { } }")])],
         "Do() ;",
         "C.Do() is partly declared in generated code, in C.g.cs, and its generator keeps that part named Do, so after the rename the code would no longer compile. Nothing was renamed."),
   };

   private static readonly Dictionary<string, Case> Followed = new()
   {
      ["in a partial class"] = new([App(Interface, "C.g.cs", "partial class C { public void {II:method}() { } }")], "Do"),
      ["in a fully generated class"] = new([App("public interface II { void Do(); }", "G.g.cs", "class G : II { public void {II:method}() { } }")], "Do"),
      ["as an explicit implementation"] = new([App(Interface, "C.g.cs", "partial class C { void II.{II:method}() { } }")], "Do"),
      ["as an override"] = new([App(Virtual, "C.g.cs", "partial class C { public override void {B0:method}() { } }")], "Do"),
      ["beside an overload that keeps the name"] = new([App(Interface, "C.g.cs", "partial class C { public void {II:method}() { } public void Do(int value) { } }")], "Do"),
   };

   private static readonly Dictionary<string, Case> Unlinked = new()
   {
      ["a generated member that hides the renamed one"] = new([App("public class B0 { public virtual void Do() { } }", "G.g.cs", "class G : B0 { public new void Do() { } }")], "Do"),
      ["a generated member of a class that does not implement the interface"] = new(
         [App("public interface II { void Do(); } public class S : II { public void Do() { } }", "G.g.cs", "class G { public void Do() { } }")],
         "Do"),
      ["a generated overload of an implementation"] = new(
         [App("public interface II { void Do(); } public partial class C : II { public void Do() { } }", "C.g.cs", "partial class C { public void Do(int value) { } }")],
         "Do"),
   };

   public static TheoryData<string, bool> KeptCases() => WithPreview(Kept.Keys);

   public static TheoryData<string> FollowedCases() => [.. Followed.Keys];

   public static TheoryData<string> UnlinkedCases() => [.. Unlinked.Keys];

   [Theory]
   [MemberData(nameof(KeptCases))]
   public Task RenameSymbol_LinkedMemberTheGeneratorKeeps_IsRefused(string name, bool preview) => AssertRefusedAsync(Kept[name], preview);

   /// <summary>
   /// App(a) and App(b) compile one file, and only App(b) has the generated implementation.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_LinkedMemberTheGeneratorKeepsInAnotherCopyOfTheFile_IsRefused(bool preview)
   {
      var solution = CreateWithCopies("public interface II { void Do() { } } public partial class C : II { }", ("C.g.cs", "partial class C { public void Do() { } }"));
      await RenameSymbolGeneratedCodeTests.AssertNoErrorsAsync(solution);

      await RenameSymbolGeneratedCodeTests.AssertRefusedByBothAsync(
         solution, new LookupByPosition { FilePath = CopyPath, Line = 1, Column = 28 }, preview, Message("II.Do()", "C.Do()", "C.g.cs"));
   }

   /// <summary>
   /// App(a) and App(b) compile one file, and only App(b) has a generated part of the renamed member.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_LinkedMemberTheGeneratorKeepsAsTheOtherCopyOfTheRenamedMember_IsRefusedAsTheMemberItself(bool preview)
   {
      var solution = CreateWithCopies(
         """
         public interface II { void Do(); }
         public partial class C : II
         {
         #if X
             public void Do() { }
         #else
             public partial void Do();
         #endif
         }
         """,
         ("C.g.cs", "partial class C { public partial void Do() { } }"));
      await RenameSymbolGeneratedCodeTests.AssertNoErrorsAsync(solution);

      await RenameSymbolGeneratedCodeTests.AssertRefusedByBothAsync(
         solution,
         new LookupByPosition { FilePath = CopyPath, Line = 5, Column = 17 },
         preview,
         "C.Do() is partly declared in generated code, in C.g.cs, and its generator keeps that part named Do, so after the rename the code would no longer compile. Nothing was renamed.");
   }

   [Theory]
   [MemberData(nameof(FollowedCases))]
   public async Task RenameSymbol_LinkedMemberTheGeneratorFollows_RenamesAndTheResultCompiles(string name)
   {
      var solution = Create(Followed[name]);

      await AssertRenamesAsync(solution, await PositionAsync(solution, Followed[name]), "Renamed");
   }

   [Theory]
   [MemberData(nameof(UnlinkedCases))]
   public async Task RenameSymbol_GeneratedMemberWithoutALink_RenamesAndTheResultCompiles(string name)
   {
      var solution = Create(Unlinked[name]);

      await AssertRenamesAsync(solution, await PositionAsync(solution, Unlinked[name]), "Renamed");
   }

   [Theory]
   [MemberData(nameof(UnlinkedCases))]
   public async Task FindKeptByGeneratorAsync_GeneratedMemberWithoutALink_DoesNotRename(string name)
   {
      var solution = Create(Unlinked[name]);
      var workspace = InMemorySolution.FakeWorkspace(solution);
      var symbol = (await new SymbolLookupService(workspace).FindSingleAsync<ISymbol>(await PositionAsync(solution, Unlinked[name]), cancellationToken: CT)).Symbol;

      Assert.Null(await RenameRefusal.FindKeptByGeneratorAsync(
         symbol, "Renamed", new RenameMembers(symbol, solution), solution, () => throw new InvalidOperationException("The check renames the symbol"), CT));
   }

   private static readonly Dictionary<string, (Case Renamed, string Name)> OwnNames = new()
   {
      ["an interface member"] = (Kept["an implicit implementation of a method"], "Do"),
      ["an explicit implementation of a method"] = (Kept["another implementation, from an explicit one"], "Do"),
      ["an explicit implementation of a property"] = (
         new([App("public interface II<T> { T Size { get; } } public class S : II<int> { int II<int>.Size => 1; }", "G.g.cs", "class G : II<int> { public int Size => 1; }")], "Size =>"),
         "Size"),
      ["an explicit implementation of an event"] = (
         new([App("public interface II { event System.Action Changed; } public class S : II { event System.Action II.Changed { add { } remove { } } }", "G.g.cs", "class G : II { public event System.Action Changed { add { } remove { } } }")], "Changed {"),
         "Changed"),
      ["an explicit implementation with a keyword as its name"] = (
         new([App("public interface II { void @class(); } public class S : II { void II.@class() { } }", "G.g.cs", "class G : II { public void @class() { } }")], "@class() {"),
         "class"),
      ["a class with a keyword as its name"] = (new([App("public partial class @class { }", "C.g.cs", "partial class @class { }")], "@class"), "class"),
      ["a constructor"] = (new([App("public partial class C { public C() { } }", "C.g.cs", "partial class C { }")], "C()"), "C"),
      ["a destructor"] = (new([App("public partial class C { ~C() { } }", "C.g.cs", "partial class C { }")], "~C"), "C"),
   };

   public static TheoryData<string> OwnNameCases() => [.. OwnNames.Keys];

   [Theory]
   [MemberData(nameof(OwnNameCases))]
   public async Task RenameSymbol_LinkedToAKeptMemberToItsOwnName_IsNotRefused(string name)
   {
      var (renamed, ownName) = OwnNames[name];
      var solution = Create(renamed);

      await AssertRenamesAsync(solution, await PositionAsync(solution, renamed), ownName);
   }
}
