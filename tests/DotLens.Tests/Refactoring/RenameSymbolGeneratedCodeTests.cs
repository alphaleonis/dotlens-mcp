using DotLens.Infrastructure;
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
/// Covers rename_symbol and analyze_change_impact on symbols that <see cref="TestGenerators"/> declare in generated
/// code, alone or beside a declaration in source.
/// </summary>
public class RenameSymbolGeneratedCodeTests
{
   private const string Folder = "RenameSymbolGeneratedCode";

   private const string Source = """
      public sealed class ObsAttribute : System.Attribute { }

      [Obs]
      public partial class Vm
      {
          public Vm() { }

          static Vm() { } // static

          ~Vm() { }
      }

      public partial class Derived
      {
          public partial int Answer();
      }

      public partial class Gen
      {
          public Gen() { }

          static Gen() { } // static

          ~Gen() { }

          public void Own() { }
      }

      public partial class Hooks
      {
          partial void OnChanged() { }

          public partial int Size => 1;

          public partial event System.Action Changed { add { } remove { } }
      }

      public partial class Fixed
      {
          public partial void Fx();

          public partial int Prop { get; }
      }

      namespace Zone
      {
          public class User { }
      }

      public static class GeneratedUses
      {
          public static int Use()
          {
              Generated.Run();
              new Gen().Extra();
              new Gen().Own();
              new Fixed().Fx();
              return new Vm().Count + new Derived().Answer() + new Fixed().Prop;
          }
      }
      """;

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   private static string FilePath => InMemorySolution.FilePath(Folder, "App.cs");

   public static TheoryData<string, string, bool, string> DeclaredOnlyInGeneratedCodeCases()
   {
      const string run = "Generated.Run() is declared only in generated code, in Generated.g.cs, which a rename does not edit, so its uses would no longer compile. Nothing was renamed.";
      const string generated = "Generated is declared only in generated code, in Generated.g.cs, which a rename does not edit, so its uses would no longer compile. Nothing was renamed.";
      const string extra = "Gen.Extra() is declared only in generated code, in Gen.g.cs, which a rename does not edit, so its uses would no longer compile. Nothing was renamed.";
      (string Name, string Position, string Message)[] cases =
      [
         ("Generated.Run", "Run();", run),
         ("Generated", "Generated.Run", generated),
         ("Gen.Extra", "Extra()", extra),
      ];
      var data = new TheoryData<string, string, bool, string>();
      foreach (var (name, position, message) in cases)
      {
         data.Add(name, position, true, message);
         data.Add(name, position, false, message);
      }

      return data;
   }

   [Theory]
   [MemberData(nameof(DeclaredOnlyInGeneratedCodeCases))]
   public async Task RenameSymbol_SymbolDeclaredOnlyInGeneratedCode_IsRefusedByPositionAndByName(string name, string position, bool preview, string expectedMessage)
   {
      var solution = CreateSolution();
      await AssertNoErrorsAsync(solution);

      await AssertRefusedByBothAsync(solution, new LookupByName { Name = name }, preview, expectedMessage);
      await AssertRefusedByBothAsync(solution, await InMemorySolution.PositionOfAsync(solution, FilePath, position, CT), preview, expectedMessage);
   }

   [Theory]
   [InlineData("Vm", "Vm")]
   [InlineData("Derived.Answer", "Answer")]
   [InlineData("Gen.Own", "Own")]
   public async Task RenameSymbol_PartlyGeneratedUnchanged_RenamesTheSourceDeclarationAndItsUses(string name, string oldName)
   {
      var solution = CreateSolution();
      await AssertNoErrorsAsync(solution);
      var workspace = InMemorySolution.FakeWorkspace(solution);
      Solution? applied = null;
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._))
         .ReturnsLazily((Solution changed, CancellationToken _) =>
         {
            applied = changed;
            return true;
         });
      var target = new LookupByName { Name = name };

      var impact = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(target, ChangeType.Rename, "Renamed", cancellationToken: CT);
      var result = await new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, "Renamed", preview: false, cancellationToken: CT);

      Assert.True(impact.Data.IsSafe);
      Assert.True(result.Data.Applied);
      var renamed = applied ?? throw new InvalidOperationException("The rename applies a solution");
      var document = renamed.Projects.SelectMany(project => project.Documents).Single(document => document.FilePath == FilePath);
      Assert.Equal(Source.Replace(oldName, "Renamed", StringComparison.Ordinal), (await document.GetTextAsync(CT)).ToString());
      await AssertNoErrorsAsync(renamed);
   }

   public static TheoryData<string, string, bool, string> GeneratorKeepsTheNameCases()
   {
      (string Name, string Position, string Message)[] cases =
      [
         ("Gen", "Gen().Own", KeptMessage("Gen", "Gen.g.cs", "Gen")),
         ("Gen", "Gen() { }", KeptMessage("Gen", "Gen.g.cs", "Gen")),
         ("Gen", "Gen() { } // static", KeptMessage("Gen", "Gen.g.cs", "Gen")),
         ("Gen", "~Gen", KeptMessage("Gen", "Gen.g.cs", "Gen")),
         ("Fixed.Fx", "Fx();", KeptMessage("Fixed.Fx()", "Fixed.g.cs", "Fx")),
         ("Fixed.Prop", "Prop {", KeptMessage("Fixed.Prop", "Fixed.g.cs", "Prop")),
         ("Hooks.OnChanged", "OnChanged()", KeptMessage("Hooks.OnChanged()", "Hooks.g.cs", "OnChanged")),
         ("Hooks.Size", "Size =>", KeptMessage("Hooks.Size", "Hooks.g.cs", "Size")),
         ("Hooks.Changed", "Changed {", KeptMessage("Hooks.Changed", "Hooks.g.cs", "Changed")),
      ];
      var data = new TheoryData<string, string, bool, string>();
      foreach (var (name, position, message) in cases)
      {
         data.Add(name, position, true, message);
         data.Add(name, position, false, message);
      }

      return data;
   }

   [Theory]
   [MemberData(nameof(GeneratorKeepsTheNameCases))]
   public async Task RenameSymbol_GeneratorKeepsTheName_IsRefusedByPositionAndByName(string name, string position, bool preview, string expectedMessage)
   {
      var solution = CreateSolution();
      await AssertNoErrorsAsync(solution);

      await AssertRefusedByBothAsync(solution, new LookupByName { Name = name }, preview, expectedMessage);
      await AssertRefusedByBothAsync(solution, await InMemorySolution.PositionOfAsync(solution, FilePath, position, CT), preview, expectedMessage);
   }

   [Theory]
   [InlineData(null)]
   [InlineData("not valid")]
   public async Task AnalyzeChangeImpact_GeneratorKeepsTheNameAndNoValidNewName_IsUnsafe(string? newValue)
   {
      var workspace = InMemorySolution.FakeWorkspace(CreateSolution());

      var impact = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(new LookupByName { Name = "Gen" }, ChangeType.Rename, newValue, cancellationToken: CT);

      Assert.False(impact.Data.IsSafe);
      Assert.Equal(KeptMessage("Gen", "Gen.g.cs", "Gen"), impact.Data.BreakingChangeReason);
   }

   /// <summary>
   /// A rename to the old name leaves the generated part matching the source.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_PartlyGeneratedToItsOwnName_IsNotRefused()
   {
      var workspace = InMemorySolution.FakeWorkspace(CreateSolution());
      Solution? applied = null;
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._))
         .ReturnsLazily((Solution changed, CancellationToken _) =>
         {
            applied = changed;
            return true;
         });
      var target = new LookupByName { Name = "Gen" };

      var impact = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(target, ChangeType.Rename, "Gen", cancellationToken: CT);
      var result = await new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, "Gen", preview: false, cancellationToken: CT);

      Assert.True(impact.Data.IsSafe);
      Assert.Null(impact.Data.BreakingChangeReason);
      Assert.True(result.Data.Applied);
      var renamed = applied ?? throw new InvalidOperationException("The rename applies a solution");
      var document = renamed.Projects.SelectMany(project => project.Documents).Single(document => document.FilePath == FilePath);
      Assert.Equal(Source, (await document.GetTextAsync(CT)).ToString());
      await AssertNoErrorsAsync(renamed);
   }

   /// <summary>
   /// Only App(a) defines X, so the local there takes the new name of the method, and Roslyn qualifies the call in
   /// App(a)'s copy only. The method's implementation is generated, so analyze_change_impact runs the rename.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task AnalyzeChangeImpact_PartlyGeneratedInAFileWhoseCopiesTheRenameEditsDifferently_IsUnsafeWithTheRenameError(bool preview)
   {
      const string source = """
         public partial class Base { public virtual partial int M(); }
         public class Derived : Base
         {
             public void Run()
             {
         #if X
                 int N = 0;
         #endif
                 M();
             }
         }

         """;
      var solution = new AdhocWorkspace().CurrentSolution;
      foreach (var (name, symbols) in new[] { ("App(a)", new[] { "X" }), ("App(b)", Array.Empty<string>()) })
      {
         var projectId = ProjectId.CreateNewId();
         solution = solution.AddProject(ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            name,
            "App",
            LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: symbols),
            metadataReferences: TestHelpers.CoreReferences));
         solution = solution.AddDocument(DocumentId.CreateNewId(projectId), "Shared.cs", SourceText.From(source), filePath: InMemorySolution.FilePath(Folder, "Shared.cs"));
         solution = TestGenerators.AddTo(solution, projectId);
      }

      await AssertNoErrorsAsync(solution);
      var workspace = InMemorySolution.FakeWorkspace(solution);
      var target = new LookupByName { Name = "Base.M" };
      var expectedMessage = $"Cannot rename Base.M(): the projects that compile {InMemorySolution.FilePath(Folder, "Shared.cs")} edit it differently at line 9, so no single text of the file holds the rename of each project. Nothing was renamed.";

      var impact = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(target, ChangeType.Rename, "N", cancellationToken: CT);
      var refusal = await Assert.ThrowsAsync<ToolException>(() => new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, "N", preview, cancellationToken: CT));

      Assert.False(impact.Data.IsSafe);
      Assert.Equal(expectedMessage, impact.Data.BreakingChangeReason);
      Assert.Equal<string>([], impact.Data.Suggestions);
      Assert.Equal(ErrorCodes.NotSupported, refusal.Code);
      Assert.Equal(expectedMessage, refusal.Message);
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).MustNotHaveHappened();
   }

   [Theory]
   [InlineData("Vm", "Vm", "Vm().Count", true)]
   [InlineData("Vm", "Vm", "Vm().Count", false)]
   [InlineData("Vm", "Vm", "Vm() { }", false)]
   [InlineData("Vm", "Vm", "Vm() { } // static", false)]
   [InlineData("Vm", "Vm", "~Vm", false)]
   [InlineData("Derived.Answer", "Answer", "Answer();", true)]
   [InlineData("Derived.Answer", "Answer", "Answer();", false)]
   public async Task RenameSymbol_GeneratorFollowsTheName_RenamesByPositionAndByNameAndTheResultCompiles(string name, string oldName, string position, bool byName)
   {
      var solution = CreateSolution();
      await AssertNoErrorsAsync(solution);
      var workspace = InMemorySolution.FakeWorkspace(solution);
      Solution? applied = null;
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._))
         .ReturnsLazily((Solution changed, CancellationToken _) =>
         {
            applied = changed;
            return true;
         });
      SymbolLookup target = byName ? new LookupByName { Name = name } : await InMemorySolution.PositionOfAsync(solution, FilePath, position, CT);

      var impact = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(target, ChangeType.Rename, "Renamed", cancellationToken: CT);
      var preview = await new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, "Renamed", preview: true, cancellationToken: CT);
      var result = await new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, "Renamed", preview: false, cancellationToken: CT);

      Assert.True(impact.Data.IsSafe);
      Assert.Null(impact.Data.BreakingChangeReason);
      Assert.True(preview.Data.Preview);
      Assert.Equal(1, preview.Data.TotalFiles);
      Assert.True(result.Data.Applied);
      Assert.Equal(1, result.Data.TotalFiles);
      var renamed = applied ?? throw new InvalidOperationException("The rename applies a solution");
      var document = renamed.Projects.SelectMany(project => project.Documents).Single(document => document.FilePath == FilePath);
      Assert.Equal(Source.Replace(oldName, "Renamed", StringComparison.Ordinal), (await document.GetTextAsync(CT)).ToString());
      await AssertNoErrorsAsync(renamed);
   }

   /// <summary>
   /// The generator also declares a class in the namespace Zone, under a fixed name.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_NamespaceThatAGeneratorAlsoDeclares_RenamesAndTheResultCompiles(bool preview)
   {
      var solution = CreateSolution();
      await AssertNoErrorsAsync(solution);
      var workspace = InMemorySolution.FakeWorkspace(solution);
      Solution? applied = null;
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._))
         .ReturnsLazily((Solution changed, CancellationToken _) =>
         {
            applied = changed;
            return true;
         });
      var target = await InMemorySolution.PositionOfAsync(solution, FilePath, "Zone", CT);

      var impact = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(target, ChangeType.Rename, "Renamed", cancellationToken: CT);
      var result = await new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, "Renamed", preview, cancellationToken: CT);

      Assert.True(impact.Data.IsSafe);
      Assert.Null(impact.Data.BreakingChangeReason);
      Assert.Equal(1, result.Data.TotalFiles);
      Assert.Equal(preview, result.Data.Preview);
      Assert.Equal(!preview, result.Data.Applied);
      if (preview)
      {
         A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).MustNotHaveHappened();
         return;
      }

      var renamed = applied ?? throw new InvalidOperationException("The rename applies a solution");
      var document = renamed.Projects.SelectMany(project => project.Documents).Single(document => document.FilePath == FilePath);
      Assert.Equal(Source.Replace("Zone", "Renamed", StringComparison.Ordinal), (await document.GetTextAsync(CT)).ToString());
      await AssertNoErrorsAsync(renamed);
   }

   /// <summary>
   /// The lookup by name gives the generated definition of each, whose implementation is in source.
   /// </summary>
   [Theory]
   [InlineData("Hooks.OnChanged")]
   [InlineData("Hooks.Size")]
   [InlineData("Hooks.Changed")]
   public async Task FindOnlyGeneratedFile_PartialMemberWithAGeneratedDefinition_IsNull(string name)
   {
      var solution = CreateSolution();
      await AssertNoErrorsAsync(solution);
      var workspace = InMemorySolution.FakeWorkspace(solution);
      var symbol = (await new SymbolLookupService(workspace).FindSingleAsync<ISymbol>(new LookupByName { Name = name }, cancellationToken: CT)).Symbol;

      Assert.Equal(["Hooks.g.cs"], symbol.Locations.Select(location => Path.GetFileName(location.SourceTree?.FilePath)));
      Assert.Null(RenameRefusal.FindOnlyGeneratedFile(symbol, solution));
   }

   [Theory]
   [InlineData("Generated.Run", "Generated.g.cs")]
   [InlineData("Gen.Extra", "Gen.g.cs")]
   public async Task FindOnlyGeneratedFile_MemberDeclaredOnlyInGeneratedCode_IsItsFile(string name, string expectedFile)
   {
      var solution = CreateSolution();
      var workspace = InMemorySolution.FakeWorkspace(solution);
      var symbol = (await new SymbolLookupService(workspace).FindSingleAsync<ISymbol>(new LookupByName { Name = name }, cancellationToken: CT)).Symbol;

      Assert.Equal(expectedFile, RenameRefusal.FindOnlyGeneratedFile(symbol, solution));
   }

   private static string KeptMessage(string symbol, string file, string name) =>
      $"{symbol} is partly declared in generated code, in {file}, and its generator keeps that part named {name}, so after the rename the code would no longer compile. Nothing was renamed.";

   private static Solution CreateSolution()
   {
      var solution = InMemorySolution.Create(Folder, ("App.cs", Source));
      return TestGenerators.AddTo(solution, solution.ProjectIds.Single());
   }

   internal static async Task AssertRefusedByBothAsync(Solution solution, SymbolLookup target, bool preview, string expectedMessage)
   {
      var workspace = InMemorySolution.FakeWorkspace(solution);

      var impact = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(target, ChangeType.Rename, "Renamed", cancellationToken: CT);
      var refusal = await Assert.ThrowsAsync<ToolException>(() => new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, "Renamed", preview, cancellationToken: CT));

      Assert.False(impact.Data.IsSafe);
      Assert.Equal(expectedMessage, impact.Data.BreakingChangeReason);
      Assert.Equal<string>([], impact.Data.Suggestions);
      Assert.Equal(ErrorCodes.NotSupported, refusal.Code);
      Assert.Equal(expectedMessage, refusal.Message);
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).MustNotHaveHappened();
   }

   internal static async Task AssertNoErrorsAsync(Solution solution)
   {
      foreach (var project in solution.Projects)
      {
         var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic.ToString()));
      }
   }
}
