using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Navigation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Xunit;

namespace DotLens.Tests.Navigation;

/// <summary>
/// Covers find_references against Roslyn's own reference search: for every method, constructor, property, indexer,
/// event and accessor of the fixtures, find_references lists the sites that SymbolFinder.FindReferencesAsync lists,
/// minus the references of members related only by hiding or linked only through a member from metadata, plus the calls
/// that the compiler inserts and the written sites that Roslyn misses. A using on a resource typed as an interface
/// refers to IDisposable.Dispose.
/// </summary>
[Collection("TestFixtures")]
public class RoslynReferenceParityTests : TestFixtureTestBase
{
   private const string CallerFixture = "Calls/RoslynCallerParity.cs";
   private const string ReferenceFixture = "References/RoslynReferenceParity.cs";

   private FindReferencesTool _tool = null!;

   public RoslynReferenceParityTests(TestFixturesCollectionFixture fixture) : base(fixture) { }

   public override ValueTask InitializeAsync()
   {
      _tool = new FindReferencesTool(Workspace, new SymbolLookupService(Workspace));
      return ValueTask.CompletedTask;
   }

   /// <summary>
   /// A reference that find_references lists for a searched member: the fixture file, line and column, with the member
   /// named as Roslyn displays it without the fixture's namespace.
   /// </summary>
   private sealed record Site(string Searched, string File, int Line, int Column);

   /// <summary>
   /// The members related to the searched member only by hiding, by searched member: Roslyn's search reaches them, but
   /// renaming the searched member leaves them alone.
   /// </summary>
   private static readonly Dictionary<string, string[]> HidingOnlyMembers = new()
   {
      ["RcpCaptionBase.Caption()"] = ["RcpCaptionDerived.Caption()", "RcpCaptionLeaf.Caption()"],
      ["RcpTitleBase.Title()"] = ["IRcpTitle.Title()", "RcpTitled.Title()", "RcpTitledLeaf.Title()"],
   };

   /// <summary>
   /// The members linked to the searched member only through a member from metadata, IDisposable.Dispose or
   /// object.ToString, by searched member.
   /// </summary>
   private static readonly Dictionary<string, string[]> LinkedThroughMetadata = new()
   {
      ["RcpResource.Dispose()"] = ["RrpPoolBase.Dispose()", "RrpHandle.Dispose()"],
      ["RrpPoolBase.Dispose()"] = ["RcpResource.Dispose()", "RrpHandle.Dispose()"],
      ["RrpHandle.Dispose()"] = ["RcpResource.Dispose()", "RrpPoolBase.Dispose()"],
      ["RrpLabel.ToString()"] = ["RrpNote.ToString()", "RrpTag.ToString()"],
      ["RrpTag.ToString()"] = ["RrpLabel.ToString()", "RrpNote.ToString()"],
   };

   /// <summary>
   /// The positional patterns of RcpPair and IRcpPair, which bind to one of the two Deconstruct methods.
   /// </summary>
   private static readonly (string File, int Line, int Column)[] PositionalPatterns =
   [
      (CallerFixture, 285, 22),
      (CallerFixture, 285, 45),
      (CallerFixture, 290, 7),
      (CallerFixture, 402, 83),
      (CallerFixture, 404, 89),
      (CallerFixture, 406, 79),
      (CallerFixture, 425, 22),
      (CallerFixture, 435, 26),
   ];

   /// <summary>
   /// The two spreads, each of which calls GetEnumerator, MoveNext and Current.
   /// </summary>
   private static readonly (string File, int Line, int Column)[] Spreads = [(CallerFixture, 303, 71), (CallerFixture, 303, 81)];

   private static readonly (string File, int Line, int Column)[] Await = [(CallerFixture, 324, 14)];

   /// <summary>
   /// The loops and the using on a type parameter that dispose through IDisposable.Dispose, which each Dispose of the
   /// fixtures implements directly or through a derived class.
   /// </summary>
   private static readonly (string File, int Line, int Column)[] DisposeThroughInterface =
   [
      (CallerFixture, 312, 7),
      (CallerFixture, 314, 7),
      (CallerFixture, 343, 7),
      (ReferenceFixture, 271, 7),
   ];

   /// <summary>
   /// The calls that the compiler inserts and that Roslyn's reference search does not list, by searched member: the
   /// positional patterns, the Add calls of the collection expression, the spreads, the await's IsCompleted, GetResult
   /// and OnCompleted, the Dispose calls through IDisposable, an implicit conversion, and the base constructor call of
   /// RcpParrot's implicitly declared constructor.
   /// </summary>
   private static readonly Dictionary<string, (string File, int Line, int Column)[]> InsertedCalls = new()
   {
      ["IRcpPair.Deconstruct(out int, out int)"] = PositionalPatterns,
      ["RcpPair.Deconstruct(out int, out int)"] = PositionalPatterns,
      ["RrpExtensions.Deconstruct(RrpMeter, out int, out int)"] = [(ReferenceFixture, 263, 22), (ReferenceFixture, 273, 103)],
      ["IRcpAdder.Add(int)"] = [(CallerFixture, 297, 21), (CallerFixture, 297, 24)],
      ["RcpBag.Add(int)"] = [(CallerFixture, 297, 21), (CallerFixture, 297, 24)],
      ["IRcpItems.GetEnumerator()"] = Spreads,
      ["RcpItems.GetEnumerator()"] = Spreads,
      ["RcpCursor.MoveNext()"] = Spreads,
      ["RcpCursor.Current"] = Spreads,
      ["RcpCursor.Current.get"] = Spreads,
      ["IRcpAwaiter.IsCompleted"] = Await,
      ["IRcpAwaiter.IsCompleted.get"] = Await,
      ["RcpAwaiter.IsCompleted"] = Await,
      ["RcpAwaiter.IsCompleted.get"] = Await,
      ["IRcpAwaiter.GetResult()"] = Await,
      ["RcpAwaiter.GetResult()"] = Await,
      ["RcpAwaiter.OnCompleted(System.Action)"] = Await,
      ["RcpResource.Dispose()"] = DisposeThroughInterface,
      ["RrpPoolBase.Dispose()"] = DisposeThroughInterface,
      ["RrpHandle.Dispose()"] = DisposeThroughInterface,
      ["RrpAmount.implicit operator int(RrpAmount)"] = [(ReferenceFixture, 252, 19)],
      ["RcpBird.RcpBird()"] = [(CallerFixture, 54, 21)],
   };

   /// <summary>
   /// The using statements on a resource typed as an interface, by searched member. Each binds to IDisposable.Dispose,
   /// see ImplicitCalls.BindDispose, but Roslyn's reference search lists it under the class of the resource's value, a
   /// member linked to the searched member only through IDisposable.Dispose.
   /// </summary>
   private static readonly Dictionary<string, (string File, int Line, int Column)[]> InterfaceTypedUsings = new()
   {
      ["RrpPoolBase.Dispose()"] = [(CallerFixture, 333, 7)],
      ["RrpHandle.Dispose()"] = [(CallerFixture, 333, 7)],
   };

   private static readonly (string File, int Line, int Column)[] NullConditionalGridSet = [(CallerFixture, 444, 12)];

   private static readonly (string File, int Line, int Column)[] NullConditionalSensorGet = [(ReferenceFixture, 273, 30)];

   /// <summary>
   /// The written sites that Roslyn's reference search does not list, by searched member: an indexer after the <c>?</c>
   /// of a null-conditional access that is assigned or accessed further, and the += and -= of an event, which run its
   /// add and remove accessors.
   /// </summary>
   private static readonly Dictionary<string, (string File, int Line, int Column)[]> SitesRoslynMisses = new()
   {
      ["IRcpGrid.this[int]"] = NullConditionalGridSet,
      ["IRcpGrid.this[int].get"] = NullConditionalGridSet,
      ["IRcpGrid.this[int].set"] = NullConditionalGridSet,
      ["RcpGrid.this[int]"] = NullConditionalGridSet,
      ["RcpGrid.this[int].get"] = NullConditionalGridSet,
      ["RcpGrid.this[int].set"] = NullConditionalGridSet,
      ["IRrpSensor.this[string]"] = NullConditionalSensorGet,
      ["IRrpSensor.this[string].get"] = NullConditionalSensorGet,
      ["RrpSensor.this[string]"] = NullConditionalSensorGet,
      ["RrpSensor.this[string].get"] = NullConditionalSensorGet,
      ["RrpProbe.IRrpSensor.this[string]"] = NullConditionalSensorGet,
      ["RrpProbe.IRrpSensor.this[string].get"] = NullConditionalSensorGet,
      ["RcpCounter.Changed.add"] = [(CallerFixture, 261, 15)],
      ["RcpCounter.Changed.remove"] = [(CallerFixture, 262, 15)],

      // The search on the explicit event reaches RrpSensor.Tripped through IRrpSensor.Tripped.
      ["RrpProbe.IRrpSensor.Tripped.add"] = [(ReferenceFixture, 205, 14), (ReferenceFixture, 209, 16)],
      ["RrpProbe.IRrpSensor.Tripped.remove"] = [(ReferenceFixture, 206, 14)],
      ["RrpShadowSensor.Tripped.add"] = [(ReferenceFixture, 224, 14)],
      ["RrpShadowSensor.Tripped.remove"] = [(ReferenceFixture, 225, 14)],
   };

   [Fact]
   public async Task FindReferences_EachMemberOfTheFixtures_ListsRoslynsReferencesWithTheInsertedCallsAndWithoutHidingOrMetadataLinkedMembers()
   {
      var solution = Workspace.EnsureSolutionLoaded();
      var fixtures = new Dictionary<string, string>
      {
         [GetCoreTestProjectPath(CallerFixture)] = CallerFixture,
         [GetCoreTestProjectPath(ReferenceFixture)] = ReferenceFixture,
      };

      var members = new List<ISymbol>();
      foreach (var path in fixtures.Keys)
      {
         var document = solution.GetDocument(Assert.Single(solution.GetDocumentIdsWithFilePath(path))) ?? throw new InvalidOperationException("The fixture is in the solution");
         var model = await document.GetSemanticModelAsync(CT) ?? throw new InvalidOperationException("The fixture compiles");
         var root = await document.GetSyntaxRootAsync(CT) ?? throw new InvalidOperationException("The fixture parses");

         // An expression-bodied property declares its get accessor without a syntax node of the accessor's own.
         members.AddRange(root.DescendantNodes()
            .Select(node => model.GetDeclaredSymbol(node, CT))
            .SelectMany(IEnumerable<ISymbol?> (symbol) => symbol switch
            {
               IMethodSymbol method => [method],
               IPropertySymbol property => [property, property.GetMethod, property.SetMethod],
               IEventSymbol @event => [@event, @event.AddMethod, @event.RemoveMethod],
               _ => [],
            })
            .OfType<ISymbol>()
            .Where(member => !member.IsImplicitlyDeclared)
            .Distinct(SymbolEqualityComparer.Default));
      }

      Assert.NotEmpty(members);
      Assert.Equal(215, members.Count);
      var descriptions = members.Select(Describe).ToList();
      Assert.Equal(descriptions.Count, descriptions.Distinct().Count());

      var expected = new List<Site>();
      var actual = new List<Site>();
      foreach (var member in members)
      {
         var searched = Describe(member);
         var roslynReferences = await FindRoslynReferencesAsync(member, solution, fixtures, CT);
         string[] unrenamed = [.. HidingOnlyMembers.GetValueOrDefault(searched) ?? [], .. LinkedThroughMetadata.GetValueOrDefault(searched) ?? []];
         var added = (InsertedCalls.GetValueOrDefault(searched) ?? [])
            .Concat(SitesRoslynMisses.GetValueOrDefault(searched) ?? [])
            .Select(site => new Site(searched, site.File, site.Line, site.Column))
            .ToList();

         Assert.All(unrenamed, definition => Assert.Contains(roslynReferences, reference => reference.Definition == definition));
         var rebound = (InterfaceTypedUsings.GetValueOrDefault(searched) ?? []).Select(site => new Site(searched, site.File, site.Line, site.Column)).ToList();

         Assert.All(added, site => Assert.DoesNotContain(roslynReferences, reference => reference.Site == site));
         Assert.All(rebound, site => Assert.Contains(roslynReferences, reference => reference.Site == site));
         Assert.All(rebound, site => Assert.DoesNotContain(roslynReferences, reference => reference.Site == site && !unrenamed.Contains(reference.Definition)));
         expected.AddRange(roslynReferences.Where(reference => !unrenamed.Contains(reference.Definition)).Select(reference => reference.Site));
         expected.AddRange(added);
         expected.AddRange(rebound);

         var result = await _tool.FindReferencesAsync(GetLookup(member), maxResults: 10_000, verbosity: ToolResultVerbosity.Full, cancellationToken: CT);
         var references = result.Data.References ?? throw new InvalidOperationException("Full verbosity lists references");
         Assert.Equal(member.ToDisplayString(), result.Data.Symbol.FullyQualifiedName);
         Assert.Equal(references.Count, result.Data.TotalReferences);

         // Roslyn's search covers the fixtures alone, so the references elsewhere in the project, as of IDisposable.Dispose, are left out.
         actual.AddRange(references
            .Where(reference => fixtures.ContainsKey(GetAbsolutePath(reference.FilePath)))
            .Select(reference => new Site(searched, fixtures[GetAbsolutePath(reference.FilePath)], reference.Line, reference.Column)));
      }

      Assert.All(
         HidingOnlyMembers.Keys.Concat(LinkedThroughMetadata.Keys).Concat(InsertedCalls.Keys).Concat(SitesRoslynMisses.Keys).Concat(InterfaceTypedUsings.Keys),
         searched => Assert.Contains(searched, descriptions));
      var missing = expected.Except(actual).ToList();
      var extra = actual.Except(expected).ToList();
      Assert.True(missing.Count == 0 && extra.Count == 0, $"Missing:\n{string.Join("\n", missing)}\nExtra:\n{string.Join("\n", extra)}");
      Assert.Equal(Order(expected), Order(actual));
   }

   /// <summary>
   /// Returns the references in the fixtures that Roslyn's reference search lists for <paramref name="member"/>, each
   /// with the definition it is listed under, once for each pair of site and definition.
   /// </summary>
   private static async Task<List<(Site Site, string Definition)>> FindRoslynReferencesAsync(
      ISymbol member, Solution solution, Dictionary<string, string> fixtures, CancellationToken cancellationToken)
   {
      var searched = Describe(member);
      var references = new List<(Site Site, string Definition)>();
      foreach (var referenced in await SymbolFinder.FindReferencesAsync(member, solution, cancellationToken))
      {
         foreach (var location in referenced.Locations)
         {
            if (location.Location.SourceTree?.FilePath is not { } path || !fixtures.TryGetValue(path, out var file))
               continue;

            var position = location.Location.GetLineSpan().StartLinePosition;
            references.Add((new Site(searched, file, position.Line + 1, position.Character + 1), Describe(referenced.Definition)));
         }
      }

      return [.. references.Distinct()];
   }

   /// <summary>
   /// Returns the lookup of <paramref name="member"/> at its declaration, or by name for an accessor that an expression
   /// body declares, as such an accessor has no position of its own.
   /// </summary>
   /// <remarks>
   /// A conversion operator is looked up at its <c>operator</c> keyword, as its location is the type it converts to.
   /// </remarks>
   private SymbolLookup GetLookup(ISymbol member)
   {
      var declaration = member.DeclaringSyntaxReferences[0].GetSyntax(CT);
      if (declaration is ArrowExpressionClauseSyntax)
         return new LookupByName { Name = $"{member.ContainingType.Name}.{member.Name}", Project = "CoreTestProject" };

      var position = declaration is ConversionOperatorDeclarationSyntax conversion
         ? conversion.OperatorKeyword.GetLocation().GetLineSpan()
         : member.Locations[0].GetLineSpan();
      return new LookupByPosition { FilePath = position.Path, Line = position.StartLinePosition.Line + 1, Column = position.StartLinePosition.Character + 1 };
   }

   private static List<Site> Order(IEnumerable<Site> sites) =>
      [.. sites.OrderBy(site => site.Searched, StringComparer.Ordinal).ThenBy(site => site.File, StringComparer.Ordinal).ThenBy(site => site.Line).ThenBy(site => site.Column)];

   private static string Describe(ISymbol symbol) => symbol.ToDisplayString()
      .Replace("CoreTestProject.CallerParity.", "", StringComparison.Ordinal)
      .Replace("CoreTestProject.ReferenceParity.", "", StringComparison.Ordinal);
}
