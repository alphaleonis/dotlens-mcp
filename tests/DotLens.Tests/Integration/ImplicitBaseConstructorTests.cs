using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Analysis;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Navigation;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers the base constructor call that the compiler inserts in an implicitly declared constructor, in a primary
/// constructor whose base type has no argument list, and in a written constructor without an initializer: find_callers
/// and find_references list it under the base constructor, get_outgoing_calls and analyze_method list it with the kind
/// BaseConstructor, and find_unused_code counts it as a use.
/// </summary>
public class ImplicitBaseConstructorTests
{
   /// <summary>
   /// Each shape of the inserted call, on bases with a parameterless, protected, optional, params, overloaded, generic,
   /// record or metadata constructor, or both a params and an optional one, in partial and nested types and a partial
   /// constructor, and the types that make no such call: structs, a static class, explicit base and this calls, and
   /// classes that derive from object.
   /// </summary>
   private const string Shapes = """
using System;

namespace Shapes;

public class Base { public Base() { } }
public class Implicit : Base;
public class Primary(int y) : Base { public int Y => y; }
public class Written : Base { public Written() { } }
public class Expressed : Base { public Expressed() => Console.WriteLine(); }
public class Explicit : Base { public Explicit() : base() { } }
public class Chained : Base { public Chained() : this(1) { } public Chained(int value) { } }
public partial class Split : Base;
public partial class Split { }
public partial class SplitPrimary(int y);
public partial class SplitPrimary : Base { public int Y => y; }
public class WithStatic : Base { static WithStatic() { } }
public struct Value { public Value() { } }
public struct ValuePrimary(int y) { public int Y => y; }
public static class Statics { static Statics() { } }
public class ProtectedBase { protected ProtectedBase() { } }
public class FromProtected : ProtectedBase;
public class OptionalBase { public OptionalBase(int value = 1) { } }
public class FromOptional : OptionalBase;
public class Overloaded { public Overloaded() { } public Overloaded(int value = 0) { } }
public class FromOverloaded : Overloaded;
public class ParamsBase { public ParamsBase(params int[] values) { } }
public class FromParams : ParamsBase;
public class GenericBase<T> { public GenericBase() { } }
public class ClosedGeneric : GenericBase<int>;
public class OpenGeneric<T>(T value) : GenericBase<T> { public T Value => value; }
public record RecordBase { public RecordBase() { } }
public record DerivedRecord : RecordBase;
public record PositionalBase(int Key = 0);
public record FromPositional : PositionalBase;
public record PositionalFromPositional(int Other) : PositionalBase;
public class MyException : Exception;
public class WrittenException : Exception { public WrittenException() { } }
public class Plain { public Plain() { } }
public class Interfaced(int y) : IDisposable { public int Y => y; public void Dispose() { } }
public class ImplicitBase { public ImplicitBase() { } }
public class FromImplicit : ImplicitBase;
public class PrimaryBase { public PrimaryBase() { } }
public class FromPrimary(int y) : PrimaryBase { public int Y => y; }
public class WrittenBase { public WrittenBase() { } }
public class FromWritten : WrittenBase { public FromWritten() { } }
public partial class PartialWritten : Base { public partial PartialWritten(); public partial PartialWritten() { } }
public class Outer : Base { public class Inner : Base; }
public class TwoWays { public TwoWays(params int[] values) { } public TwoWays(int value = 0) { } }
public class FromTwoWays : TwoWays;
""";

   private const string Lib = """
namespace L;

public class LibBase { public LibBase() { } }
""";

   private const string App = """
namespace A;

public class LibDerived : L.LibBase;
""";

   /// <summary>
   /// The base constructor calls of <see cref="Shapes"/>, each as the calling constructor, the base constructor, the
   /// site's line and column, and the kind.
   /// </summary>
   private static readonly (string Caller, string Callee, int Line, int Column, OutgoingCallKind Kind)[] BaseCalls =
   [
      ("Implicit.Implicit()", "Base.Base()", 6, 14, OutgoingCallKind.BaseConstructor),
      ("Primary.Primary(int)", "Base.Base()", 7, 14, OutgoingCallKind.BaseConstructor),
      ("Written.Written()", "Base.Base()", 8, 38, OutgoingCallKind.BaseConstructor),
      ("Expressed.Expressed()", "Base.Base()", 9, 40, OutgoingCallKind.BaseConstructor),
      ("Explicit.Explicit()", "Base.Base()", 10, 52, OutgoingCallKind.Explicit),
      ("Chained.Chained(int)", "Base.Base()", 11, 69, OutgoingCallKind.BaseConstructor),
      ("Split.Split()", "Base.Base()", 12, 22, OutgoingCallKind.BaseConstructor),
      ("SplitPrimary.SplitPrimary(int)", "Base.Base()", 14, 22, OutgoingCallKind.BaseConstructor),
      ("WithStatic.WithStatic()", "Base.Base()", 16, 14, OutgoingCallKind.BaseConstructor),
      ("FromProtected.FromProtected()", "ProtectedBase.ProtectedBase()", 21, 14, OutgoingCallKind.BaseConstructor),
      ("FromOptional.FromOptional()", "OptionalBase.OptionalBase(int)", 23, 14, OutgoingCallKind.BaseConstructor),
      ("FromOverloaded.FromOverloaded()", "Overloaded.Overloaded()", 25, 14, OutgoingCallKind.BaseConstructor),
      ("FromParams.FromParams()", "ParamsBase.ParamsBase(params int[])", 27, 14, OutgoingCallKind.BaseConstructor),
      ("ClosedGeneric.ClosedGeneric()", "GenericBase<T>.GenericBase()", 29, 14, OutgoingCallKind.BaseConstructor),
      ("OpenGeneric<T>.OpenGeneric(T)", "GenericBase<T>.GenericBase()", 30, 14, OutgoingCallKind.BaseConstructor),
      ("DerivedRecord.DerivedRecord()", "RecordBase.RecordBase()", 32, 15, OutgoingCallKind.BaseConstructor),
      ("FromPositional.FromPositional()", "PositionalBase.PositionalBase(int)", 34, 15, OutgoingCallKind.BaseConstructor),
      ("PositionalFromPositional.PositionalFromPositional(int)", "PositionalBase.PositionalBase(int)", 35, 15, OutgoingCallKind.BaseConstructor),
      ("MyException.MyException()", "System.Exception.Exception()", 36, 14, OutgoingCallKind.BaseConstructor),
      ("WrittenException.WrittenException()", "System.Exception.Exception()", 37, 52, OutgoingCallKind.BaseConstructor),
      ("FromImplicit.FromImplicit()", "ImplicitBase.ImplicitBase()", 41, 14, OutgoingCallKind.BaseConstructor),
      ("FromPrimary.FromPrimary(int)", "PrimaryBase.PrimaryBase()", 43, 14, OutgoingCallKind.BaseConstructor),
      ("FromWritten.FromWritten()", "WrittenBase.WrittenBase()", 45, 49, OutgoingCallKind.BaseConstructor),
      ("PartialWritten.PartialWritten()", "Base.Base()", 46, 94, OutgoingCallKind.BaseConstructor),
      ("Outer.Outer()", "Base.Base()", 47, 14, OutgoingCallKind.BaseConstructor),
      ("Outer.Inner.Inner()", "Base.Base()", 47, 42, OutgoingCallKind.BaseConstructor),
      ("FromTwoWays.FromTwoWays()", "TwoWays.TwoWays(int)", 49, 14, OutgoingCallKind.BaseConstructor),
   ];

   /// <summary>
   /// The other calls of the constructors of <see cref="Shapes"/>, written as <see cref="BaseCalls"/> are.
   /// </summary>
   private static readonly (string Caller, string Callee, int Line, int Column, OutgoingCallKind Kind)[] OtherCalls =
   [
      ("Expressed.Expressed()", "System.Console.WriteLine()", 9, 63, OutgoingCallKind.Explicit),
      ("Chained.Chained()", "Chained.Chained(int)", 11, 50, OutgoingCallKind.Explicit),
   ];

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   [Theory]
   [InlineData("Implicit")]
   [InlineData("Primary")]
   [InlineData("Written")]
   public async Task FindCallersFindReferencesAndOutgoingCalls_ImplicitBaseConstructorCallOfEachShape_ListTheDerivedConstructorAtItsSite(string shape)
   {
      var (baseType, derived, caller, line, column) = shape switch
      {
         "Implicit" => ("ImplicitBase", "FromImplicit", "FromImplicit()", 41, 14),
         "Primary" => ("PrimaryBase", "FromPrimary", "FromPrimary(int y)", 43, 14),
         "Written" => ("WrittenBase", "FromWritten", "FromWritten()", 45, 49),
         _ => throw new InvalidOperationException($"Unexpected shape: {shape}"),
      };
      using var workspace = new AdhocWorkspace();
      var (_, view) = CreateWorkspace(workspace);
      var lookup = new SymbolLookupService(view);
      var baseConstructor = new LookupByName { Name = $"{baseType}..ctor" };
      var derivedConstructor = new LookupByName { Name = $"{derived}..ctor" };

      var callers = (await new FindCallersTool(view, lookup).FindCallersAsync(baseConstructor, cancellationToken: CT)).Data;
      var references = (await new FindReferencesTool(view, lookup).FindReferencesAsync(baseConstructor, cancellationToken: CT)).Data;
      var outgoing = (await new GetOutgoingCallsTool(view, lookup).GetOutgoingCallsAsync(derivedConstructor, cancellationToken: CT)).Data;
      var analysis = (await new AnalyzeMethodTool(view, lookup).AnalyzeMethodAsync(derivedConstructor, IncludeCalls.Outgoing, cancellationToken: CT)).Data;

      Assert.Equal(
         [($"{derived}.{caller}", line, column)],
         (callers.Callers ?? []).Select(site => (Signature(site.CallingSymbol), site.Location.Line, site.Location.Column)));
      Assert.Equal(1, callers.TotalCallers);
      Assert.Equal([(line, column, ReferenceKind.Call)], (references.References ?? []).Select(reference => (reference.Line, reference.Column, reference.Kind)));
      Assert.Equal(1, references.TotalReferences);
      Assert.Equal(
         [($"{baseType}.{baseType}()", (IReadOnlyList<OutgoingCallKind>)[OutgoingCallKind.BaseConstructor], (string?)null)],
         (outgoing.OutgoingCalls ?? []).Select(callee => (Signature(callee.Symbol), callee.CallKinds, Signature(callee.Through))));
      Assert.Equal(1, outgoing.OutgoingCallCount);
      Assert.Equal(
         [($"{baseType}.{baseType}()", line, column, OutgoingCallKind.BaseConstructor)],
         (analysis.OutgoingCalls ?? []).Select(call => (Signature(call.Symbol), call.CallSite.Line, call.CallSite.Column, call.Kind)));
      Assert.Equal(1, analysis.OutgoingCallCount);
   }

   /// <summary>
   /// Every instance and static constructor of the project is listed, the implicitly declared ones included.
   /// </summary>
   [Fact]
   public async Task OutgoingCalls_EachConstructorWithAnImplicitBaseConstructorCall_ListsTheCallWithTheKindBaseConstructor()
   {
      using var workspace = new AdhocWorkspace();
      var (solution, _) = CreateWorkspace(workspace);
      var compilation = await GetCompilationAsync(solution, "Shapes");

      var listed = new List<(string Caller, string Callee, int Line, int Column, OutgoingCallKind Kind)>();
      var constructors = GetConstructors(compilation);
      Assert.Equal(54, constructors.Count);
      foreach (var constructor in constructors)
      {
         listed.AddRange((await OutgoingCalls.FindAsync(constructor, solution, CT))
            .Select(call => (Describe(constructor), Describe(call.Callee), Line(call.Location), Column(call.Location), call.Kind)));
      }

      Assert.Equivalent(BaseCalls.Concat(OtherCalls), listed, strict: true);
   }

   /// <summary>
   /// Each searched constructor is a base constructor of <see cref="Shapes"/>, Overloaded(int) and TwoWays(params int[])
   /// included, which the inserted call does not bind to, and object(), whose implicit calls no tool lists.
   /// </summary>
   [Fact]
   public async Task FindCallersAndFindReferences_BaseConstructorCalledImplicitly_ListEachImplicitBaseConstructorCallOnce()
   {
      using var workspace = new AdhocWorkspace();
      var (solution, _) = CreateWorkspace(workspace);
      var compilation = await GetCompilationAsync(solution, "Shapes");
      INamedTypeSymbol Type(string name) => compilation.GetTypeByMetadataName(name) ?? throw new InvalidOperationException($"The project declares {name}");
      var searched = new[] { "Base", "ProtectedBase", "OptionalBase", "Overloaded", "ParamsBase", "GenericBase`1", "RecordBase", "PositionalBase", "ImplicitBase", "PrimaryBase", "WrittenBase", "TwoWays" }
         .SelectMany(name => Type($"Shapes.{name}").InstanceConstructors.Where(constructor => !constructor.IsImplicitlyDeclared))
         .Concat(Type("System.Exception").InstanceConstructors.Where(constructor => constructor.Parameters.IsEmpty))
         .Concat(Type("System.Object").InstanceConstructors)
         .ToList();
      Assert.Equal(16, searched.Count);

      var callers = new List<(string Caller, string Callee, int Line, int Column)>();
      var references = new List<(string Callee, int Line, int Column)>();
      foreach (var callee in searched)
      {
         foreach (var caller in await ReferenceSearch.FindCallersAsync(callee, solution, CT))
         {
            var callingSymbol = caller.CallingSymbol ?? throw new InvalidOperationException("Each call is in a constructor");
            callers.AddRange(caller.Locations.Select(location => (Describe(callingSymbol), Describe(callee), Line(location), Column(location))));
         }

         references.AddRange((await ReferenceSearch.FindReferencesAsync(callee, solution, CT))
            .Select(reference => (Describe(callee), Line(reference.Location), Column(reference.Location))));
      }

      Assert.Equivalent(BaseCalls.Select(call => (call.Caller, call.Callee, call.Line, call.Column)), callers, strict: true);
      Assert.Equal(
         BaseCalls.Select(call => (call.Callee, call.Line, call.Column)).Order(),
         references.Where(reference => reference.Callee != "object.Object()").Order());
   }

   /// <summary>
   /// LibDerived in App derives from LibBase in Lib, and Linked compiles App's file a second time, so the call has one
   /// site that two projects compile.
   /// </summary>
   [Fact]
   public async Task FindCallersFindReferencesAndOutgoingCalls_ImplicitBaseConstructorCallFromAnotherProject_ListTheSiteOnce()
   {
      using var workspace = new AdhocWorkspace();
      var (solution, _) = CreateWorkspace(workspace);
      var baseConstructor = Assert.Single((await GetCompilationAsync(solution, "Lib")).GetTypeByMetadataName("L.LibBase")?.InstanceConstructors ?? []);
      var derived = Assert.Single((await GetCompilationAsync(solution, "App")).GetTypeByMetadataName("A.LibDerived")?.InstanceConstructors ?? []);

      var callers = (await ReferenceSearch.FindCallersAsync(baseConstructor, solution, CT))
         .SelectMany(caller => caller.Locations.Select(location => (caller.CallingSymbol?.ToDisplayString(), Path.GetFileName(location.SourceTree?.FilePath), Line(location), Column(location))));
      var references = (await ReferenceSearch.FindReferencesAsync(baseConstructor, solution, CT))
         .Select(reference => (Path.GetFileName(reference.Location.SourceTree?.FilePath), Line(reference.Location), Column(reference.Location)));
      var listed = (await OutgoingCalls.FindAsync(derived, solution, CT))
         .Select(call => (call.Callee.ToDisplayString(), Line(call.Location), Column(call.Location), call.Kind));

      Assert.Equal([((string?)"A.LibDerived.LibDerived()", (string?)"App.cs", 3, 14)], callers);
      Assert.Equal([((string?)"App.cs", 3, 14)], references);
      Assert.Equal([("L.LibBase.LibBase()", 3, 14, OutgoingCallKind.BaseConstructor)], listed);
   }

   /// <summary>
   /// Each class of the chain is in the batch, so its written-out constructor must stay callable from the next class.
   /// Y is abstract, so its implicit constructor is protected.
   /// </summary>
   [Fact]
   public async Task FindImplicitBaseCalls_ChainOfImplicitBaseConstructorCallsInOneBatch_BindsEachCall()
   {
      var code = """
         public class B0 { public B0() { } }
         public class X : B0;
         public abstract class Y : X;
         public class Z : Y;
         """;
      using var workspace = new AdhocWorkspace();
      var (solution, _) = AddProject(workspace.CurrentSolution, "Chain", [("Chain.cs", code)]);
      var compilation = await GetCompilationAsync(solution, "Chain");
      var declarations = (await compilation.SyntaxTrees.Single().GetRootAsync(CT)).DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>().ToList();

      var calls = ImplicitCalls.FindImplicitBaseCalls(compilation, declarations, CT)
         .Select(found => (found.Declaration.Identifier.Text, found.Call.Call.TargetMethod.ToDisplayString(), Line(found.Call.Site.GetLocation()), Column(found.Call.Site.GetLocation())));

      Assert.Equal([("X", "B0.B0()", 2, 14), ("Y", "X.X()", 3, 23), ("Z", "Y.Y()", 4, 14)], calls);
   }

   /// <summary>
   /// Each project's Program declares top-level statements in its first file, which make calls of their own. Only
   /// Partial's Program names a base class, in a second file.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ImplicitBaseConstructorCallOfATopLevelProgram_ListOnlyThatCall()
   {
      var statements = """
         System.Func<int> f = () => 1;
         f();
         """;
      var partial = """
         public class TopBase { public TopBase() { } }
         public partial class Program : TopBase;
         """;
      using var workspace = new AdhocWorkspace();
      var (solution, _) = AddProject(workspace.CurrentSolution, "Plain", [("Main.cs", statements)], outputKind: OutputKind.ConsoleApplication);
      (solution, _) = AddProject(solution, "Partial", [("Main.cs", statements), ("Program.cs", partial)], outputKind: OutputKind.ConsoleApplication);
      var plain = Assert.Single((await GetCompilationAsync(solution, "Plain")).GetTypeByMetadataName("Program")?.InstanceConstructors ?? []);
      var partialCompilation = await GetCompilationAsync(solution, "Partial");
      var derived = Assert.Single(partialCompilation.GetTypeByMetadataName("Program")?.InstanceConstructors ?? []);
      var baseConstructor = Assert.Single(partialCompilation.GetTypeByMetadataName("TopBase")?.InstanceConstructors ?? []);

      var plainCalls = await OutgoingCalls.FindAsync(plain, solution, CT);
      var derivedCalls = (await OutgoingCalls.FindAsync(derived, solution, CT))
         .Select(call => (call.Callee.ToDisplayString(), Path.GetFileName(call.Location.SourceTree?.FilePath), Line(call.Location), Column(call.Location), call.Kind));
      var callers = (await ReferenceSearch.FindCallersAsync(baseConstructor, solution, CT))
         .SelectMany(caller => caller.Locations.Select(location => (caller.CallingSymbol?.ToDisplayString(), Path.GetFileName(location.SourceTree?.FilePath), Line(location), Column(location))));

      Assert.Empty(plainCalls);
      Assert.Equal([("TopBase.TopBase()", (string?)"Program.cs", 2, 22, OutgoingCallKind.BaseConstructor)], derivedCalls);
      Assert.Equal([((string?)"Program.Program()", (string?)"Program.cs", 2, 22)], callers);
   }

   /// <summary>
   /// ImplicitOnly, PrimaryOnly and WrittenOnly each have a constructor that only a derived constructor calls, without
   /// naming it. No code calls Never's constructor.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_ImplicitBaseConstructorCallIsTheOnlyUse_ReportsOnlyTheUnusedConstructor()
   {
      var code = """
         namespace Unused;

         public class ImplicitOnly { public ImplicitOnly() { } }
         public class FromImplicitOnly : ImplicitOnly;
         public class PrimaryOnly { public PrimaryOnly() { } }
         public class FromPrimaryOnly(int y) : PrimaryOnly { public int Y => y; }
         public class WrittenOnly { public WrittenOnly() { } }
         public class FromWrittenOnly : WrittenOnly { public FromWrittenOnly() { } }
         public class Never { public Never(int value) { } }
         public static class Uses
         {
            public static void Make() { _ = new FromImplicitOnly(); _ = new FromPrimaryOnly(1); _ = new FromWrittenOnly(); }
         }
         """;
      using var workspace = new AdhocWorkspace();
      var (solution, _) = AddProject(workspace.CurrentSolution, "Unused", [("Unused.cs", code)]);

      var result = (await new FindUnusedCodeTool(FakeWorkspace(solution)).FindUnusedCodeAsync(symbolKindFilter: SymbolKindFilter.Constructor, cancellationToken: CT)).Data;

      Assert.Equal(["Never.Never(int value)"], result.UnusedSymbols.Select(Signature));
   }

   private static (Solution Solution, IWorkspace View) CreateWorkspace(AdhocWorkspace workspace)
   {
      var (solution, _) = AddProject(workspace.CurrentSolution, "Shapes", [("Shapes.cs", Shapes)]);
      (solution, var libId) = AddProject(solution, "Lib", [("Lib.cs", Lib)]);
      (solution, _) = AddProject(solution, "App", [("App.cs", App)], [libId]);
      (solution, _) = AddProject(solution, "Linked", [("App.cs", App)], [libId]);
      return (solution, FakeWorkspace(solution));
   }

   private static (Solution Solution, ProjectId Project) AddProject(
      Solution solution, string name, (string File, string Code)[] files, ProjectId[]? references = null, OutputKind outputKind = OutputKind.DynamicallyLinkedLibrary)
   {
      var projectId = ProjectId.CreateNewId();
      solution = solution.AddProject(ProjectInfo.Create(
         projectId,
         VersionStamp.Create(),
         name,
         name,
         LanguageNames.CSharp,
         compilationOptions: new CSharpCompilationOptions(outputKind),
         parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
         metadataReferences: TestHelpers.CoreReferences,
         projectReferences: (references ?? []).Select(reference => new ProjectReference(reference))));
      foreach (var (fileName, code) in files)
         solution = solution.AddDocument(DocumentId.CreateNewId(projectId), fileName, SourceText.From(code), filePath: Path.Combine(Path.GetTempPath(), "ImplicitBaseConstructor", fileName));

      return (solution, projectId);
   }

   private static IWorkspace FakeWorkspace(Solution solution)
   {
      var view = A.Fake<IWorkspace>();
      A.CallTo(() => view.Solution).Returns(solution);
      A.CallTo(() => view.EnsureSolutionLoaded()).Returns(solution);
      A.CallTo(() => view.UseAbsolutePaths).Returns(true);
      A.CallTo(() => view.FormatPath(A<string?>._)).ReturnsLazily((string? path) => path ?? "");
      return view;
   }

   private static async Task<Compilation> GetCompilationAsync(Solution solution, string projectName)
   {
      var project = solution.Projects.Single(project => project.Name == projectName);
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException($"{projectName} compiles");
      Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
      return compilation;
   }

   private static List<IMethodSymbol> GetConstructors(Compilation compilation) =>
      [.. compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type, CT)
         .OfType<INamedTypeSymbol>()
         .SelectMany(type => type.InstanceConstructors.Concat(type.StaticConstructors))];

   private static string Describe(ISymbol symbol) => symbol.ToDisplayString().Replace("Shapes.", "", StringComparison.Ordinal);

   private static string? Signature(SymbolResponse? symbol) => symbol switch
   {
      null => null,
      ConstructorSymbolResponse { Signature: { } signature } => signature,
      _ => $"{symbol.ContainingType}.{symbol.Name}",
   };

   private static int Line(Location location) => location.GetLineSpan().StartLinePosition.Line + 1;

   private static int Column(Location location) => location.GetLineSpan().StartLinePosition.Character + 1;
}
