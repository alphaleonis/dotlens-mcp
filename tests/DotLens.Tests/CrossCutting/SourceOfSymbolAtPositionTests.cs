using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Analysis;
using DotLens.Tools.Refactoring;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DotLens.Tests.CrossCutting;

/// <summary>
/// Covers the tools that need the source of the symbol at a position, on a member from metadata and on a use of a method
/// or type declared in another file.
/// </summary>
public class SourceOfSymbolAtPositionTests
{
   private const string Folder = "SourceOfSymbolAtPosition";

   private const string LibSource = """
      public static class Lib
      {
          public static void Take(string? s)
          {
          }
      }
      """;

   private const string UseSource = """
      public static class Use
      {
          public static void Run(string value)
          {
              Lib.Take(value);
              System.Console.WriteLine(value);
              _ = value.ToString();
              _ = new System.Collections.Generic.List<int>();
          }
      }
      """;

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   private static string LibPath => InMemorySolution.FilePath(Folder, "Lib.cs");

   private static string UsePath => InMemorySolution.FilePath(Folder, "Use.cs");

   private readonly Solution _solution = InMemorySolution.Create(Folder, ("Lib.cs", LibSource), ("Use.cs", UseSource));

   [Theory]
   [InlineData("WriteLine")]
   [InlineData("ToString")]
   public async Task AddNullChecks_MemberFromMetadataByPosition_ThrowsSymbolInMetadata(string memberName)
   {
      var workspace = InMemorySolution.FakeWorkspace(_solution);
      var position = await PositionOfAsync(memberName);

      var ex = await Assert.ThrowsAsync<ToolException>(() => new AddNullChecksTool(workspace, new SymbolLookupService(workspace))
         .AddNullChecksAsync(position, preview: false, cancellationToken: CT));

      Assert.Equal(ErrorCodes.SymbolInMetadata, ex.Code);
      Assert.Equal(SymbolLookupService.InMetadataMessage, ex.Message);
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).MustNotHaveHappened();
   }

   [Theory]
   [InlineData("WriteLine")]
   [InlineData("ToString")]
   public async Task AnalyzeDataFlow_MemberFromMetadataByPosition_ThrowsSymbolInMetadata(string memberName)
   {
      var workspace = InMemorySolution.FakeWorkspace(_solution);
      var position = await PositionOfAsync(memberName);

      var ex = await Assert.ThrowsAsync<ToolException>(() => new AnalyzeDataFlowTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeDataFlowAsync(new DataFlowTargetByMethod { Method = position }, CT));

      Assert.Equal(ErrorCodes.SymbolInMetadata, ex.Code);
      Assert.Equal("Cannot analyze data flow for metadata symbol (no source code available)", ex.Message);
   }

   [Theory]
   [InlineData("WriteLine")]
   [InlineData("ToString")]
   public async Task AnalyzeControlFlow_MemberFromMetadataByPosition_ThrowsSymbolInMetadata(string memberName)
   {
      var workspace = InMemorySolution.FakeWorkspace(_solution);
      var position = await PositionOfAsync(memberName);

      var ex = await Assert.ThrowsAsync<ToolException>(() => new AnalyzeControlFlowTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeControlFlowAsync(new ControlFlowTargetByMethod { Method = position }, CT));

      Assert.Equal(ErrorCodes.SymbolInMetadata, ex.Code);
      Assert.Equal("Cannot analyze control flow for metadata symbol (no source code available)", ex.Message);
   }

   [Theory]
   [InlineData("WriteLine")]
   [InlineData("ToString")]
   public async Task GetComplexityMetrics_MemberFromMetadataByPosition_ThrowsSymbolInMetadata(string memberName)
   {
      var workspace = InMemorySolution.FakeWorkspace(_solution);
      var position = await PositionOfAsync(memberName);

      var ex = await Assert.ThrowsAsync<ToolException>(() => new GetComplexityMetricsTool(workspace, new SymbolLookupService(workspace))
         .GetComplexityMetricsAsync(new ComplexityTargetMethod { Method = position }, cancellationToken: CT));

      Assert.Equal(ErrorCodes.SymbolInMetadata, ex.Code);
      Assert.Equal("Cannot analyze complexity for metadata symbol (no source code available)", ex.Message);
   }

   [Fact]
   public async Task ImplementMissingMembers_TypeFromMetadataByPosition_ThrowsSymbolInMetadata()
   {
      var workspace = InMemorySolution.FakeWorkspace(_solution);
      var position = await PositionOfAsync("List<int>");

      var ex = await Assert.ThrowsAsync<ToolException>(() => new ImplementMissingMembersTool(workspace, new SymbolLookupService(workspace))
         .ImplementMissingMembersAsync(position, preview: false, cancellationToken: CT));

      Assert.Equal(ErrorCodes.SymbolInMetadata, ex.Code);
      Assert.Equal("Cannot implement members for metadata symbol 'List'", ex.Message);
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).MustNotHaveHappened();
   }

   [Fact]
   public async Task AddNullChecks_ByPositionOverACallOfAMethodDeclaredInAnotherFile_EditsTheDeclaringFile()
   {
      var workspace = InMemorySolution.FakeWorkspace(_solution);
      Solution? applied = null;
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._))
         .ReturnsLazily((Solution solution, CancellationToken _) =>
         {
            applied = solution;
            return true;
         });

      var result = await new AddNullChecksTool(workspace, new SymbolLookupService(workspace))
         .AddNullChecksAsync(await PositionOfAsync("Take(value)"), preview: false, cancellationToken: CT);

      Assert.True(result.Data.Applied);
      Assert.Equal(LibPath, result.Data.FilePath);
      Assert.NotNull(applied);
      Assert.Equal(
         """
         public static class Lib
         {
             public static void Take(string? s)
             {
                 System.ArgumentNullException.ThrowIfNull(s);
             }
         }
         """.ReplaceLineEndings("\n"),
         (await TextAtAsync(applied, LibPath)).ReplaceLineEndings("\n"));
      Assert.Equal(UseSource, await TextAtAsync(applied, UsePath));
   }

   [Fact]
   public async Task ImplementMissingMembers_ByPositionOverAUseOfATypeDeclaredInAnotherFile_EditsTheDeclaringFile()
   {
      const string folder = "ImplementMissingMembersAtUse";
      var solution = InMemorySolution.Create(
         folder,
         ("Resource.cs", """
            public sealed class Resource : System.IDisposable
            {
            }
            """),
         ("Use.cs", """
            public static class Use
            {
                public static object Make() => new Resource();
            }
            """));
      var workspace = InMemorySolution.FakeWorkspace(solution);
      var position = await InMemorySolution.PositionOfAsync(solution, InMemorySolution.FilePath(folder, "Use.cs"), "Resource()", CT);

      var result = await new ImplementMissingMembersTool(workspace, new SymbolLookupService(workspace))
         .ImplementMissingMembersAsync(position, cancellationToken: CT);

      var changedFile = Assert.Single(result.Data.ChangedFiles);
      Assert.Equal(InMemorySolution.FilePath(folder, "Resource.cs"), changedFile.FilePath);
      Assert.Contains("public void Dispose()", changedFile.NewText);
   }

   private Task<LookupByPosition> PositionOfAsync(string text) => InMemorySolution.PositionOfAsync(_solution, UsePath, text, CT);

   private static async Task<string> TextAtAsync(Solution solution, string filePath)
   {
      var document = solution.Projects.SelectMany(project => project.Documents).Single(d => d.FilePath == filePath);
      return (await document.GetTextAsync(CT)).ToString();
   }
}
