using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Analysis;
using DotLens.Tools.Navigation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers the calls that the call graph of recursion detection links a method to, on the fixtures in
/// <c>CoreTestProject/Analysis/CognitiveSpreadRecursion.cs</c> and <c>CognitiveUsingPatternRecursion.cs</c>.
/// </summary>
[Collection("TestFixtures")]
public class CallGraphTests : TestFixtureTestBase
{
   private const string Fixture = "Analysis/CognitiveSpreadRecursion.cs";
   private const string CompilerInsertedCallsFixture = "Analysis/CognitiveUsingPatternRecursion.cs";

   public CallGraphTests(TestFixturesCollectionFixture fixture) : base(fixture) { }

   /// <summary>
   /// Each method only spreads a value, so it calls only what the spread calls.
   /// </summary>
   [Theory]
   [InlineData("ConvertDegrees")]
   [InlineData("ConvertPairs")]
   public async Task GetCalledMethods_Spread_LinksToTheMembersThatFindCallersListsAtTheSpread(string method)
   {
      const string conversion = "CoreTestProject.Analysis.CognitiveSpreadDegrees.implicit operator CoreTestProject.Analysis.CognitiveSpreadDegrees(int)";
      (string[] Callees, int Line, int Column) expected = method switch
      {
         "ConvertDegrees" =>
         (
            [
               "CoreTestProject.Analysis.CognitiveSpreadCounted.Count.get",
               "CoreTestProject.Analysis.CognitiveSpreadCounted.GetEnumerator()",
               "CoreTestProject.Analysis.CognitiveSpreadCounted.Enumerator.Current.get",
               "CoreTestProject.Analysis.CognitiveSpreadCounted.Enumerator.MoveNext()",
               "CoreTestProject.Analysis.CognitiveSpreadCounted.Enumerator.Dispose()",
               conversion,
            ],
            90,
            11
         ),
         "ConvertPairs" => ([conversion], 93, 11),
         _ => throw new InvalidOperationException($"Unexpected method: {method}"),
      };

      var callees = await GetCalledMethodsAsync(Fixture, method, inSolutionOnly: false);

      Assert.Equivalent(expected.Callees, callees.Select(callee => callee.ToDisplayString()), strict: true);
      var tool = new FindCallersTool(Workspace, new SymbolLookupService(Workspace));
      foreach (var callee in callees)
      {
         var declaration = DeclarationName(callee).GetLocation().GetLineSpan();
         var lookup = new LookupByPosition
         {
            FilePath = GetCoreTestProjectPath(Fixture),
            Line = declaration.StartLinePosition.Line + 1,
            Column = declaration.StartLinePosition.Character + 1,
         };

         var result = await tool.FindCallersAsync(lookup, maxResults: 100, cancellationToken: CT);

         var callers = result.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers");
         (string, int, int)[] expectedCallers = callee.ToDisplayString() == conversion
            ? [("ConvertDegrees", 90, 11), ("ConvertPairs", 93, 11)]
            : [(method, expected.Line, expected.Column)];
         Assert.Equivalent(
            expectedCallers,
            callers.Select(caller => (caller.CallingSymbol?.Name ?? "(top-level statements)", caller.Location.Line, caller.Location.Column)),
            strict: true);
         Assert.Equal(expectedCallers.Length, result.Data.TotalCallers);
      }
   }

   /// <summary>
   /// Each method holds one construct that calls members the compiler inserts, besides the constructor it creates a
   /// value with. A using on a type parameter whose constraints name no class links to nothing, and a using on a base
   /// class links to the base class's Dispose, not to the derived class's override.
   /// </summary>
   [Theory]
   [InlineData("ReleaseStatement")]
   [InlineData("ReleaseDeclaration")]
   [InlineData("ReleaseRefStruct")]
   [InlineData("ReleaseNullable")]
   [InlineData("ReleaseConstrained")]
   [InlineData("ReleaseUnconstrained")]
   [InlineData("ReleaseInterfaceAsync")]
   [InlineData("ReleasePatternAsync")]
   [InlineData("DrainDisposing")]
   [InlineData("DrainFlagsAsync")]
   [InlineData("MatchHead")]
   [InlineData("CompareTuples")]
   [InlineData("ContrastTuples")]
   [InlineData("FillCollection")]
   [InlineData("GatherParams")]
   [InlineData("MergeSpread")]
   [InlineData("PinValue")]
   [InlineData("RunBuilt")]
   [InlineData("FillQueue")]
   public async Task GetCalledMethods_CompilerInsertedCalls_LinksToTheInSolutionCallees(string method)
   {
      string[] expected = method switch
      {
         "ReleaseStatement" =>
         [
            "CoreTestProject.Analysis.CognitiveUsingStatementResource.CognitiveUsingStatementResource()",
            "CoreTestProject.Analysis.CognitiveUsingStatementResource.Dispose()",
         ],
         "ReleaseDeclaration" =>
         [
            "CoreTestProject.Analysis.CognitiveUsingDeclarationResource.CognitiveUsingDeclarationResource()",
            "CoreTestProject.Analysis.CognitiveUsingDeclarationResource.System.IDisposable.Dispose()",
         ],
         "ReleaseRefStruct" =>
         [
            "CoreTestProject.Analysis.CognitiveRefStructResource.Dispose()",
         ],
         "ReleaseNullable" =>
         [
            "CoreTestProject.Analysis.CognitiveStructResource.Dispose()",
         ],
         "ReleaseConstrained" =>
         [
            "CoreTestProject.Analysis.CognitiveDisposableBase.Dispose()",
         ],
         "ReleaseUnconstrained" => [],
         "ReleaseInterfaceAsync" =>
         [
            "CoreTestProject.Analysis.CognitiveAsyncDisposableResource.DisposeAsync()",
         ],
         "ReleasePatternAsync" =>
         [
            "CoreTestProject.Analysis.CognitiveAsyncPatternResource.DisposeAsync()",
            "CoreTestProject.Analysis.CognitiveDisposal.GetAwaiter()",
            "CoreTestProject.Analysis.CognitiveDisposal.Awaiter.IsCompleted.get",
            "CoreTestProject.Analysis.CognitiveDisposal.Awaiter.GetResult()",
         ],
         "DrainDisposing" =>
         [
            "CoreTestProject.Analysis.CognitiveDisposingSource.CognitiveDisposingSource()",
            "CoreTestProject.Analysis.CognitiveDisposingSource.GetEnumerator()",
            "CoreTestProject.Analysis.CognitiveDisposingSource.Enumerator.MoveNext()",
            "CoreTestProject.Analysis.CognitiveDisposingSource.Enumerator.Current.get",
            "CoreTestProject.Analysis.CognitiveDisposingSource.Enumerator.Dispose()",
         ],
         "DrainFlagsAsync" =>
         [
            "CoreTestProject.Analysis.CognitiveFlagSource.CognitiveFlagSource()",
            "CoreTestProject.Analysis.CognitiveFlagSource.GetAsyncEnumerator()",
            "CoreTestProject.Analysis.CognitiveFlagSource.Enumerator.MoveNextAsync()",
            "CoreTestProject.Analysis.CognitiveFlagSource.Enumerator.Current.get",
            "CoreTestProject.Analysis.CognitiveFlagSource.Enumerator.DisposeAsync()",
            "CoreTestProject.Analysis.CognitiveMoveNextFlag.GetAwaiter()",
            "CoreTestProject.Analysis.CognitiveMoveNextFlag.Awaiter.IsCompleted.get",
            "CoreTestProject.Analysis.CognitiveMoveNextFlag.Awaiter.GetResult()",
         ],
         "MatchHead" =>
         [
            "CoreTestProject.Analysis.CognitiveSliceable.Length.get",
            "CoreTestProject.Analysis.CognitiveSliceable.this[int].get",
            "CoreTestProject.Analysis.CognitiveSliceable.Slice(int, int)",
         ],
         "CompareTuples" =>
         [
            "CoreTestProject.Analysis.CognitiveTupleElement.operator ==(CoreTestProject.Analysis.CognitiveTupleElement, CoreTestProject.Analysis.CognitiveTupleElement)",
         ],
         "ContrastTuples" =>
         [
            "CoreTestProject.Analysis.CognitiveTupleElement.operator !=(CoreTestProject.Analysis.CognitiveTupleElement, CoreTestProject.Analysis.CognitiveTupleElement)",
         ],
         "FillCollection" =>
         [
            "CoreTestProject.Analysis.CognitiveAddedCollection.CognitiveAddedCollection()",
            "CoreTestProject.Analysis.CognitiveAddedCollection.Add(int)",
         ],
         "GatherParams" =>
         [
            "CoreTestProject.Analysis.CognitiveParamsCollection.TakeParams(params CoreTestProject.Analysis.CognitiveParamsCollection)",
            "CoreTestProject.Analysis.CognitiveParamsCollection.CognitiveParamsCollection()",
            "CoreTestProject.Analysis.CognitiveParamsCollection.Add(int)",
         ],
         "MergeSpread" =>
         [
            "CoreTestProject.Analysis.CognitiveSpreadCollection.CognitiveSpreadCollection()",
            "CoreTestProject.Analysis.CognitiveSpreadCollection.Add(int)",
         ],
         "PinValue" =>
         [
            "CoreTestProject.Analysis.CognitivePinnable.GetPinnableReference()",
         ],
         "RunBuilt" =>
         [
            "CoreTestProject.Analysis.CognitiveTaskBuilder.Create()",
            "CoreTestProject.Analysis.CognitiveTaskBuilder.Task.get",
            "CoreTestProject.Analysis.CognitiveTaskBuilder.Start<TStateMachine>(ref TStateMachine)",
            "CoreTestProject.Analysis.CognitiveTaskBuilder.SetResult()",
            "CoreTestProject.Analysis.CognitiveTaskBuilder.SetException(System.Exception)",
            "CoreTestProject.Analysis.CognitiveTaskBuilder.SetStateMachine(System.Runtime.CompilerServices.IAsyncStateMachine)",
            "CoreTestProject.Analysis.CognitiveTaskBuilder.AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter, ref TStateMachine)",
         ],
         "FillQueue" =>
         [
            "CoreTestProject.Analysis.CognitiveQueuedItem.CognitiveQueuedItem()",
            "CoreTestProject.Analysis.CognitiveQueuedItemExtensions.Add(System.Collections.Generic.Queue<CoreTestProject.Analysis.CognitiveQueuedItem>, CoreTestProject.Analysis.CognitiveQueuedItem)",
         ],
         _ => throw new InvalidOperationException($"Unexpected method: {method}"),
      };

      var callees = await GetCalledMethodsAsync(CompilerInsertedCallsFixture, method, inSolutionOnly: true);

      Assert.Equivalent(expected, callees.Select(callee => callee.ToDisplayString()), strict: true);
   }

   /// <summary>
   /// The compilation declares no extension Add, so the Add calls of a collection type from a reference cannot be in it.
   /// </summary>
   [Theory]
   [InlineData("FillSource")]
   [InlineData("FillLibrary")]
   public void GetCalledMethods_CollectionAdd_WithoutAnExtensionAdd_LinksTheAddsDeclaredInSource(string method)
   {
      string[] expected = method switch
      {
         "FillSource" => ["Coll.Coll()", "Coll.Add(int)"],
         "FillLibrary" => ["Item.Item()"],
         _ => throw new InvalidOperationException($"Unexpected method: {method}"),
      };

      var callees = GetInSolutionCalledMethods(CreateCompilation(CollectionCode), method);

      Assert.Equivalent(expected, callees, strict: true);
   }

   /// <summary>
   /// Each compilation declares one Add, as an extension method or as an extension block member, which lets a collection
   /// type from a reference call an Add in the compilation.
   /// </summary>
   [Theory]
   [InlineData("FillQueue")]
   [InlineData("FillArrayQueue")]
   public void GetCalledMethods_CollectionAdd_WithAnExtensionAdd_LinksTheExtensionAddOfALibraryCollection(string method)
   {
      (string Code, string[] Callees) expected = method switch
      {
         "FillQueue" => (ExtensionMethodAddCode, ["Item.Item()", "ItemExtensions.Add(System.Collections.Generic.Queue<Item>, Item)"]),
         "FillArrayQueue" => (ExtensionBlockAddCode, ["Item.Item()", "ItemExtensions.extension(System.Collections.Generic.Queue<Item[]>).Add(Item[])"]),
         _ => throw new InvalidOperationException($"Unexpected method: {method}"),
      };

      var callees = GetInSolutionCalledMethods(CreateCompilation(CollectionCode + expected.Code), method);

      Assert.Equivalent(expected.Callees, callees, strict: true);
   }

   /// <summary>
   /// Each method holds a using in code with errors, which the call graph and cognitive complexity read like any other.
   /// </summary>
   [Theory]
   [InlineData("Use", new[] { "Resource.Dispose()", "Resource.Resource()" }, 1)]
   [InlineData("Dispose", new[] { "Resource.Use()" }, 1)]
   [InlineData("MissingType", new string[0], 0)]
   [InlineData("NotDisposable", new string[0], 0)]
   [InlineData("MissingExpression", new string[0], 0)]
   [InlineData("AwaitUsingInSyncMethod", new[] { "Resource.Resource()" }, 0)]
   [InlineData("DynamicResource", new string[0], 0)]
   public void GetCalledMethods_UsingInCodeWithErrors_LinksWhatBinds(string method, string[] expected, int cognitive)
   {
      var compilation = CreateCompilation(UsingsWithErrorsCode, allowErrors: true);

      var callees = GetInSolutionCalledMethods(compilation, method);

      Assert.Equivalent(expected, callees, strict: true);
      var (declaration, model) = FindMethod(compilation, method);
      Assert.Equal(cognitive, AnalysisHelpers.CalculateCognitiveComplexity(declaration, model, CT));
   }

   /// <summary>
   /// A call in a lambda belongs to the declaration around the lambda, which for a base argument is the primary
   /// constructor, so the cycle through the using's Dispose closes.
   /// </summary>
   [Fact]
   public void GetCalledMethods_UsingInALambdaOfAPrimaryConstructorBaseArgument_BelongsToThePrimaryConstructor()
   {
      var compilation = CreateCompilation(PrimaryConstructorUsingCode);
      var tree = compilation.SyntaxTrees.Single();
      var model = compilation.GetSemanticModel(tree);
      var declaration = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single(type => type.Identifier.Text == "Derived");
      var body = model.GetOperation(declaration, CT) ?? throw new InvalidOperationException("No operation");

      var callees = AnalysisHelpers.GetCalledMethods(body, model, CT)
         .OfType<IMethodSymbol>()
         .Select(callee => callee.ToDisplayString())
         .Distinct();

      Assert.Equivalent(new[] { "Base.Base(System.Action)", "Resource.Dispose()", "Resource.Resource()" }, callees, strict: true);
      Assert.Equal(1, AnalysisHelpers.CalculateCognitiveComplexity(declaration, model, CT));
   }

   private const string CollectionCode = """
      using System.Collections;
      using System.Collections.Generic;

      public sealed class Item;

      public sealed class Coll : IEnumerable<int>
      {
         public void Add(int value) { }
         public IEnumerator<int> GetEnumerator() => throw new System.NotImplementedException();
         IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
      }

      public static class Fills
      {
         public static Coll FillSource() => [1];
         public static List<Item> FillLibrary() => [new Item()];
      }

      """;

   private const string ExtensionMethodAddCode = """
      public static class ItemExtensions
      {
         public static void Add(this Queue<Item> queue, Item item) { }
      }

      public static class ExtensionFills
      {
         public static Queue<Item> FillQueue() => [new Item()];
      }
      """;

   private const string ExtensionBlockAddCode = """
      public static class ItemExtensions
      {
         extension(Queue<Item[]> queue)
         {
            public void Add(Item[] items) { }
         }
      }

      public static class ExtensionFills
      {
         public static Queue<Item[]> FillArrayQueue() => [[new Item()]];
      }
      """;

   private const string UsingsWithErrorsCode = """
      using System;

      public class Resource : IDisposable
      {
         public void Dispose() => Use();

         public static void Use()
         {
            using (var resource = new Resource()) { int missingSemicolon = 1 }
         }
      }

      public static class Broken
      {
         public static void MissingType()
         {
            using (var resource = new Missing()) { }
         }

         public static void NotDisposable()
         {
            using (var value = new object()) { }
         }

         public static void MissingExpression()
         {
            using var resource = ;
         }

         public static void AwaitUsingInSyncMethod()
         {
            await using (var resource = new Resource()) { }
         }

         public static void DynamicResource(dynamic resource)
         {
            using (resource) { }
         }
      }
      """;

   private const string PrimaryConstructorUsingCode = """
      using System;

      public class Base(Action action);

      public class Derived(int value) : Base(() => { using var resource = new Resource(); });

      public class Resource : IDisposable
      {
         public void Dispose() => _ = new Derived(0);
      }
      """;

   private static CSharpCompilation CreateCompilation(string code, bool allowErrors = false)
   {
      var tree = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.Latest));
      var compilation = CSharpCompilation.Create(
         "CallGraph", [tree], TestHelpers.CoreReferences, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
      var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);
      if (allowErrors)
         Assert.NotEmpty(errors);
      else
         Assert.Empty(errors);
      return compilation;
   }

   private (MethodDeclarationSyntax Declaration, SemanticModel Model) FindMethod(Compilation compilation, string method)
   {
      var tree = compilation.SyntaxTrees.Single();
      var declaration = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(node => node.Identifier.Text == method);
      return (declaration, compilation.GetSemanticModel(tree));
   }

   private List<string> GetInSolutionCalledMethods(Compilation compilation, string method)
   {
      var (declaration, model) = FindMethod(compilation, method);
      var body = model.GetOperation(declaration, CT) ?? throw new InvalidOperationException("No operation");
      return
      [
         .. AnalysisHelpers.GetCalledMethods(body, model, CT)
            .OfType<IMethodSymbol>()
            .Where(callee => SymbolEqualityComparer.Default.Equals(callee.ContainingAssembly, compilation.Assembly))
            .Select(callee => callee.ToDisplayString())
            .Distinct(),
      ];
   }

   /// <summary>
   /// Returns the token that find_callers looks the method up by: the name of the method or the property, or the operator
   /// keyword of a conversion, whose name would be its type's.
   /// </summary>
   private static SyntaxToken DeclarationName(IMethodSymbol method) =>
      (method.AssociatedSymbol ?? method).DeclaringSyntaxReferences[0].GetSyntax() switch
      {
         MethodDeclarationSyntax declaration => declaration.Identifier,
         PropertyDeclarationSyntax declaration => declaration.Identifier,
         ConversionOperatorDeclarationSyntax declaration => declaration.OperatorKeyword,
         var declaration => throw new InvalidOperationException($"Unexpected declaration: {declaration.Kind()}"),
      };

   private async Task<List<IMethodSymbol>> GetCalledMethodsAsync(string fixture, string method, bool inSolutionOnly)
   {
      var solution = Workspace.EnsureSolutionLoaded();
      var document = solution.GetDocument(solution.GetDocumentIdsWithFilePath(GetCoreTestProjectPath(fixture)).First())
         ?? throw new InvalidOperationException("The fixture is not in the solution");
      var model = await document.GetSemanticModelAsync(CT) ?? throw new InvalidOperationException("No semantic model");
      var root = await document.GetSyntaxRootAsync(CT) ?? throw new InvalidOperationException("No syntax root");
      var declaration = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(node => node.Identifier.Text == method);
      var body = model.GetOperation(declaration, CT) ?? throw new InvalidOperationException("No operation");
      return
      [
         .. AnalysisHelpers.GetCalledMethods(body, model, CT)
            .OfType<IMethodSymbol>()
            .Where(callee => !inSolutionOnly || SymbolEqualityComparer.Default.Equals(callee.ContainingAssembly, model.Compilation.Assembly))
            .Distinct<IMethodSymbol>(SymbolEqualityComparer.Default),
      ];
   }
}
