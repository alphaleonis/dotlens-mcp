using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Analysis;
using DotLens.Tools.Navigation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers the calls that the call graph of recursion detection links a method to, on the fixture in
/// <c>CoreTestProject/Analysis/CognitiveSpreadRecursion.cs</c>.
/// </summary>
[Collection("TestFixtures")]
public class CallGraphTests : TestFixtureTestBase
{
   private const string Fixture = "Analysis/CognitiveSpreadRecursion.cs";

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

      var callees = await GetCalledMethodsAsync(method);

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

   private async Task<List<IMethodSymbol>> GetCalledMethodsAsync(string method)
   {
      var solution = Workspace.EnsureSolutionLoaded();
      var document = solution.GetDocument(solution.GetDocumentIdsWithFilePath(GetCoreTestProjectPath(Fixture)).First())
         ?? throw new InvalidOperationException("The fixture is not in the solution");
      var model = await document.GetSemanticModelAsync(CT) ?? throw new InvalidOperationException("No semantic model");
      var root = await document.GetSyntaxRootAsync(CT) ?? throw new InvalidOperationException("No syntax root");
      var declaration = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(node => node.Identifier.Text == method);
      var body = model.GetOperation(declaration, CT) ?? throw new InvalidOperationException("No operation");
      return [.. AnalysisHelpers.GetCalledMethods(body, model, CT).OfType<IMethodSymbol>().Distinct<IMethodSymbol>(SymbolEqualityComparer.Default)];
   }
}
