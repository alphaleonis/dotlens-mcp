using DotLens.Infrastructure;
using DotLens.Tools.Analysis;
using DotLens.Tools.Shared;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers how find_unused_code counts the members that a record's generated ToString reads: as used whenever the
/// record is used.
/// </summary>
public class RecordFormattingFixtureTests : IClassFixture<RecordFormattingFixtureWorkspace>
{
   private readonly RecordFormattingFixtureWorkspace _fixture;

   public RecordFormattingFixtureTests(RecordFormattingFixtureWorkspace fixture)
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
      Assert.Contains(project.Documents, document => Path.GetFileName(document.FilePath) == "RecordFormatting.cs");
      Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
   }

   /// <summary>
   /// Live code uses each record of RecordFormatting.cs except UnreachedNote, which only code that never runs creates.
   /// The generated printing of UnprintedMembersNote skips its static Shared and its internal Hidden. Only reflection
   /// creates the types of HandFormattedThroughBase.cs and ReflectedObjectFormatting.cs, from a name.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_MembersReadThroughGeneratedToString_ReportsUnprintedMembersAndThoseOfUnusedTypes()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var result = await tool.FindUnusedCodeAsync(
         includeInternal: true, includePrivate: true, verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

      Assert.Equivalent(
         new[]
         {
            (typeof(PropertySymbolResponse), "Shared", "RecordFormatting.cs", 57),
            (typeof(PropertySymbolResponse), "Hidden", "RecordFormatting.cs", 59),
            (typeof(ClassSymbolResponse), "UnreachedNote", "RecordFormatting.cs", 129),
            (typeof(ConstructorSymbolResponse), ".ctor", "RecordFormatting.cs", 129),
            (typeof(PropertySymbolResponse), "Text", "RecordFormatting.cs", 129),
            (typeof(ClassSymbolResponse), "UnreachedFormatting", "RecordFormatting.cs", 131),
            (typeof(MethodSymbolResponse), "Format", "RecordFormatting.cs", 133),
            (typeof(ClassSymbolResponse), "ReflectedDerivedNote", "HandFormattedThroughBase.cs", 5),
            (typeof(ConstructorSymbolResponse), ".ctor", "HandFormattedThroughBase.cs", 5),
            (typeof(PropertySymbolResponse), "Text", "HandFormattedThroughBase.cs", 5),
            (typeof(MethodSymbolResponse), "DescribeDerived", "HandFormattedThroughBase.cs", 9),
            (typeof(ClassSymbolResponse), "ReflectedShape", "HandFormattedThroughBase.cs", 14),
            (typeof(MethodSymbolResponse), "DescribeShape", "HandFormattedThroughBase.cs", 18),
            (typeof(ClassSymbolResponse), "ReflectedValue", "HandFormattedThroughBase.cs", 21),
            (typeof(MethodSymbolResponse), "DescribeValue", "HandFormattedThroughBase.cs", 25),
            (typeof(ClassSymbolResponse), "ReflectedObjectNote", "ReflectedObjectFormatting.cs", 3),
            (typeof(ConstructorSymbolResponse), ".ctor", "ReflectedObjectFormatting.cs", 3),
            (typeof(PropertySymbolResponse), "Text", "ReflectedObjectFormatting.cs", 3),
         },
         result.Data.UnusedSymbols.Select(s => (s.GetType(), s.Name, Path.GetFileName(s.Location?.FilePath), s.Location?.Line ?? 0)).ToList(),
         strict: true);
   }
}
