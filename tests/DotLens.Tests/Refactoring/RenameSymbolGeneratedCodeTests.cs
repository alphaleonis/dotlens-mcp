using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Refactoring;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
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
      public partial class Vm { }

      public partial class Derived
      {
          public partial int Answer();
      }

      public partial class Gen
      {
          public void Own() { }
      }

      public partial class Hooks
      {
          partial void OnChanged() { }

          public partial int Size => 1;

          public partial event System.Action Changed { add { } remove { } }
      }

      public static class GeneratedUses
      {
          public static int Use()
          {
              Generated.Run();
              new Gen().Extra();
              new Gen().Own();
              return new Vm().Count + new Derived().Answer();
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

   private static Solution CreateSolution()
   {
      var solution = InMemorySolution.Create(Folder, ("App.cs", Source));
      return TestGenerators.AddTo(solution, solution.ProjectIds.Single());
   }

   private static async Task AssertRefusedByBothAsync(Solution solution, SymbolLookup target, bool preview, string expectedMessage)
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

   private static async Task AssertNoErrorsAsync(Solution solution)
   {
      foreach (var project in solution.Projects)
      {
         var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic.ToString()));
      }
   }
}
