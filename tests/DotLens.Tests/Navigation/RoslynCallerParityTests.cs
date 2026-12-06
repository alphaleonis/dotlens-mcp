using System.Collections.Immutable;
using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Navigation;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Xunit;

namespace DotLens.Tests.Navigation;

/// <summary>
/// Covers find_callers against Roslyn's own caller search: for every method and accessor of the fixture, find_callers
/// lists the sites that SymbolFinder.FindCallersAsync lists, plus the calls that the compiler inserts and the written
/// calls that Roslyn misses, minus the calls through <c>base</c> that bind to another member and the calls on members
/// related only by hiding. A using on a resource typed as an interface goes through IDisposable.Dispose.
/// </summary>
[Collection("TestFixtures")]
public class RoslynCallerParityTests : TestFixtureTestBase
{
   private const string Fixture = "Calls/RoslynCallerParity.cs";

   private FindCallersTool _tool = null!;

   public RoslynCallerParityTests(TestFixturesCollectionFixture fixture) : base(fixture) { }

   public override ValueTask InitializeAsync()
   {
      _tool = new FindCallersTool(Workspace, new SymbolLookupService(Workspace));
      return ValueTask.CompletedTask;
   }

   /// <summary>
   /// A call site that find_callers lists for a searched member: the calling member, the line and column, and the
   /// member the call goes through, each member named as Roslyn displays it without the fixture's namespace.
   /// </summary>
   private sealed record Site(string Searched, string? Caller, int Line, int Column, string? Through);

   private const string IsCompleted = "IRcpAwaiter.IsCompleted.get";
   private const string GetResult = "IRcpAwaiter.GetResult()";
   private const string InterfaceDeconstruct = "IRcpPair.Deconstruct(out int, out int)";
   private const string Deconstruct = "RcpPair.Deconstruct(out int, out int)";
   private const string Dispose = "System.IDisposable.Dispose()";
   private const string Loops = "RcpCalls.Loops(IRcpItems, RcpItems, RcpBag, System.Collections.Generic.IEnumerable<int>)";
   private const string Counters = "RcpCalls.Counters(RcpCounter, RcpLoggingCounter, System.Action)";

   /// <summary>
   /// The positional patterns of the fixture, each as its calling member, line and column, and whether it binds to
   /// IRcpPair.Deconstruct. The others bind to RcpPair.Deconstruct.
   /// </summary>
   private static readonly (string Caller, int Line, int Column, bool BindsToInterface)[] PositionalPatterns =
   [
      ("RcpCalls.PairPatterns(IRcpPair, RcpPair)", 285, 22, true),
      ("RcpCalls.PairPatterns(IRcpPair, RcpPair)", 285, 45, false),
      ("RcpCalls.PairSwitch(IRcpPair)", 290, 7, true),
      ("RcpMoreCalls.PairInitializer", 402, 83, false),
      ("RcpMoreCalls.PairProperty", 404, 89, false),
      ("RcpMoreCalls.PairGetter", 406, 79, false),
      ("RcpMoreCalls.PairLambda()", 425, 22, true),
      ("Matches(IRcpPair)", 435, 26, true),
   ];

   /// <summary>
   /// The calls that the compiler inserts and that Roslyn's caller search does not list, by searched member: the
   /// positional patterns, the Add calls of the collection expression, the spreads, the await's IsCompleted, GetResult
   /// and OnCompleted, the Dispose calls of foreach loops over IEnumerable and of a using on a type parameter, and the
   /// base constructor call of RcpParrot's implicitly declared constructor.
   /// </summary>
   private static readonly Dictionary<string, (string Caller, int Line, int Column, string? Through)[]> InsertedCalls = new()
   {
      [InterfaceDeconstruct] = [.. PositionalPatterns.Select(pattern => (pattern.Caller, pattern.Line, pattern.Column, pattern.BindsToInterface ? null : Deconstruct))],
      [Deconstruct] = [.. PositionalPatterns.Select(pattern => (pattern.Caller, pattern.Line, pattern.Column, pattern.BindsToInterface ? InterfaceDeconstruct : null))],
      ["IRcpAdder.Add(int)"] =
      [
         ("RcpCalls.Collect(IRcpAdder)", 297, 21, "RcpBag.Add(int)"),
         ("RcpCalls.Collect(IRcpAdder)", 297, 24, "RcpBag.Add(int)"),
      ],
      ["RcpBag.Add(int)"] =
      [
         ("RcpCalls.Collect(IRcpAdder)", 297, 21, null),
         ("RcpCalls.Collect(IRcpAdder)", 297, 24, null),
      ],
      ["IRcpItems.GetEnumerator()"] =
      [
         ("RcpCalls.Spread(IRcpItems, RcpItems)", 303, 71, null),
         ("RcpCalls.Spread(IRcpItems, RcpItems)", 303, 81, "RcpItems.GetEnumerator()"),
      ],
      ["RcpItems.GetEnumerator()"] =
      [
         ("RcpCalls.Spread(IRcpItems, RcpItems)", 303, 71, "IRcpItems.GetEnumerator()"),
         ("RcpCalls.Spread(IRcpItems, RcpItems)", 303, 81, null),
      ],
      ["RcpCursor.MoveNext()"] =
      [
         ("RcpCalls.Spread(IRcpItems, RcpItems)", 303, 71, null),
         ("RcpCalls.Spread(IRcpItems, RcpItems)", 303, 81, null),
      ],
      ["RcpCursor.Current.get"] =
      [
         ("RcpCalls.Spread(IRcpItems, RcpItems)", 303, 71, null),
         ("RcpCalls.Spread(IRcpItems, RcpItems)", 303, 81, null),
      ],
      [IsCompleted] = [("RcpCalls.Await(RcpAwaitable)", 324, 14, null)],
      ["RcpAwaiter.IsCompleted.get"] = [("RcpCalls.Await(RcpAwaitable)", 324, 14, IsCompleted)],
      [GetResult] = [("RcpCalls.Await(RcpAwaitable)", 324, 14, null)],
      ["RcpAwaiter.GetResult()"] = [("RcpCalls.Await(RcpAwaitable)", 324, 14, GetResult)],
      ["RcpAwaiter.OnCompleted(System.Action)"] =
      [
         ("RcpCalls.Await(RcpAwaitable)", 324, 14, "System.Runtime.CompilerServices.INotifyCompletion.OnCompleted(System.Action)"),
      ],
      ["RcpBird.RcpBird()"] = [("RcpParrot.RcpParrot()", 54, 21, null)],
      ["RcpResource.Dispose()"] =
      [
         (Loops, 312, 7, Dispose),
         (Loops, 314, 7, Dispose),
         ("RcpCalls.Release<T>(T)", 343, 7, Dispose),
      ],
   };

   /// <summary>
   /// The written calls that Roslyn's caller search does not list, by searched member: an indexer set in a
   /// null-conditional assignment, and the += and -= of an event, which run its add and remove accessors.
   /// </summary>
   private static readonly Dictionary<string, (string Caller, int Line, int Column, string? Through)[]> CallsRoslynMisses = new()
   {
      ["IRcpGrid.this[int].set"] = [("RcpMoreCalls.Grids(IRcpGrid, RcpGrid)", 444, 12, null)],
      ["RcpGrid.this[int].set"] = [("RcpMoreCalls.Grids(IRcpGrid, RcpGrid)", 444, 12, "IRcpGrid.this[int].set")],
      ["RcpCounter.Changed.add"] = [(Counters, 261, 15, null)],
      ["RcpCounter.Changed.remove"] = [(Counters, 262, 15, null)],
   };

   /// <summary>
   /// The calls through <c>base</c> that Roslyn's caller search lists for a member other than the one they name, by
   /// searched member.
   /// </summary>
   private static readonly Dictionary<string, (int Line, int Column)[]> BaseCalls = new()
   {
      ["RcpAnimal.Sound()"] = [(56, 54)],
      ["RcpParrot.Sound()"] = [(56, 54)],
      ["RcpAnimal.Legs()"] = [(58, 39)],
      ["RcpParrot.Legs()"] = [(58, 39)],
      ["RcpBird.Describe()"] = [(51, 46)],
      ["RcpLoggingCounter.Count.get"] = [(123, 44)],
      ["RcpLoggingCounter.Count.set"] = [(123, 63)],
   };

   /// <summary>
   /// The calls on members related to the searched member only by hiding that Roslyn's caller search lists, by searched
   /// member.
   /// </summary>
   private static readonly Dictionary<string, (int Line, int Column)[]> HidingCalls = new()
   {
      ["RcpCaptionBase.Caption()"] = [(409, 39), (409, 56)],
      ["RcpTitleBase.Title()"] = [(412, 50), (412, 65)],
   };

   /// <summary>
   /// The using statements on a resource typed as an interface, by searched member. Roslyn's caller search lists each
   /// as a direct call of the class of the resource's value, but the call binds to IDisposable.Dispose, see
   /// ImplicitCalls.BindDispose.
   /// </summary>
   private static readonly Dictionary<string, (string Caller, int Line, int Column, string Through)[]> InterfaceTypedUsings = new()
   {
      ["RcpResource.Dispose()"] = [("RcpCalls.Usings(RcpResource)", 333, 7, Dispose)],
   };

   /// <summary>
   /// The calling members that find_callers names as the member that declares the code, by the name Roslyn gives: the
   /// property whose initializer holds the call, where Roslyn names the backing field.
   /// </summary>
   private static readonly Dictionary<string, string> DeclaringMembers = new()
   {
      ["RcpMoreCalls.PairProperty.field"] = "RcpMoreCalls.PairProperty",
   };

   [Fact]
   public async Task FindCallers_EachMethodAndAccessorOfTheFixture_ListsRoslynsCallersWithTheInsertedCallsAndWithoutBaseAndHidingCalls()
   {
      var solution = Workspace.EnsureSolutionLoaded();
      var fixturePath = GetCoreTestProjectPath(Fixture);
      var document = solution.GetDocument(Assert.Single(solution.GetDocumentIdsWithFilePath(fixturePath))) ?? throw new InvalidOperationException("The fixture is in the solution");
      var model = await document.GetSemanticModelAsync(CT) ?? throw new InvalidOperationException("The fixture compiles");
      var root = await document.GetSyntaxRootAsync(CT) ?? throw new InvalidOperationException("The fixture parses");

      // An expression-bodied property declares its get accessor without a syntax node of the accessor's own.
      var members = root.DescendantNodes()
         .Select(node => model.GetDeclaredSymbol(node, CT))
         .SelectMany(IEnumerable<IMethodSymbol?> (symbol) => symbol switch
         {
            IMethodSymbol method => [method],
            IPropertySymbol property => [property.GetMethod, property.SetMethod],
            IEventSymbol @event => [@event.AddMethod, @event.RemoveMethod],
            _ => [],
         })
         .OfType<IMethodSymbol>()
         .Where(method => !method.IsImplicitlyDeclared)
         .Distinct<IMethodSymbol>(SymbolEqualityComparer.Default)
         .ToList();

      Assert.NotEmpty(members);
      Assert.Equal(107, members.Count);
      var expected = new List<Site>();
      var actual = new List<Site>();
      var renamedCallers = new HashSet<string>();
      foreach (var member in members)
      {
         var searched = Describe(member);
         var roslynSites = await FindRoslynSitesAsync(member, solution, document, renamedCallers, CT);
         var rebound = InterfaceTypedUsings.GetValueOrDefault(searched) ?? [];
         (int Line, int Column)[] removed =
         [
            .. BaseCalls.GetValueOrDefault(searched) ?? [],
            .. HidingCalls.GetValueOrDefault(searched) ?? [],
            .. rebound.Select(call => (call.Line, call.Column)),
         ];
         var added = (InsertedCalls.GetValueOrDefault(searched) ?? [])
            .Concat(CallsRoslynMisses.GetValueOrDefault(searched) ?? [])
            .Select(call => new Site(searched, call.Caller, call.Line, call.Column, call.Through))
            .ToList();

         Assert.All(removed, site => Assert.Contains(roslynSites, roslynSite => (roslynSite.Line, roslynSite.Column) == site));
         Assert.All(rebound, call => Assert.Contains(new Site(searched, call.Caller, call.Line, call.Column, Through: null), roslynSites));
         Assert.All(added, site => Assert.DoesNotContain(roslynSites, roslynSite => (roslynSite.Line, roslynSite.Column) == (site.Line, site.Column)));
         expected.AddRange(roslynSites.Where(site => !removed.Contains((site.Line, site.Column))));
         expected.AddRange(added);
         expected.AddRange(rebound.Select(call => new Site(searched, call.Caller, call.Line, call.Column, call.Through)));

         var position = member.Locations[0].GetLineSpan().StartLinePosition;
         SymbolLookup lookup = member.DeclaringSyntaxReferences[0].GetSyntax(CT) is ArrowExpressionClauseSyntax
            ? new LookupByName { Name = $"{member.ContainingType.Name}.{member.Name}", Project = "CoreTestProject" }
            : new LookupByPosition { FilePath = fixturePath, Line = position.Line + 1, Column = position.Character + 1 };
         var result = await _tool.FindCallersAsync(lookup, maxResults: 1000, verbosity: ToolResultVerbosity.Full, cancellationToken: CT);
         var callers = result.Data.Callers ?? throw new InvalidOperationException("Full verbosity lists callers");
         Assert.Equal(member.ToDisplayString(), result.Data.Symbol.FullyQualifiedName);
         Assert.Equal(callers.Count, result.Data.TotalCallers);

         // Roslyn's search covers the fixture alone, so the calls elsewhere in the project, as of IDisposable.Dispose, are left out.
         actual.AddRange(callers
            .Where(caller => GetAbsolutePath(caller.Location.FilePath) == fixturePath)
            .Select(caller => new Site(searched, Describe(caller.CallingSymbol), caller.Location.Line, caller.Location.Column, Describe(caller.Through))));
      }

      Assert.Equivalent(DeclaringMembers.Keys, renamedCallers, strict: true);
      Assert.All(InsertedCalls.Keys.Concat(CallsRoslynMisses.Keys).Concat(BaseCalls.Keys).Concat(HidingCalls.Keys).Concat(InterfaceTypedUsings.Keys), searched => Assert.Contains(searched, members.Select(member => Describe(member))));
      var missing = expected.Except(actual).ToList();
      var extra = actual.Except(expected).ToList();
      Assert.True(missing.Count == 0 && extra.Count == 0, $"Missing:\n{string.Join("\n", missing)}\nExtra:\n{string.Join("\n", extra)}");
      Assert.Equal(Order(expected), Order(actual));
   }

   /// <summary>
   /// Returns the sites in the fixture that Roslyn's caller search lists for <paramref name="member"/>, each with the
   /// member it calls when the call is not direct.
   /// </summary>
   private static async Task<List<Site>> FindRoslynSitesAsync(
      IMethodSymbol member, Solution solution, Document document, HashSet<string> renamedCallers, CancellationToken cancellationToken)
   {
      var searched = Describe(member);
      var tree = await document.GetSyntaxTreeAsync(cancellationToken);
      var sites = new List<Site>();
      foreach (var callerInfo in await SymbolFinder.FindCallersAsync(member, solution, ImmutableHashSet.Create(document), cancellationToken))
      {
         var caller = Describe(callerInfo.CallingSymbol);
         if (DeclaringMembers.TryGetValue(caller, out var declaringMember))
         {
            renamedCallers.Add(caller);
            caller = declaringMember;
         }

         foreach (var location in callerInfo.Locations.Where(location => location.SourceTree == tree))
         {
            var position = location.GetLineSpan().StartLinePosition;
            var through = callerInfo.IsDirect ? null : Describe(callerInfo.CalledSymbol.OriginalDefinition);
            sites.Add(new Site(searched, caller, position.Line + 1, position.Character + 1, through));
         }
      }

      return sites;
   }

   private static List<Site> Order(IEnumerable<Site> sites) =>
      [.. sites.OrderBy(site => site.Searched, StringComparer.Ordinal).ThenBy(site => site.Line).ThenBy(site => site.Column)];

   private static string Describe(ISymbol symbol) => Describe(symbol.ToDisplayString()) ?? "";

   private static string? Describe(SymbolResponse? symbol) => Describe(symbol?.FullyQualifiedName);

   private static string? Describe(string? displayName) => displayName?.Replace("CoreTestProject.CallerParity.", "", StringComparison.Ordinal);
}
