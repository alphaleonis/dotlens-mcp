using DotLens.Infrastructure;
using DotLens.Infrastructure.Results;
using DotLens.Tools.Analysis;
using DotLens.Tools.Shared;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers how find_unused_code counts the members that a record's generated Equals and GetHashCode read: as used
/// whenever the record is used.
/// </summary>
public class RecordEqualityFixtureTests : IClassFixture<RecordEqualityFixtureWorkspace>
{
   private readonly RecordEqualityFixtureWorkspace _fixture;

   public RecordEqualityFixtureTests(RecordEqualityFixtureWorkspace fixture)
   {
      _fixture = fixture;
   }

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   [Fact]
   public async Task Diagnostics_ReportsNoErrors()
   {
      var project = Assert.Single(_fixture.Workspace.EnsureSolutionLoaded().Projects);
      var compilation = await project.GetCompilationAsync(CT);

      Assert.NotNull(compilation);
      Assert.Contains(project.Documents, document => Path.GetFileName(document.FilePath) == "RecordEquality.cs");
      Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
   }

   /// <summary>
   /// Live code reads the members of each record only through the record's generated equality or printing, so every
   /// record that live code uses keeps its members. Only code that never runs creates UnreachedKey. StructHolder is no
   /// record, so ValueType.Equals, which compares its Item when a set hashes it, gives Item no reader.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_MembersReadThroughGeneratedEquality_ReportsOnlyThoseOfUnusedRecordsAndStructs()
   {
      var result = await FindUnusedCodeAsync();

      Assert.Equivalent(
         new[]
         {
            (typeof(PropertySymbolResponse), "Item", "RecordEquality.cs", 109),
            (typeof(ClassSymbolResponse), "UnreachedKey", "RecordEquality.cs", 275),
            (typeof(ConstructorSymbolResponse), ".ctor", "RecordEquality.cs", 275),
            (typeof(PropertySymbolResponse), "Text", "RecordEquality.cs", 275),
            (typeof(ClassSymbolResponse), "UnreachedEquality", "RecordEquality.cs", 277),
            (typeof(MethodSymbolResponse), "Compare", "RecordEquality.cs", 279),
         },
         Unused(result),
         strict: true);
   }

   /// <summary>
   /// HandEquatedKey's hand-written Equals and GetHashCode skip Skipped, but its generated PrintMembers prints it.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_HandWrittenEqualsSkipsPrintedProperty_DoesNotReportIt()
   {
      var result = await FindUnusedCodeAsync();

      Assert.DoesNotContain(Unused(result), symbol => symbol.Line == 127);
   }

   private async Task<ToolResult<FindUnusedCodeResponse>> FindUnusedCodeAsync() =>
      await new FindUnusedCodeTool(_fixture.Workspace).FindUnusedCodeAsync(
         includeInternal: true, includePrivate: true, verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

   private static List<(Type Kind, string Name, string? File, int Line)> Unused(ToolResult<FindUnusedCodeResponse> result) =>
      result.Data.UnusedSymbols.Select(s => (s.GetType(), s.Name, Path.GetFileName(s.Location?.FilePath), s.Location?.Line ?? 0)).ToList();
}
