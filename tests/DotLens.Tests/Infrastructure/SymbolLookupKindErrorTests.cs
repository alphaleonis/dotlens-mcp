using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Infrastructure;

/// <summary>
/// Covers the errors of a symbol lookup that finds nothing it accepts: WRONG_SYMBOL_KIND, which names the kind and name
/// of each symbol found, and SYMBOL_NOT_FOUND when the lookup finds no symbol at all.
/// </summary>
public class SymbolLookupKindErrorTests
{
   private const string Code = """
      namespace Look;

      public class Picks
      {
         public void Pick(int value) { }
         public void Pick(string value) { }
         public void Pick(long value) { }
         public void Pick(double value) { }
         public void Pick(bool value) { }
         public void Pick(char value) { }
      }

      public class Holder
      {
         public int Size { get; }
         public int this[int index] => index;
         public Holder() { }
         public static Holder operator +(Holder a, Holder b) => a;
         public int Compute() { int Local() => 1; return Local(); }
      }

      public struct Gauge { public int Size; }
      public static class Limits { public const int Size = 1; }
      public enum Shade { Size }
      public record Entry(int Id);
      public record struct Point(int X);
      public interface IShape { }
      public delegate void Notify();
      public static class Values { public static int One() => 1 + 2; }
      """;

   private static readonly string FilePath = Path.Combine(Path.GetTempPath(), "SymbolLookupKindError", "Look.cs");

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   [Theory]
   [InlineData("Picks", "the class 'Picks'")]
   [InlineData("Pick(int", "the method 'Picks.Pick(int)'")]
   [InlineData("Size { get; }", "the property 'Holder.Size'")]
   [InlineData("this[int index]", "the indexer 'Holder.this[int]'")]
   [InlineData("index]", "the parameter 'index'")]
   [InlineData("Holder() { }", "the constructor 'Holder.Holder()'")]
   [InlineData("+(Holder a", "the operator 'Holder.operator +(Holder, Holder)'")]
   [InlineData("Local() =>", "the local function 'Local()'")]
   [InlineData("Gauge", "the struct 'Gauge'")]
   [InlineData("Size; }", "the field 'Gauge.Size'")]
   [InlineData("Size = 1", "the constant 'Limits.Size'")]
   [InlineData("Size }", "the enum member 'Shade.Size'")]
   [InlineData("Entry(", "the record 'Entry'")]
   [InlineData("Point(", "the record struct 'Point'")]
   [InlineData("IShape", "the interface 'IShape'")]
   [InlineData("Notify", "the delegate 'Notify'")]
   public async Task FindSingleAsync_PositionOfOtherKind_ReportsWrongSymbolKindWithKindAndName(string marker, string found)
   {
      var lookup = At(marker);

      var ex = await Assert.ThrowsAsync<ToolException>(() => CreateService().FindSingleAsync<INamespaceSymbol>(lookup, cancellationToken: CT));

      Assert.Equal(
         (ErrorCodes.WrongSymbolKind, $"Expected a namespace, but the symbol at {FilePath}:{lookup.Line}:{lookup.Column} is {found}"),
         (ex.Code, ex.Message));
   }

   [Fact]
   public async Task FindSingleAsync_NamespacePositionForType_ReportsWrongSymbolKind()
   {
      var lookup = At("Look;");

      var ex = await Assert.ThrowsAsync<ToolException>(() => CreateService().FindSingleAsync<INamedTypeSymbol>(lookup, cancellationToken: CT));

      Assert.Equal(
         (ErrorCodes.WrongSymbolKind, $"Expected a type, but the symbol at {FilePath}:1:11 is the namespace 'Look'"),
         (ex.Code, ex.Message));
   }

   [Fact]
   public async Task FindSingleAsync_NameOfSeveralOtherKinds_ListsEachKindAndName()
   {
      var ex = await Assert.ThrowsAsync<ToolException>(() =>
         CreateService().FindSingleAsync<INamedTypeSymbol>(new LookupByName { Name = "Size" }, cancellationToken: CT));

      Assert.Equal(
         (ErrorCodes.WrongSymbolKind,
            "Expected a type, but the symbols named 'Size' are the property 'Holder.Size', the field 'Gauge.Size', the constant 'Limits.Size' and the enum member 'Shade.Size'"),
         (ex.Code, ex.Message));
   }

   /// <summary>
   /// Picks.Pick has six overloads, one more than the error lists.
   /// </summary>
   [Fact]
   public async Task FindSingleAsync_NameOfManyOtherKinds_ListsFiveAndCountsTheRest()
   {
      var ex = await Assert.ThrowsAsync<ToolException>(() =>
         CreateService().FindSingleAsync<INamedTypeSymbol>(new LookupByName { Name = "Picks.Pick" }, cancellationToken: CT));

      Assert.Equal(
         (ErrorCodes.WrongSymbolKind,
            "Expected a type, but the symbols named 'Picks.Pick' are the method 'Picks.Pick(int)', the method 'Picks.Pick(string)', the method 'Picks.Pick(long)', the method 'Picks.Pick(double)', the method 'Picks.Pick(bool)' and 1 more"),
         (ex.Code, ex.Message));
   }

   [Fact]
   public async Task FindSingleSourceSymbolAsync_NameOfOtherKind_ReportsWrongSymbolKind()
   {
      var ex = await Assert.ThrowsAsync<ToolException>(() =>
         CreateService().FindSingleSourceSymbolAsync<IMethodSymbol>(new LookupByName { Name = "Holder.Size" }, CT));

      Assert.Equal(
         (ErrorCodes.WrongSymbolKind, "Expected a method, but the symbol named 'Holder.Size' is the property 'Holder.Size'"),
         (ex.Code, ex.Message));
   }

   [Fact]
   public async Task FindSingleAsync_UnknownName_ReportsSymbolNotFound()
   {
      var ex = await Assert.ThrowsAsync<ToolException>(() =>
         CreateService().FindSingleAsync<INamedTypeSymbol>(new LookupByName { Name = "Nowhere" }, cancellationToken: CT));

      Assert.Equal((ErrorCodes.SymbolNotFound, "No symbol named 'Nowhere' found"), (ex.Code, ex.Message));
   }

   [Fact]
   public async Task FindSingleSourceSymbolAsync_UnknownName_ReportsSymbolNotFound()
   {
      var ex = await Assert.ThrowsAsync<ToolException>(() =>
         CreateService().FindSingleSourceSymbolAsync<IMethodSymbol>(new LookupByName { Name = "Holder.Nothing" }, CT));

      Assert.Equal((ErrorCodes.SymbolNotFound, "No symbol named 'Holder.Nothing' found"), (ex.Code, ex.Message));
   }

   /// <summary>
   /// A literal is not a symbol, so even a lookup without a kind restriction finds nothing there.
   /// </summary>
   [Fact]
   public async Task FindSingleAsync_PositionWithoutSymbol_ReportsSymbolNotFound()
   {
      var lookup = At("2; }");

      var ex = await Assert.ThrowsAsync<ToolException>(() => CreateService().FindSingleAsync<IMethodSymbol>(lookup, cancellationToken: CT));

      Assert.Equal((ErrorCodes.SymbolNotFound, $"No symbol found at {FilePath}:{lookup.Line}:{lookup.Column}"), (ex.Code, ex.Message));
   }

   [Fact]
   public async Task FindEnclosingSymbolAsync_NoEnclosingField_ReportsSymbolNotFound()
   {
      var lookup = At("return Local");

      var ex = await Assert.ThrowsAsync<ToolException>(() => CreateService().FindEnclosingSymbolAsync<IFieldSymbol>(lookup, CT));

      Assert.Equal((ErrorCodes.SymbolNotFound, $"No enclosing field found at {FilePath}:{lookup.Line}:{lookup.Column}"), (ex.Code, ex.Message));
   }

   /// <summary>
   /// Returns the position of the first occurrence of the marker in the code.
   /// </summary>
   private static LookupByPosition At(string marker)
   {
      var offset = Code.IndexOf(marker, StringComparison.Ordinal);
      Assert.True(offset >= 0, $"The code holds '{marker}'");
      var before = Code[..offset];
      var line = before.Count(c => c == '\n') + 1;
      var column = offset - (before.LastIndexOf('\n') + 1) + 1;
      return new LookupByPosition { FilePath = FilePath, Line = line, Column = column };
   }

   private static SymbolLookupService CreateService()
   {
      var workspace = new AdhocWorkspace();
      var projectId = ProjectId.CreateNewId();
      var documentId = DocumentId.CreateNewId(projectId);
      var solution = workspace.CurrentSolution
         .AddProject(ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            "Look",
            "Look",
            LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
            metadataReferences: TestHelpers.CoreReferences))
         .AddDocument(documentId, "Look.cs", SourceText.From(Code), filePath: FilePath);
      var document = solution.GetDocument(documentId) ?? throw new InvalidOperationException("The solution holds the document");

      var view = A.Fake<IWorkspace>();
      A.CallTo(() => view.Solution).Returns(solution);
      A.CallTo(() => view.EnsureSolutionLoaded()).Returns(solution);
      A.CallTo(() => view.UseAbsolutePaths).Returns(true);
      A.CallTo(() => view.FormatPath(A<string?>._)).ReturnsLazily((string? path) => path ?? "");
      A.CallTo(() => view.GetDocumentAsync(A<string>._, A<CancellationToken>._)).Returns(document);
      return new SymbolLookupService(view);
   }
}
