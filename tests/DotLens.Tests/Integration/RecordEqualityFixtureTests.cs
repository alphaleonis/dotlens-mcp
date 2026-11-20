using DotLens.Infrastructure;
using DotLens.Infrastructure.Results;
using DotLens.Tools.Analysis;
using DotLens.Tools.Shared;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers how find_unused_code counts the members that a record's generated Equals and GetHashCode read.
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
   /// Live code reads the members of each record only through the record's generated equality, one record for each
   /// kind of site that can run it: an operator, an Equals or GetHashCode call, a conversion, a generic method or
   /// collection from outside the source, a generic class that compares its type parameter, a record, generic base
   /// record, tuple or struct that compares it, and a method group. Where the site also formats its record, a private
   /// Hidden property, which the generated printing skips, carries the case. OwnTypeOnlyKey, ListStoredKey and SourceBoxedKey travel only as their own
   /// types, through the storage members of a list or through a generic class that only stores them. HandEquatedKey's
   /// hand-written Equals skips Skipped, and only code that never runs compares UnreachedKey.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_MembersReadThroughGeneratedEquality_ReportsOnlyWhatNothingCompares()
   {
      var result = await FindUnusedCodeAsync();

      Assert.Equivalent(
         new[]
         {
            (typeof(PropertySymbolResponse), "Text", "RecordEquality.cs", 121),
            (typeof(PropertySymbolResponse), "Text", "RecordEquality.cs", 123),
            (typeof(PropertySymbolResponse), "Text", "RecordEquality.cs", 125),
            (typeof(PropertySymbolResponse), "Skipped", "RecordEquality.cs", 127),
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
   /// Live code compares HandEquatedKey with ==, which runs its hand-written Equals.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_HandWrittenEqualsSkipsProperty_ReportsSkippedProperty()
   {
      var result = await FindUnusedCodeAsync();

      Assert.Equivalent(
         new[] { (typeof(PropertySymbolResponse), "Skipped", "RecordEquality.cs", 127) },
         Unused(result).Where(symbol => symbol.Line == 127).ToList(),
         strict: true);
   }

   private async Task<ToolResult<FindUnusedCodeResponse>> FindUnusedCodeAsync() =>
      await new FindUnusedCodeTool(_fixture.Workspace).FindUnusedCodeAsync(
         includeInternal: true, includePrivate: true, verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

   private static List<(Type Kind, string Name, string? File, int Line)> Unused(ToolResult<FindUnusedCodeResponse> result) =>
      result.Data.UnusedSymbols.Select(s => (s.GetType(), s.Name, Path.GetFileName(s.Location?.FilePath), s.Location?.Line ?? 0)).ToList();
}
