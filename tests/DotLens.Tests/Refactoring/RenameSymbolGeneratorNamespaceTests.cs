using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Refactoring;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Refactoring;

/// <summary>
/// Covers rename_symbol and analyze_change_impact on a namespace that holds a type with a generated declaration, and on
/// a type parameter of such a type.
/// </summary>
public class RenameSymbolGeneratorNamespaceTests
{
   private const string Folder = "RenameSymbolGeneratorNamespace";

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   /// <summary>
   /// A rename in projects that compile the file Source.cs each, with generators.
   /// </summary>
   /// <param name="Projects">The projects, each with the templates of its generated files.</param>
   /// <param name="Position">The text in the first project's Source.cs at which the rename starts.</param>
   /// <param name="Message">The refusal, or null when the rename is safe.</param>
   internal sealed record Case(Source[] Projects, string Position, string? Message = null);

   internal sealed record Source(string Name, string Text, (string HintName, string Template)[] Generated, params string[] References);

   internal static Source App(string text, string hintName, string generated) => new("App", text, [(hintName, generated)]);

   internal static Source App(string text, params string[] references) => new("App", text, [], references);

   private static string NamespaceMessage(string renamed, string type, string file, string typeNamespace) =>
      $"{renamed} holds {type}, which is declared in generated code, in {file}, and its generator keeps it in {typeNamespace}, so the rename would separate it from the source that belongs to it or uses it. Nothing was renamed.";

   private static string TypeParameterMessage(string name, string type, string file) =>
      $"{name} is a type parameter of {type}, which is partly declared in generated code, in {file}, and its generator keeps that part's type parameter named {name}, so after the rename the code would no longer compile. Nothing was renamed.";

   private const string PartSource = "namespace PNs { public partial class PPart { public void S() => G(); } }";
   private const string PartGenerated = "namespace PNs { partial class PPart { public void G() { } } }";
   private static readonly string PartMessage = NamespaceMessage("PNs", "PNs.PPart", "PPart.g.cs", "PNs");

   private const string HelperGenerated = "namespace Zo { public static class Helper { public static int Run() => 1; } }";
   private static readonly string HelperMessage = NamespaceMessage("Zo", "Zo.Helper", "Helper.g.cs", "Zo");

   private const string ExtensionsGenerated = """
      namespace Zo
      {
          public static class Extensions
          {
              public static int Twice(this int value) => value * 2;
              public static System.Collections.Generic.IEnumerator<int> GetEnumerator(this int value) { yield return value; }
              public static void Deconstruct(this int value, out int first, out int second) => first = second = value;
              extension(string text) { public int Size => text.Length; public static string Make() => ""; }
          }
      }
      """;

   private static readonly string ExtensionsMessage = NamespaceMessage("Zo", "Zo.Extensions", "Extensions.g.cs", "Zo");

   private static readonly Dictionary<string, Case> KeptNamespaces = new()
   {
      ["the source part calls the generated part"] = new([App(PartSource, "PPart.g.cs", PartGenerated)], "PNs", PartMessage),
      ["neither part uses the other"] = new([App("namespace PNs { public partial class PPart { } }", "PPart.g.cs", PartGenerated)], "PNs", PartMessage),
      ["a file-scoped namespace"] = new([App("namespace PNs; public partial class PPart { public void S() => G(); }", "PPart.g.cs", PartGenerated)], "PNs", PartMessage),
      ["a generic type"] = new(
         [App("namespace PNs { public partial class PPart<T> { } public class PPart { } }", "PPart.g.cs", "namespace PNs { partial class PPart<T> { } }")],
         "PNs",
         NamespaceMessage("PNs", "PNs.PPart<T>", "PPart.g.cs", "PNs")),
      ["a nested type"] = new(
         [App("namespace PNs { public partial class Outer { public partial struct Inner { public void S() => G(); } } }", "Outer.g.cs", "namespace PNs { partial class Outer { partial struct Inner { public void G() { } } } }")],
         "PNs",
         NamespaceMessage("PNs", "PNs.Outer", "Outer.g.cs", "PNs")),
      ["the outer part of a dotted name"] = new(
         [App("namespace A.B { public partial class PPart { public void S() => G(); } }", "PPart.g.cs", "namespace A.B { partial class PPart { public void G() { } } }")],
         "A.B",
         NamespaceMessage("A", "A.B.PPart", "PPart.g.cs", "A.B")),
      ["the inner part of a dotted name"] = new(
         [App("namespace A.B { public partial class PPart { public void S() => G(); } }", "PPart.g.cs", "namespace A { namespace B { partial class PPart { public void G() { } } } }")],
         "B {",
         NamespaceMessage("A.B", "A.B.PPart", "PPart.g.cs", "A.B")),
      ["an inner namespace declaration"] = new(
         [App("namespace Outer { namespace Inner { public partial class PPart { public void S() => G(); } } }", "PPart.g.cs", "namespace Outer.Inner { partial class PPart { public void G() { } } }")],
         "Inner",
         NamespaceMessage("Outer.Inner", "Outer.Inner.PPart", "PPart.g.cs", "Outer.Inner")),
      ["started in a project that the part's project references"] = new(
         [new("Lib", "namespace Sh { public class InLib { } }", []), new("App", "namespace Sh { public partial class PPart { public void S() => G(); } }", [("PPart.g.cs", "namespace Sh { partial class PPart { public void G() { } } }")], "Lib")],
         "Sh",
         NamespaceMessage("Sh", "Sh.PPart", "PPart.g.cs", "Sh")),
      ["started in an unrelated project"] = new(
         [new("Lib", "namespace Sh { public class InLib { } }", []), new("App", "namespace Sh { public partial class PPart { public void S() => G(); } }", [("PPart.g.cs", "namespace Sh { partial class PPart { public void G() { } } }")])],
         "Sh",
         NamespaceMessage("Sh", "Sh.PPart", "PPart.g.cs", "Sh")),
      ["a qualified use"] = new([App("namespace Zo { class User { } } class Uses { int U() => Zo.Helper.Run(); }", "Helper.g.cs", HelperGenerated)], "Zo", HelperMessage),
      ["a use through a using directive"] = new([App("using Zo; namespace Zo { class User { } } class Uses { int U() => Helper.Run(); }", "Helper.g.cs", HelperGenerated)], "Zo", HelperMessage),
      ["an unqualified use inside the namespace"] = new([App("namespace Zo { class User { int U() => Helper.Run(); } }", "Helper.g.cs", HelperGenerated)], "Zo", HelperMessage),
      ["an unqualified use inside a nested namespace"] = new([App("namespace Zo.Sub { class User { int U() => Helper.Run(); } }", "Helper.g.cs", HelperGenerated)], "Zo", HelperMessage),
      ["a using static directive"] = new([App("using static Zo.Helper; namespace Zo { class User { } } class Uses { int U() => Run(); }", "Helper.g.cs", HelperGenerated)], "Zo", HelperMessage),
      ["an alias of the type"] = new([App("using H = Zo.Helper; namespace Zo { class User { } } class Uses { int U() => H.Run(); }", "Helper.g.cs", HelperGenerated)], "Zo", HelperMessage),
      ["an alias of the namespace"] = new([App("using Z = Zo; namespace Zo { class User { } } class Uses { int U() => Z.Helper.Run(); }", "Helper.g.cs", HelperGenerated)], "Zo", HelperMessage),
      ["an attribute"] = new(
         [App("namespace Zo { [Mark] class User { } }", "Mark.g.cs", "namespace Zo { internal sealed class MarkAttribute : System.Attribute { } }")],
         "Zo",
         NamespaceMessage("Zo", "Zo.MarkAttribute", "Mark.g.cs", "Zo")),
      ["a use in another project"] = new(
         [new("Lib", "namespace Zo { public class User { } }", [("Helper.g.cs", HelperGenerated)]), App("using Zo; class Uses { int U() => Helper.Run(); }", "Lib")],
         "Zo",
         HelperMessage),
      ["a use of a type of a project that the rename leaves alone"] = new(
         [App("using Zo; namespace Zo { class User { } } class Uses { int U() => Helper.Run(); }", "Gen"), new("Gen", "", [("Helper.g.cs", HelperGenerated)])],
         "Zo { class",
         HelperMessage),
      ["an extension method call"] = new([App("using Zo; namespace Zo { class User { } } class Uses { int U() => 1.Twice(); }", "Extensions.g.cs", ExtensionsGenerated)], "Zo", ExtensionsMessage),
      ["an extension method that a foreach calls"] = new([App("namespace Zo { class User { void U() { foreach (var item in 1) { } } } }", "Extensions.g.cs", ExtensionsGenerated)], "Zo", ExtensionsMessage),
      ["an extension method that a deconstruction calls"] = new([App("namespace Zo { class User { void U() { var (a, b) = 1; } } }", "Extensions.g.cs", ExtensionsGenerated)], "Zo", ExtensionsMessage),
      ["an extension property"] = new([App("namespace Zo { class User { int U() => \"\".Size; } }", "Extensions.g.cs", ExtensionsGenerated)], "Zo", ExtensionsMessage),
      ["a static extension method"] = new([App("namespace Zo { class User { string U() => string.Make(); } }", "Extensions.g.cs", ExtensionsGenerated)], "Zo", ExtensionsMessage),
      ["a using directive for a namespace that only generated code declares"] = new(
         [App("using A.B; namespace A { class User { } }", "Helper.g.cs", "namespace A.B { class Helper { } }")],
         "A { class",
         NamespaceMessage("A", "A.B.Helper", "Helper.g.cs", "A.B")),
      ["an alias of a namespace that only generated code declares"] = new(
         [App("using AB = A.B; namespace A { class User { } }", "Helper.g.cs", "namespace A.B { class Helper { } }")],
         "A { class",
         NamespaceMessage("A", "A.B.Helper", "Helper.g.cs", "A.B")),
      ["a using directive beside a generated alias of the namespace"] = new(
         [new("App", "using A.B; namespace A { class User { AB.Helper? Field; } }", [("Helper.g.cs", "namespace A.B { class Helper { } }"), ("Usings.g.cs", "global using AB = A.B;")])],
         "A { class",
         NamespaceMessage("A", "A.B.Helper", "Helper.g.cs", "A.B")),
      ["a use through a generated alias of the renamed namespace, which the rename replaces"] = new(
         [new("App", "namespace A { class User { Z.B.Helper? Field; } }", [("Helper.g.cs", "namespace A.B { class Helper { } }"), ("Usings.g.cs", "global using Z = A;")])],
         "A {",
         NamespaceMessage("A", "A.B.Helper", "Helper.g.cs", "A.B")),
      ["the second of two generated types"] = new(
         [new("App", "namespace Zo { class User { int U() => Helper.Run(); } }", [("A.g.cs", "namespace Zo { class Unused { } }"), ("Helper.g.cs", HelperGenerated)])],
         "Zo",
         HelperMessage),
   };

   private static readonly Dictionary<string, Case> KeptTypeParameters = new()
   {
      ["a class"] = new([App("public partial class PBox<T> { T? Get() => Value; }", "PBox.g.cs", "partial class PBox<T> { T? Value; }")], "T>", TypeParameterMessage("T", "PBox<T>", "PBox.g.cs")),
      ["a use"] = new([App("public partial class PBox<T> { T? Get() => Value; }", "PBox.g.cs", "partial class PBox<T> { T? Value; }")], "T? Get", TypeParameterMessage("T", "PBox<T>", "PBox.g.cs")),
      ["an interface"] = new([App("namespace N { public partial interface IBox<in T> { void Put(T value); } }", "IBox.g.cs", "namespace N { partial interface IBox<in T> { } }")], "T>", TypeParameterMessage("T", "N.IBox<T>", "IBox.g.cs")),
      ["a struct"] = new([App("public partial struct PBox<T> where T : class { }", "PBox.g.cs", "partial struct PBox<T> { }")], "T>", TypeParameterMessage("T", "PBox<T>", "PBox.g.cs")),
      ["a record"] = new([App("public partial record PBox<T>(T Value);", "PBox.g.cs", "partial record PBox<T> { }")], "T>", TypeParameterMessage("T", "PBox<T>", "PBox.g.cs")),
      ["the second type parameter"] = new([App("public partial class Pair<TA, TB> { TB? Get() => default; }", "Pair.g.cs", "partial class Pair<TA, TB> { }")], "TB? Get", TypeParameterMessage("TB", "Pair<TA, TB>", "Pair.g.cs")),
      ["a nested type"] = new([App("public partial class Outer<T> { public partial class Inner<U> { U? Get() => default; } }", "Inner.g.cs", "partial class Outer<T> { partial class Inner<U> { } }")], "U>", TypeParameterMessage("U", "Outer<T>.Inner<U>", "Inner.g.cs")),
      ["the outer type of a nested type"] = new([App("public partial class Outer<T> { public partial class Inner<U> { U? Get() => default; } }", "Inner.g.cs", "partial class Outer<T> { partial class Inner<U> { } }")], "T>", TypeParameterMessage("T", "Outer<T>", "Inner.g.cs")),
   };

   private static readonly Dictionary<string, Case> Followed = new()
   {
      ["a namespace that the generator follows"] = new([App(PartSource, "PPart.g.cs", "namespace {PPart:namespace} { partial class PPart { public void G() { } } }")], "PNs"),
      ["an outer namespace that the generator follows"] = new(
         [App("namespace A.B { public partial class PPart { public void S() => G(); } }", "PPart.g.cs", "namespace {PPart:namespace} { partial class PPart { public void G() { } } }")],
         "A.B"),
      ["a type parameter that the generator follows"] = new([App("public partial class PBox<T> { void S() => G(); }", "PBox.g.cs", "partial class PBox<{PBox:parameter}> { void G() { } }")], "T>"),
      ["a type parameter of a partial method"] = new([App("public partial class C { partial void M<T>(T x); }", "C.g.cs", "partial class C { partial void M<T>(T x) { } }")], "T>"),
   };

   private static readonly Dictionary<string, Case> Safe = new()
   {
      ["a type parameter of a source type nested in a partly generated type"] = new([App("public partial class Outer<T> { public class Inner<U> { } }", "Outer.g.cs", "partial class Outer<T> { }")], "U>"),
      ["a type parameter of an extension block beside a generated one"] = new(
         [App("public static partial class Ext { extension<T>(T first) { public void A() { } } }", "Ext.g.cs", "static partial class Ext { extension<T>(T first) { public void B() { } } }")],
         "T>"),
      ["a generated type that only generated code uses"] = new(
         [new("App", "namespace Zo { class User { } }", [("Helper.g.cs", HelperGenerated), ("Uses.g.cs", "class Uses { int U() => Zo.Helper.Run(); }")])],
         "Zo"),
      ["a generated type whose members source uses without naming the type or the namespace"] = new(
         [new("App", "namespace Zo { class User { } } class Uses { void U() { Factory.Make().Go(); Factory.Take(new()); } }", [("Thing.g.cs", "namespace Zo { public class Thing { public void Go() { } } }"), ("Factory.g.cs", "static class Factory { public static Zo.Thing Make() => new(); public static void Take(Zo.Thing thing) { } }")])],
         "Zo"),
      ["a generated type that source finds through a generated global using"] = new(
         [new("App", "namespace Zo { class User { } } class Uses { int U() => Helper.Run(); }", [("Helper.g.cs", HelperGenerated), ("Usings.g.cs", "global using Zo;")])],
         "Zo"),
      ["a generated type that source finds through a generated alias of its namespace"] = new(
         [new("App", "namespace A { class User { AB.Helper? Field; } }", [("Helper.g.cs", "namespace A.B { class Helper { } }"), ("Usings.g.cs", "global using AB = A.B;")])],
         "A {"),
      ["a generated type that only a documentation comment names"] = new([App("namespace Zo { /// <see cref=\"Helper\"/>\nclass User { } }", "Helper.g.cs", HelperGenerated)], "Zo"),
      ["a generated type that only a suppression names"] = new(
         [App("[assembly: System.Diagnostics.CodeAnalysis.SuppressMessage(\"A\", \"B\", Scope = \"type\", Target = \"~T:Zo.Helper\")] namespace Zo { class User { } }", "Helper.g.cs", HelperGenerated)],
         "Zo { class"),
      ["a namespace whose name starts with the renamed name"] = new([App("namespace Zo { class User { } } namespace Zone { partial class PPart { void S() => G(); } }", "PPart.g.cs", "namespace Zone { partial class PPart { void G() { } } }")], "Zo {"),
      ["a namespace nested in another one under the renamed name"] = new([App("namespace Zo { class User { } } namespace In.Zo { partial class PPart { void S() => G(); } }", "PPart.g.cs", "namespace In.Zo { partial class PPart { void G() { } } }")], "Zo {"),
      ["a source type that generated code in another project declares under the same name"] = new(
         [App("namespace Zo { class Helper { } class Uses { Helper? Field; } }"), new("Gen", "", [("Helper.g.cs", HelperGenerated)])],
         "Zo"),
      ["a file-local generated type with the name of a source type"] = new(
         [App("namespace Zo { class Helper { } class Uses { Helper? Field; } }", "Helper.g.cs", "namespace Zo { file class Helper { } }")],
         "Zo"),
      ["a using directive for a namespace that source also declares"] = new([App("using A.B; namespace A.B { class User { } }", "Helper.g.cs", "namespace A.B { class Helper { } }")], "A.B {"),
   };

   internal static TheoryData<string, bool> WithPreview(IEnumerable<string> names)
   {
      var data = new TheoryData<string, bool>();
      foreach (var name in names)
      {
         data.Add(name, true);
         data.Add(name, false);
      }

      return data;
   }

   public static TheoryData<string, bool> KeptNamespaceCases() => WithPreview(KeptNamespaces.Keys);

   public static TheoryData<string, bool> KeptTypeParameterCases() => WithPreview(KeptTypeParameters.Keys);

   public static TheoryData<string> FollowedCases() => [.. Followed.Keys];

   public static TheoryData<string> SafeCases() => [.. Safe.Keys];

   [Theory]
   [MemberData(nameof(KeptNamespaceCases))]
   public Task RenameSymbol_NamespaceTheGeneratorKeeps_IsRefused(string name, bool preview) => AssertRefusedAsync(KeptNamespaces[name], preview);

   [Theory]
   [MemberData(nameof(KeptTypeParameterCases))]
   public Task RenameSymbol_TypeParameterTheGeneratorKeeps_IsRefused(string name, bool preview) => AssertRefusedAsync(KeptTypeParameters[name], preview);

   /// <summary>
   /// App(a) and App(b) compile one file, and only App(b) has the generator.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_TypeParameterTheGeneratorKeepsInAnotherCopyOfTheFile_IsRefused(bool preview)
   {
      var solution = CreateWithCopies("public partial class PBox<T> { }", ("PBox.g.cs", "partial class PBox<T> { }"));
      await RenameSymbolGeneratedCodeTests.AssertNoErrorsAsync(solution);

      await RenameSymbolGeneratedCodeTests.AssertRefusedByBothAsync(
         solution, new LookupByPosition { FilePath = CopyPath, Line = 1, Column = 27 }, preview, TypeParameterMessage("T", "PBox<T>", "PBox.g.cs"));
   }

   /// <inheritdoc cref="RenameSymbol_TypeParameterTheGeneratorKeepsInAnotherCopyOfTheFile_IsRefused"/>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_NamespaceTheGeneratorKeepsInAnotherCopyOfTheFile_IsRefused(bool preview)
   {
      var solution = CreateWithCopies("namespace PNs { public partial class PPart { } }", ("PPart.g.cs", PartGenerated));
      await RenameSymbolGeneratedCodeTests.AssertNoErrorsAsync(solution);

      await RenameSymbolGeneratedCodeTests.AssertRefusedByBothAsync(
         solution, new LookupByPosition { FilePath = CopyPath, Line = 1, Column = 11 }, preview, PartMessage);
   }

   [Fact]
   public async Task RenameSymbol_NamespaceUsedThroughAnExternAlias_RenamesAndTheResultCompiles()
   {
      var renamed = new Case(
         [
            new("Lib", "namespace Zo { public class InLib { } }", [("Helper.g.cs", "namespace Zo { class Helper { } }")]),
            App("extern alias LX; class Uses { LX::Zo.InLib? Field; }", "Lib"),
         ],
         "Zo");
      var solution = WithExternAlias(Create(renamed), "LX");

      await AssertRenamesAsync(solution, await PositionAsync(solution, renamed), "Renamed", expectedFiles: 2);
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_NamespaceTheGeneratorKeepsUsedThroughAnExternAlias_IsRefused(bool preview)
   {
      var renamed = new Case(
         [
            new("Lib", "namespace A { public class InLib { } }", [("Helper.g.cs", "namespace A.B { public class Helper { } }")]),
            App("extern alias LX; using LX::A.B; class Uses { }", "Lib"),
         ],
         "A");
      var solution = WithExternAlias(Create(renamed), "LX");
      await RenameSymbolGeneratedCodeTests.AssertNoErrorsAsync(solution);

      await RenameSymbolGeneratedCodeTests.AssertRefusedByBothAsync(
         solution, await PositionAsync(solution, renamed), preview, NamespaceMessage("A", "A.B.Helper", "Helper.g.cs", "A.B"));
   }

   /// <summary>
   /// Returns the solution with App's reference to Lib only under the alias.
   /// </summary>
   private static Solution WithExternAlias(Solution solution, string alias)
   {
      var ids = solution.Projects.ToDictionary(project => project.Name, project => project.Id);
      return solution.WithProjectReferences(ids["App"], [new ProjectReference(ids["Lib"], aliases: [alias])]);
   }

   [Theory]
   [InlineData(null)]
   [InlineData("not valid")]
   public async Task AnalyzeChangeImpact_NamespaceTheGeneratorKeepsAndNoValidNewName_IsUnsafe(string? newValue)
   {
      var solution = Create(KeptNamespaces["the source part calls the generated part"]);
      var workspace = InMemorySolution.FakeWorkspace(solution);

      var impact = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(await PositionAsync(solution, KeptNamespaces["the source part calls the generated part"]), ChangeType.Rename, newValue, cancellationToken: CT);

      Assert.False(impact.Data.IsSafe);
      Assert.Equal(PartMessage, impact.Data.BreakingChangeReason);
   }

   [Theory]
   [MemberData(nameof(FollowedCases))]
   public async Task RenameSymbol_GeneratorFollowsTheRename_RenamesAndTheResultCompiles(string name)
   {
      var solution = Create(Followed[name]);

      await AssertRenamesAsync(solution, await PositionAsync(solution, Followed[name]), "Renamed");
   }

   [Theory]
   [MemberData(nameof(SafeCases))]
   public async Task RenameSymbol_GeneratedCodeThatTheRenameLeavesWorking_RenamesAndTheResultCompiles(string name)
   {
      var solution = Create(Safe[name]);

      await AssertRenamesAsync(solution, await PositionAsync(solution, Safe[name]), "Renamed");
   }

   /// <summary>
   /// A rename to the old name leaves the generated code matching the source.
   /// </summary>
   [Theory]
   [InlineData(true, "PNs")]
   [InlineData(false, "T")]
   public async Task RenameSymbol_KeptByTheGeneratorToItsOwnName_IsNotRefused(bool isNamespace, string newName)
   {
      var renamed = isNamespace ? KeptNamespaces["the source part calls the generated part"] : KeptTypeParameters["a class"];
      var solution = Create(renamed);

      await AssertRenamesAsync(solution, await PositionAsync(solution, renamed), newName);
   }

   /// <summary>
   /// The generated Helper uses the source type User, and no source uses Helper.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_NamespaceOfASourceTypeThatGeneratedCodeUses_IsNotRefused()
   {
      var renamed = new Case([App("namespace Zo { public class User { } }", "Helper.g.cs", "namespace Zo { static class Helper { static User? Get() => null; } }")], "Zo");
      var solution = Create(renamed);
      var workspace = InMemorySolution.FakeWorkspace(solution);
      var target = await PositionAsync(solution, renamed);

      var impact = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(target, ChangeType.Rename, "Renamed", cancellationToken: CT);
      var result = await new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, "Renamed", preview: true, cancellationToken: CT);

      Assert.Null(impact.Data.BreakingChangeReason);
      Assert.True(impact.Data.IsSafe);
      Assert.Equal(1, result.Data.TotalFiles);
   }

   /// <summary>
   /// The project Other does not name the renamed namespace.
   /// </summary>
   [Fact]
   public async Task FindKeptByGeneratorAsync_NamespaceWithoutGenerators_CompilesNoOtherProjectAndDoesNotRename()
   {
      var solution = InMemorySolution.CreateProjects(
         Folder,
         new InMemoryProject("App", [("Source.cs", "namespace Zo { class User { } }")]),
         new InMemoryProject("Other", [("Source.cs", "class Unrelated { }")]));

      Assert.Null(await FindKeptWithoutRenameAsync(solution, "Zo"));
      Assert.False(solution.Projects.Single(project => project.Name == "Other").TryGetCompilation(out _));
   }

   [Fact]
   public async Task FindKeptByGeneratorAsync_GeneratedTypeInAnotherNamespace_DoesNotRename()
   {
      var solution = Create(new Case([App("namespace Zo { class User { } } namespace Zone { partial class PPart { } }", "PPart.g.cs", "namespace Zone { partial class PPart { } }")], "Zo"));

      Assert.Null(await FindKeptWithoutRenameAsync(solution, "Zo"));
   }

   private static async Task<string?> FindKeptWithoutRenameAsync(Solution solution, string name)
   {
      var project = solution.Projects.Single(project => project.Name == "App");
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
      var symbol = compilation.GlobalNamespace.GetNamespaceMembers().Single(member => member.Name == name);

      return await RenameRefusal.FindKeptByGeneratorAsync(
         symbol, "Renamed", new RenameMembers(symbol, solution), solution, () => throw new InvalidOperationException("The check renames the symbol"), CT);
   }

   internal static async Task AssertRefusedAsync(Case refused, bool preview)
   {
      var solution = Create(refused);
      await RenameSymbolGeneratedCodeTests.AssertNoErrorsAsync(solution);

      await RenameSymbolGeneratedCodeTests.AssertRefusedByBothAsync(
         solution, await PositionAsync(solution, refused), preview, refused.Message ?? throw new InvalidOperationException("The case has a message"));
   }

   internal static async Task AssertRenamesAsync(Solution solution, SymbolLookup target, string newName, int expectedFiles = 1)
   {
      await RenameSymbolGeneratedCodeTests.AssertNoErrorsAsync(solution);
      var workspace = InMemorySolution.FakeWorkspace(solution);
      Solution? applied = null;
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._))
         .ReturnsLazily((Solution changed, CancellationToken _) =>
         {
            applied = changed;
            return true;
         });

      var impact = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(target, ChangeType.Rename, newName, cancellationToken: CT);
      var result = await new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, newName, preview: false, cancellationToken: CT);

      Assert.Null(impact.Data.BreakingChangeReason);
      Assert.True(impact.Data.IsSafe);
      Assert.True(result.Data.Applied);
      Assert.Equal(expectedFiles, result.Data.TotalFiles);
      await RenameSymbolGeneratedCodeTests.AssertNoErrorsAsync(applied ?? throw new InvalidOperationException("The rename applies a solution"));
   }

   internal static Task<LookupByPosition> PositionAsync(Solution solution, Case renamed) =>
      InMemorySolution.PositionOfAsync(solution, InMemorySolution.FilePath(Folder, "Source.cs", renamed.Projects[0].Name), renamed.Position, CT);

   /// <summary>
   /// Returns the solution of the case. The projects that a project references come before it, whatever their order in
   /// the case.
   /// </summary>
   internal static Solution Create(Case renamed)
   {
      var projects = renamed.Projects.OrderBy(project => project.References.Length).ToList();
      var solution = InMemorySolution.CreateProjects(
         Folder, [.. projects.Select(project => new InMemoryProject(project.Name, [("Source.cs", project.Text)], project.References))]);
      foreach (var project in projects.Where(project => project.Generated.Length > 0))
      {
         var projectId = solution.Projects.Single(added => added.Name == project.Name).Id;
         solution = TestGenerators.AddTo(solution, projectId, project.Generated);
      }

      return solution;
   }

   internal static string CopyPath => InMemorySolution.FilePath(Folder, "Shared.cs");

   /// <summary>
   /// Returns a solution in which App(a) and App(b) compile one file. Only App(a) defines X, and only App(b) has the
   /// generated files.
   /// </summary>
   internal static Solution CreateWithCopies(string source, params (string HintName, string Source)[] generated)
   {
      var solution = new AdhocWorkspace().CurrentSolution;
      foreach (var name in new[] { "App(a)", "App(b)" })
      {
         var projectId = ProjectId.CreateNewId();
         solution = solution.AddProject(ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            name,
            "App",
            LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: name == "App(a)" ? ["X"] : []),
            metadataReferences: TestHelpers.CoreReferences));
         solution = solution.AddDocument(DocumentId.CreateNewId(projectId), "Shared.cs", SourceText.From(source), filePath: CopyPath);
         if (name == "App(b)")
            solution = TestGenerators.AddTo(solution, projectId, generated);
      }

      return solution;
   }
}
