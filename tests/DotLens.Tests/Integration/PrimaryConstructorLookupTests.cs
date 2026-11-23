using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tests.Helpers;
using DotLens.Tools.Analysis;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Navigation;
using DotLens.Tools.Refactoring;
using DotLens.Tools.Search;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers how the tools that take a symbol lookup resolve a primary constructor: by the name form
/// <c>Type..ctor</c>, by its parameter list, and, for get_outgoing_calls, by its base arguments.
/// </summary>
public class PrimaryConstructorLookupTests
{
   /// <summary>
   /// Widget, Gauge and Entry are a class, a struct and a record with primary constructors. Aliased names its base type
   /// through a using alias, and Direct names the same base type directly.
   /// </summary>
   private const string Code = """
using AliasBase = Look.AliasedBase;

namespace Look;

public class Base { public Base(int value) { } }
public class AliasedBase { public AliasedBase(int value) { } }
public static class H { public static int Twice(int value) => value * 2; }
public interface IShape { int Area(); }
public abstract class Shape(int sides) : IShape { public abstract int Area(); public int Sides => sides; }
public class Square(int side) : Shape(4) { public override int Area() => side * side; }
public class Widget(string? name) : Base(H.Twice(name.Length)) { public string? Name => name; }
public struct Gauge(int level) { public int Level => H.Twice(level); }
public record RecordBase(int Key);
public record Entry(int Id) : RecordBase(H.Twice(Id));
public class Aliased(int y) : AliasBase(y) { }
public class Direct(int y) : AliasedBase(y) { }
public class Multi { public Multi(int value) { } public Multi(string text) { } static Multi() { } }
public class Plain { }
public static class Uses
{
   public static void Make() { _ = new Widget("a"); _ = new Gauge(2); _ = new Entry(3); _ = new Square(2); _ = new Aliased(1); _ = new Direct(1); _ = new Plain(); }
}
""";

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   /// <summary>
   /// The callees of each primary constructor, each as its containing type and name.
   /// </summary>
   private static readonly Dictionary<string, string[]> Callees = new()
   {
      ["Widget"] = ["Look.Base..ctor", "Look.H.Twice", "string.Length"],
      ["Gauge"] = [],
      ["Entry"] = ["Look.RecordBase..ctor", "Look.H.Twice"],
   };

   /// <summary>
   /// The calls of each primary constructor, each as the callee, the site's line and column, and the kind.
   /// </summary>
   private static readonly Dictionary<string, (string Callee, int Line, int Column, OutgoingCallKind Kind)[]> Calls = new()
   {
      ["Widget"] =
      [
         ("Look.Base..ctor", 11, 37, OutgoingCallKind.Explicit),
         ("Look.H.Twice", 11, 44, OutgoingCallKind.Explicit),
         ("string.Length", 11, 55, OutgoingCallKind.Explicit),
      ],
      ["Gauge"] = [],
      ["Entry"] =
      [
         ("Look.RecordBase..ctor", 14, 31, OutgoingCallKind.Explicit),
         ("Look.H.Twice", 14, 44, OutgoingCallKind.Explicit),
      ],
   };

   /// <summary>
   /// The lookups of each primary constructor by kind: its name form, the opening parenthesis of its parameter list,
   /// and the opening parenthesis of its base arguments and a token inside them.
   /// </summary>
   private static SymbolLookup Lookup(string filePath, string type, string kind) => (type, kind) switch
   {
      (_, "name") => new LookupByName { Name = $"{type}..ctor" },
      ("Widget", "parameterList") => At(filePath, 11, 20),
      ("Widget", "baseArgumentList") => At(filePath, 11, 41),
      ("Widget", "baseArgument") => At(filePath, 11, 42),
      ("Gauge", "parameterList") => At(filePath, 12, 20),
      ("Entry", "parameterList") => At(filePath, 14, 20),
      ("Entry", "baseArgumentList") => At(filePath, 14, 41),
      _ => throw new InvalidOperationException($"Unexpected lookup: {type} {kind}"),
   };

   [Theory]
   [InlineData("Widget", "name")]
   [InlineData("Widget", "parameterList")]
   [InlineData("Widget", "baseArgumentList")]
   [InlineData("Widget", "baseArgument")]
   [InlineData("Gauge", "name")]
   [InlineData("Gauge", "parameterList")]
   [InlineData("Entry", "name")]
   [InlineData("Entry", "parameterList")]
   [InlineData("Entry", "baseArgumentList")]
   public async Task GetOutgoingCalls_PrimaryConstructor_ListsTheCalleesOfOutgoingCalls(string type, string kind)
   {
      var (solution, document, view) = CreateWorkspace();

      var result = await new GetOutgoingCallsTool(view, new SymbolLookupService(view))
         .GetOutgoingCallsAsync(Lookup(document.FilePath ?? "", type, kind), cancellationToken: CT);

      var listed = (result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
         .Select(call => $"{call.Symbol.ContainingType}.{call.Symbol.Name}")
         .ToList();
      var found = (await OutgoingCalls.FindAsync(await GetPrimaryConstructorAsync(document, type), solution, CT))
         .Select(call => $"{call.Callee.ContainingType.ToDisplayString()}.{call.Callee.Name}")
         .Distinct()
         .ToList();
      Assert.Equal(".ctor", result.Data.MethodName);
      Assert.Equal(type, result.Data.ContainingType);
      Assert.Equivalent(Callees[type], listed, strict: true);
      Assert.Equivalent(found, listed, strict: true);
      Assert.Equal(Callees[type].Length, result.Data.OutgoingCallCount);
   }

   [Theory]
   [InlineData("Widget", "name", "public Widget(string? name)")]
   [InlineData("Widget", "parameterList", "public Widget(string? name)")]
   [InlineData("Gauge", "name", "public Gauge(int level)")]
   [InlineData("Gauge", "parameterList", "public Gauge(int level)")]
   [InlineData("Entry", "name", "public Entry(int Id)")]
   [InlineData("Entry", "parameterList", "public Entry(int Id)")]
   public async Task AnalyzeMethod_PrimaryConstructor_ListsTheCallsOfOutgoingCalls(string type, string kind, string signature)
   {
      var (solution, document, view) = CreateWorkspace();

      var result = await new AnalyzeMethodTool(view, new SymbolLookupService(view))
         .AnalyzeMethodAsync(Lookup(document.FilePath ?? "", type, kind), IncludeCalls.Outgoing, cancellationToken: CT);

      var listed = (result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
         .Select(call => ($"{call.Symbol.ContainingType}.{call.Symbol.Name}", call.CallSite.Line, call.CallSite.Column, call.Kind))
         .ToList();
      var found = (await OutgoingCalls.FindAsync(await GetPrimaryConstructorAsync(document, type), solution, CT))
         .Select(call => (
            $"{call.Callee.ContainingType.ToDisplayString()}.{call.Callee.Name}",
            call.Location.GetLineSpan().StartLinePosition.Line + 1,
            call.Location.GetLineSpan().StartLinePosition.Character + 1,
            call.Kind))
         .ToList();
      Assert.Equal($"Look.{type}", result.Data.TypeName);
      Assert.Equal(signature, result.Data.Signature);
      Assert.Equal(Calls[type], listed);
      Assert.Equal(found, listed);
   }

   /// <summary>
   /// An argument list stands for the member that its call calls, see <see cref="RoslynHelpers.FindSymbolAtPosition"/>.
   /// </summary>
   [Fact]
   public async Task AnalyzeMethod_PrimaryConstructorBaseArgumentList_AnalyzesTheBaseConstructor()
   {
      var (_, document, view) = CreateWorkspace();

      var result = await new AnalyzeMethodTool(view, new SymbolLookupService(view))
         .AnalyzeMethodAsync(Lookup(document.FilePath ?? "", "Widget", "baseArgumentList"), IncludeCalls.None, cancellationToken: CT);

      Assert.Equal("Look.Base", result.Data.TypeName);
      Assert.Equal("public Base(int value)", result.Data.Signature);
   }

   [Fact]
   public async Task Lookups_TypeIdentifierOfAPrimaryConstructor_ResolveTheType()
   {
      var (_, document, view) = CreateWorkspace();
      var lookup = new SymbolLookupService(view);
      var name = At(document.FilePath ?? "", 11, 14);

      var info = await new GetSymbolInfoTool(view, lookup).GetSymbolInfoAsync(name, cancellationToken: CT);
      var definition = await new GoToDefinitionTool(view, lookup).GoToDefinitionAsync(name, cancellationToken: CT);
      var outgoing = await Assert.ThrowsAsync<ToolException>(() => new GetOutgoingCallsTool(view, lookup).GetOutgoingCallsAsync(name, cancellationToken: CT));

      Assert.Equal(("class", "Widget"), (Kind(info.Data), info.Data.Name));
      Assert.Equal(("class", "Widget"), (Kind(definition.Data.Symbol), definition.Data.Symbol.Name));
      Assert.Equal(ErrorCodes.SymbolNotFound, outgoing.Code);
   }

   /// <summary>
   /// Each tool that takes any symbol or a method looks Widget's primary constructor up by its name form and by its
   /// parameter list.
   /// </summary>
   [Theory]
   [InlineData("name")]
   [InlineData("parameterList")]
   public async Task SymbolAndMethodTools_PrimaryConstructor_ResolveTheConstructor(string kind)
   {
      var (_, document, view) = CreateWorkspace();
      var lookup = new SymbolLookupService(view);
      var target = Lookup(document.FilePath ?? "", "Widget", kind);
      const string WidgetSignature = "Widget.Widget(string? name)";

      var info = (await new GetSymbolInfoTool(view, lookup).GetSymbolInfoAsync(target, cancellationToken: CT)).Data;
      var definition = (await new GoToDefinitionTool(view, lookup).GoToDefinitionAsync(target, cancellationToken: CT)).Data;
      var references = (await new FindReferencesTool(view, lookup).FindReferencesAsync(target, cancellationToken: CT)).Data;
      var callers = (await new FindCallersTool(view, lookup).FindCallersAsync(target, cancellationToken: CT)).Data;
      var impact = (await new AnalyzeChangeImpactTool(view, lookup).AnalyzeChangeImpactAsync(target, ChangeType.Delete, cancellationToken: CT)).Data;
      var methodInfo = (await new GetMethodInfoTool(view, lookup).GetMethodInfoAsync(target, CT)).Data;
      var source = (await new GetMethodSourceTool(view, lookup).GetMethodSourceAsync(target, cancellationToken: CT)).Data;
      var baseMember = (await new FindBaseMemberTool(view, lookup).FindBaseMemberAsync(target, cancellationToken: CT)).Data;
      var complexity = Assert.IsType<MethodComplexityResponse>((await new GetComplexityMetricsTool(view, lookup)
         .GetComplexityMetricsAsync(new ComplexityTargetMethod { Method = target }, cancellationToken: CT)).Data);
      var rename = (await new RenameSymbolTool(view, lookup).RenameSymbolAsync(target, "Gadget", cancellationToken: CT)).Data;
      var controlFlow = await Assert.ThrowsAsync<ToolException>(() =>
         new AnalyzeControlFlowTool(view, lookup).AnalyzeControlFlowAsync(new ControlFlowTargetByMethod { Method = target }, CT));
      var dataFlow = await Assert.ThrowsAsync<ToolException>(() =>
         new AnalyzeDataFlowTool(view, lookup).AnalyzeDataFlowAsync(new DataFlowTargetByMethod { Method = target }, CT));
      var nullChecks = await Assert.ThrowsAsync<ToolException>(() => new AddNullChecksTool(view, lookup).AddNullChecksAsync(target, cancellationToken: CT));
      var overrides = await Assert.ThrowsAsync<ToolException>(() => new FindOverridesTool(view, lookup).FindOverridesAsync(target, cancellationToken: CT));

      Assert.Equal(("constructor", WidgetSignature), (Kind(info), Signature(info)));
      Assert.Equal(("constructor", WidgetSignature), (Kind(definition.Symbol), Signature(definition.Symbol)));
      Assert.Equal(("constructor", WidgetSignature), (Kind(references.Symbol), Signature(references.Symbol)));
      Assert.Equal(("constructor", WidgetSignature), (Kind(callers.Symbol), Signature(callers.Symbol)));
      Assert.Equal([(21, 40)], (callers.Callers ?? []).Select(caller => (caller.Location.Line, caller.Location.Column)));
      Assert.Equal((".ctor", 1), (impact.SymbolName, impact.ReferenceCount));
      Assert.Equal((".ctor", "Look.Widget"), (methodInfo.MethodName, methodInfo.ContainingType));
      Assert.Equal(["public Widget(string? name)"], methodInfo.Overloads.Select(overload => overload.Signature));
      Assert.Equal((11, 14), (source.Location.StartLine, source.Location.StartColumn));
      Assert.Equal(("constructor", WidgetSignature), (Kind(baseMember.Member), Signature(baseMember.Member)));
      Assert.Equal((".ctor", "Widget"), (complexity.Name, complexity.ContainingType));
      Assert.Equal(".ctor", rename.SymbolName);
      Assert.Equal("Method has no block body or body is empty (may be expression-bodied)", controlFlow.Message);
      Assert.Equal("Method has no block body or body is empty (may be expression-bodied)", dataFlow.Message);
      Assert.Equal((ErrorCodes.NotSupported, "Unsupported syntax type: ClassDeclarationSyntax"), (nullChecks.Code, nullChecks.Message));
      Assert.Equal(ErrorCodes.SymbolNotFound, overrides.Code);
   }

   /// <summary>
   /// A primary constructor's parameter list also stands for its type, so the tools that take a type find Shape there,
   /// and none finds a type by a constructor's name form.
   /// </summary>
   [Fact]
   public async Task TypeTools_PrimaryConstructorParameterList_ResolveTheType()
   {
      var (_, document, view) = CreateWorkspace();
      var lookup = new SymbolLookupService(view);
      var shape = At(document.FilePath ?? "", 9, 28);
      var square = At(document.FilePath ?? "", 10, 20);

      var members = (await new GetTypeMembersTool(view, lookup).GetTypeMembersAsync(shape, cancellationToken: CT)).Data;
      var overview = (await new GetTypeOverviewTool(view, lookup).GetTypeOverviewAsync(shape, cancellationToken: CT)).Data;
      var hierarchy = (await new GetTypeHierarchyTool(view, lookup).GetTypeHierarchyAsync(shape, cancellationToken: CT)).Data;
      var derived = (await new GetDerivedTypesTool(view, lookup).GetDerivedTypesAsync(shape, cancellationToken: CT)).Data;
      var implementations = (await new FindImplementationsTool(view, lookup).FindImplementationsAsync(shape, cancellationToken: CT)).Data;
      var instantiation = (await new GetInstantiationOptionsTool(lookup).GetInstantiationOptionsAsync(shape, cancellationToken: CT)).Data;
      var missing = (await new GetMissingMembersTool(view, lookup).GetMissingMembersAsync(square, cancellationToken: CT)).Data;
      var implement = await Assert.ThrowsAsync<ToolException>(() => new ImplementMissingMembersTool(view, lookup).ImplementMissingMembersAsync(shape, cancellationToken: CT));

      Assert.Equal("Look.Shape", members.TypeName);
      Assert.Equal("Look.Shape", overview.FullyQualifiedName);
      Assert.Equal("Look.Shape", hierarchy.TypeName);
      Assert.Equal("Look.Shape", derived.BaseType);
      Assert.Equal(["Square"], (derived.DerivedTypes ?? []).Select(type => type.Name));
      Assert.Equal("Shape", implementations.BaseType.Name);
      Assert.Equal("Look.Shape", instantiation.TypeName);
      Assert.Equal("Square", missing.TypeName);
      Assert.Equal(["Area"], (missing.InterfaceMembers ?? []).Select(member => member.Name));
      Assert.Equal("Type 'Shape' already implements all required members", implement.Message);

      var byName = new LookupByName { Name = "Shape..ctor" };
      Assert.Equal(ErrorCodes.SymbolNotFound, (await Assert.ThrowsAsync<ToolException>(() => new GetTypeMembersTool(view, lookup).GetTypeMembersAsync(byName, cancellationToken: CT))).Code);
      Assert.Equal(ErrorCodes.SymbolNotFound, (await Assert.ThrowsAsync<ToolException>(() => new GetTypeOverviewTool(view, lookup).GetTypeOverviewAsync(byName, cancellationToken: CT))).Code);
      Assert.Equal(ErrorCodes.SymbolNotFound, (await Assert.ThrowsAsync<ToolException>(() => new GetTypeHierarchyTool(view, lookup).GetTypeHierarchyAsync(byName, cancellationToken: CT))).Code);
      Assert.Equal(ErrorCodes.SymbolNotFound, (await Assert.ThrowsAsync<ToolException>(() => new GetDerivedTypesTool(view, lookup).GetDerivedTypesAsync(byName, cancellationToken: CT))).Code);
      Assert.Equal(ErrorCodes.SymbolNotFound, (await Assert.ThrowsAsync<ToolException>(() => new FindImplementationsTool(view, lookup).FindImplementationsAsync(byName, cancellationToken: CT))).Code);
      Assert.Equal(ErrorCodes.SymbolNotFound, (await Assert.ThrowsAsync<ToolException>(() => new GetInstantiationOptionsTool(lookup).GetInstantiationOptionsAsync(byName, cancellationToken: CT))).Code);
      Assert.Equal(ErrorCodes.SymbolNotFound, (await Assert.ThrowsAsync<ToolException>(() => new GetMissingMembersTool(view, lookup).GetMissingMembersAsync(byName, cancellationToken: CT))).Code);
      Assert.Equal(ErrorCodes.SymbolNotFound, (await Assert.ThrowsAsync<ToolException>(() => new ImplementMissingMembersTool(view, lookup).ImplementMissingMembersAsync(byName, cancellationToken: CT))).Code);
   }

   /// <summary>
   /// A struct also has an implicit parameterless constructor, and a record an implicit copy constructor. Plain declares
   /// no constructor, and Multi declares two and a static one.
   /// </summary>
   [Theory]
   [InlineData("Look.Widget..ctor", null, "Look.Widget.Widget(string?)")]
   [InlineData("Widget..ctor", null, "Look.Widget.Widget(string?)")]
   [InlineData("Gauge..ctor", null, "Look.Gauge.Gauge(int)")]
   [InlineData("Gauge..ctor", new string[0], "Look.Gauge.Gauge()")]
   [InlineData("Entry..ctor", null, "Look.Entry.Entry(int)")]
   [InlineData("Entry..ctor", new[] { "Look.Entry" }, "Look.Entry.Entry(Look.Entry)")]
   [InlineData("Plain..ctor", null, "Look.Plain.Plain()")]
   [InlineData("Multi..ctor", new[] { "string" }, "Look.Multi.Multi(string)")]
   [InlineData("Multi..cctor", null, "Look.Multi.Multi()")]
   public async Task LookupByName_ConstructorNameForm_FindsTheConstructor(string name, string[]? parameterTypes, string expected)
   {
      var (_, _, view) = CreateWorkspace();

      var result = await new SymbolLookupService(view).FindSingleAsync<IMethodSymbol>(new LookupByName { Name = name, ParameterTypes = parameterTypes }, cancellationToken: CT);

      Assert.Equal(expected, result.Symbol.ToDisplayString());
      Assert.Equal(name.EndsWith("..cctor", StringComparison.Ordinal) ? MethodKind.StaticConstructor : MethodKind.Constructor, result.Symbol.MethodKind);
   }

   [Fact]
   public async Task LookupByName_ConstructorNameOfATypeWithTwoConstructors_EachListedCandidateFindsItself()
   {
      var (_, _, view) = CreateWorkspace();

      await AmbiguityRoundTrip.AssertEachListedCandidateFindsItselfAsync(
         new SymbolLookupService(view), new LookupByName { Name = "Multi..ctor" }, ["Look.Multi..ctor(int)", "Look.Multi..ctor(string)"], CT);
   }

   [Fact]
   public async Task LookupByName_ConstructorNameWithoutType_IsInvalid()
   {
      var (_, _, view) = CreateWorkspace();

      var ex = await Assert.ThrowsAsync<ToolException>(() => new SymbolLookupService(view).FindSingleAsync<IMethodSymbol>(new LookupByName { Name = "..ctor" }, cancellationToken: CT));

      Assert.Equal(ErrorCodes.InvalidParameter, ex.Code);
   }

   /// <summary>
   /// Aliased reaches AliasedBase's constructor through a using alias, which SymbolFinder.FindReferencesAsync does not
   /// report, and Direct names AliasedBase itself.
   /// </summary>
   [Fact]
   public async Task FindReferencesAndAnalyzeMethod_BaseConstructorCalledThroughAnAlias_ListEachSiteThatFindCallersListsOnce()
   {
      var (_, document, view) = CreateWorkspace();
      var lookup = new SymbolLookupService(view);
      var target = new LookupByName { Name = "AliasedBase..ctor" };

      var references = (await new FindReferencesTool(view, lookup).FindReferencesAsync(target, cancellationToken: CT)).Data;
      var analysis = (await new AnalyzeMethodTool(view, lookup).AnalyzeMethodAsync(target, IncludeCalls.Incoming, cancellationToken: CT)).Data;
      var callers = (await new FindCallersTool(view, lookup).FindCallersAsync(target, cancellationToken: CT)).Data;
      var impact = (await new AnalyzeChangeImpactTool(view, lookup).AnalyzeChangeImpactAsync(target, ChangeType.Delete, cancellationToken: CT)).Data;

      (int Line, int Column)[] expected = [(15, 31), (16, 30)];
      Assert.Equal(expected, (callers.Callers ?? []).Select(caller => (caller.Location.Line, caller.Location.Column)));
      Assert.Equivalent(expected, (references.References ?? []).Select(reference => (reference.Line, reference.Column)), strict: true);
      Assert.Equivalent(expected, (analysis.Callers ?? []).Select(caller => (caller.Line, caller.Column)), strict: true);
      Assert.Equivalent(expected, (impact.ImpactedLocations ?? []).Select(location => (location.Line, location.Column)), strict: true);
      Assert.Equal((2, 2, 2), (references.TotalReferences, analysis.CallerCount, impact.ReferenceCount));
   }

   /// <summary>
   /// Direct is left out, so AliasedBase's constructor has no use but the base call of Aliased. No code uses Multi, so
   /// its instance and static constructors run nowhere.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_ConstructorCalledOnlyFromPrimaryConstructorBaseCalls_IsNotReported()
   {
      var (_, document, view) = CreateWorkspace(withoutDirect: true);

      var result = (await new FindUnusedCodeTool(view).FindUnusedCodeAsync(symbolKindFilter: SymbolKindFilter.Constructor, cancellationToken: CT)).Data;

      Assert.Equal(["Multi.Multi(int value)", "Multi.Multi(string text)", "Multi.Multi()"], result.UnusedSymbols.Select(symbol => Signature(symbol) ?? symbol.Name));
   }

   private static (Solution Solution, Document Document, IWorkspace View) CreateWorkspace(bool withoutDirect = false)
   {
      var workspace = new AdhocWorkspace();
      var projectId = ProjectId.CreateNewId();
      var documentId = DocumentId.CreateNewId(projectId);
      var code = withoutDirect ? Code.Replace("public class Direct(int y) : AliasedBase(y) { }", "", StringComparison.Ordinal).Replace(" _ = new Direct(1);", "", StringComparison.Ordinal) : Code;
      var solution = workspace.CurrentSolution
         .AddProject(ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            "Look",
            "Look",
            LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary).WithNullableContextOptions(NullableContextOptions.Enable),
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
            metadataReferences: TestHelpers.CoreReferences))
         .AddDocument(documentId, "Look.cs", SourceText.From(code), filePath: Path.Combine(Path.GetTempPath(), "PrimaryConstructorLookup", "Look.cs"));
      var document = solution.GetDocument(documentId) ?? throw new InvalidOperationException("The solution holds the document");

      var view = A.Fake<IWorkspace>();
      A.CallTo(() => view.Solution).Returns(solution);
      A.CallTo(() => view.EnsureSolutionLoaded()).Returns(solution);
      A.CallTo(() => view.UseAbsolutePaths).Returns(true);
      A.CallTo(() => view.FormatPath(A<string?>._)).ReturnsLazily((string? path) => path ?? "");
      A.CallTo(() => view.GetDocumentAsync(A<string>._, A<CancellationToken>._)).Returns(document);
      return (solution, document, view);
   }

   private static async Task<IMethodSymbol> GetPrimaryConstructorAsync(Document document, string type)
   {
      var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
      Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
      return Assert.Single(
         compilation.GetTypeByMetadataName($"Look.{type}")?.InstanceConstructors ?? [],
         constructor => !constructor.IsImplicitlyDeclared);
   }

   private static LookupByPosition At(string filePath, int line, int column) => new() { FilePath = filePath, Line = line, Column = column };

   private static string Kind(SymbolResponse symbol) => symbol switch
   {
      ConstructorSymbolResponse => "constructor",
      ClassSymbolResponse => "class",
      _ => symbol.GetType().Name,
   };

   private static string? Signature(SymbolResponse symbol) => (symbol as ConstructorSymbolResponse)?.Signature;
}
