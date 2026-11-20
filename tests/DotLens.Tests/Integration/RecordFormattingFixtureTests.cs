using DotLens.Infrastructure;
using DotLens.Tools.Analysis;
using DotLens.Tools.Shared;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers how find_unused_code counts the members that a record's generated ToString reads.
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
   /// Live code reads the members of each record only through the record's generated ToString, which formats it in an
   /// interpolation, a concatenation, a ToString call, an object, generic or interface argument, a dynamic or boxed
   /// value, a covariant list, a record that prints it, or an inherited method that formats this. Method groups and
   /// delegate variance hand records to object parameters, generic classes format their type parameter, also behind a
   /// generic interface or abstract base that reflection fills, and code formats base-typed or interface-typed values
   /// of DerivedOnlyNote and of records that reflection creates. ChainedNote
   /// prints a value of its own type. StoredNote, TypedGroupNote, BoxedOnlyNote, EnumeratedOnlyNote, InjectedStoreNote and
   /// KeptInterfaceNote travel only as their own types, an interface value that nothing formats or a type parameter
   /// that nothing formats, and only code that never runs formats UnreachedNote. The generated printing
   /// skips static and non-public members, and a hand-written ToString or PrintMembers decides what its record prints.
   /// Nothing names the types of HandFormattedThroughBase.cs, which reflection creates and code formats as a base
   /// record, an interface or object, so their hand-written ToString runs while the types are unused.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_MembersReadThroughGeneratedToString_ReportsOnlyWhatNothingFormats()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var result = await tool.FindUnusedCodeAsync(
         includeInternal: true, includePrivate: true, verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

      Assert.Equivalent(
         new[]
         {
            (typeof(PropertySymbolResponse), "Shared", "RecordFormatting.cs", 57),
            (typeof(PropertySymbolResponse), "Hidden", "RecordFormatting.cs", 59),
            (typeof(PropertySymbolResponse), "Text", "RecordFormatting.cs", 62),
            (typeof(PropertySymbolResponse), "Text", "RecordFormatting.cs", 64),
            (typeof(PropertySymbolResponse), "At", "RecordFormatting.cs", 69),
            (typeof(ClassSymbolResponse), "UnreachedNote", "RecordFormatting.cs", 129),
            (typeof(ConstructorSymbolResponse), ".ctor", "RecordFormatting.cs", 129),
            (typeof(PropertySymbolResponse), "Text", "RecordFormatting.cs", 129),
            (typeof(ClassSymbolResponse), "UnreachedFormatting", "RecordFormatting.cs", 131),
            (typeof(MethodSymbolResponse), "Format", "RecordFormatting.cs", 133),
            (typeof(PropertySymbolResponse), "Text", "RecordFormatting.cs", 146),
            (typeof(PropertySymbolResponse), "Text", "RecordFormatting.cs", 154),
            (typeof(PropertySymbolResponse), "Text", "RecordFormatting.cs", 234),
            (typeof(PropertySymbolResponse), "Text", "RecordFormatting.cs", 254),
            (typeof(PropertySymbolResponse), "Text", "RecordFormatting.cs", 262),
            (typeof(ClassSymbolResponse), "ReflectedDerivedNote", "HandFormattedThroughBase.cs", 5),
            (typeof(ConstructorSymbolResponse), ".ctor", "HandFormattedThroughBase.cs", 5),
            (typeof(ClassSymbolResponse), "ReflectedShape", "HandFormattedThroughBase.cs", 14),
            (typeof(ClassSymbolResponse), "ReflectedValue", "HandFormattedThroughBase.cs", 21),
         },
         result.Data.UnusedSymbols.Select(s => (s.GetType(), s.Name, Path.GetFileName(s.Location?.FilePath), s.Location?.Line ?? 0)).ToList(),
         strict: true);
   }
}
