using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Analysis;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Navigation;
using DotLens.Tools.Shared;
using Xunit;

namespace DotLens.Tests.Navigation;

/// <summary>
/// Covers how find_callers, find_references, analyze_change_impact and analyze_method list a call that the compiler
/// inserts: exactly as a written call to the member it binds to in the same place. find_callers lists it with the same
/// calling member and the same <c>through</c>, find_references and analyze_change_impact under the same searched members,
/// with the same kind, and analyze_method under the same callees with the same <c>through</c>. A site that
/// find-references also reports is listed once.
/// </summary>
[Collection("TestFixtures")]
public class InsertedCallListingTests : TestFixtureTestBase
{
   private const string Fixture = "Calls/InsertedCallListing.cs";
   private const string SiblingFixture = "Calls/InsertedCallSiblings.cs";
   private const string ReportedFixture = "Calls/ReportedInsertedCalls.cs";

   /// <summary>
   /// The kinds whose inserted calls find-references reports itself within one target framework, all in
   /// <see cref="ReportedFixture"/>. The other kinds are in <see cref="Fixture"/>.
   /// </summary>
   private static readonly HashSet<string> ReportedKinds =
      ["ForEachGetEnumerator", "ForEachMoveNext", "ForEachCurrent", "DeconstructionAssignment", "AwaitGetAwaiter", "CollectionInitializerAdd"];

   private static string FixtureOf(string kind) => ReportedKinds.Contains(kind) ? ReportedFixture : Fixture;

   private FindCallersTool _tool = null!;
   private FindReferencesTool _references = null!;
   private AnalyzeChangeImpactTool _impact = null!;
   private AnalyzeMethodTool _analyze = null!;

   public InsertedCallListingTests(TestFixturesCollectionFixture fixture) : base(fixture) { }

   public override ValueTask InitializeAsync()
   {
      _tool = new FindCallersTool(Workspace, new SymbolLookupService(Workspace));
      _references = new FindReferencesTool(Workspace, new SymbolLookupService(Workspace));
      _impact = new AnalyzeChangeImpactTool(Workspace, new SymbolLookupService(Workspace));
      _analyze = new AnalyzeMethodTool(Workspace, new SymbolLookupService(Workspace));
      return ValueTask.CompletedTask;
   }

   /// <summary>
   /// The searched member of each kind of inserted call, the sites in the fixture where find_callers lists it, each as
   /// the calling member, the line, the column and the member it goes through, and the written and the inserted call
   /// of the kind among them.
   /// </summary>
   private static readonly Dictionary<string, (string Member, (string Caller, int Line, int Column, string? Through)[] Sites, (int Line, int Column) Written, (int Line, int Column) Inserted)> Kinds = new()
   {
      ["PositionalPattern"] = ("ListingPair.Deconstruct", PairSites, (85, 12), (86, 22)),
      ["SwitchArmPattern"] = ("ListingPair.Deconstruct", PairSites, (91, 12), (94, 10)),
      ["CollectionExpressionAdd"] = (
         "IListingAdder.Add",
         [
            ("InsertedCallListing.FillBag", 101, 13, null),
            ("InsertedCallListing.FillBag", 102, 25, "ListingBag.Add"),
            ("InsertedCallListing.FillBag", 102, 28, "ListingBag.Add"),
            ("InsertedCallListing.FillBag", 103, 11, "ListingBag.Add"),
         ],
         (103, 11),
         (102, 25)),
      ["SpreadGetEnumerator"] = (
         "ListingItems.GetEnumerator",
         [
            ("InsertedCallListing.SpreadItems", 109, 17, "IListingItems.GetEnumerator"),
            ("InsertedCallListing.SpreadItems", 110, 15, "IListingItems.GetEnumerator"),
         ],
         (109, 17),
         (110, 15)),
      ["AwaitIsCompleted"] = (
         "ListingAwaiter.IsCompleted",
         [
            ("InsertedCallListing.WaitForListing", 116, 19, "IListingAwaiter.IsCompleted"),
            ("InsertedCallListing.WaitForListing", 118, 14, "IListingAwaiter.IsCompleted"),
         ],
         (116, 19),
         (118, 14)),
      ["AwaitGetResult"] = (
         "ListingAwaiter.GetResult",
         [
            ("InsertedCallListing.WaitForListing", 117, 19, "IListingAwaiter.GetResult"),
            ("InsertedCallListing.WaitForListing", 118, 14, "IListingAwaiter.GetResult"),
         ],
         (117, 19),
         (118, 14)),
      ["TypeParameterUsing"] = (
         "ListingResource.Dispose",
         [
            ("InsertedCallListing.ReleaseMarked", 124, 16, "System.IDisposable.Dispose"),
            ("InsertedCallListing.ReleaseMarked", 125, 7, "System.IDisposable.Dispose"),
         ],
         (124, 16),
         (125, 7)),
      ["ForEachGetEnumerator"] = (
         "ReportedRows.GetEnumerator",
         [
            ("ReportedInsertedCalls.ReadRows", 62, 25, "IReportedRows.GetEnumerator"),
            ("ReportedInsertedCalls.ReadRows", 65, 7, "IReportedRows.GetEnumerator"),
         ],
         (62, 25),
         (65, 7)),
      ["ForEachMoveNext"] = (
         "ReportedCursor.MoveNext",
         [
            ("ReportedInsertedCalls.ReadRows", 63, 18, "IReportedCursor.MoveNext"),
            ("ReportedInsertedCalls.ReadRows", 65, 7, "IReportedCursor.MoveNext"),
         ],
         (63, 18),
         (65, 7)),
      ["ForEachCurrent"] = (
         "ReportedCursor.Current",
         [
            ("ReportedInsertedCalls.ReadRows", 64, 26, "IReportedCursor.Current"),
            ("ReportedInsertedCalls.ReadRows", 65, 7, "IReportedCursor.Current"),
         ],
         (64, 26),
         (65, 7)),
      ["DeconstructionAssignment"] = (
         "ReportedPair.Deconstruct",
         [
            ("ReportedInsertedCalls.SplitPair", 75, 12, "IReportedPair.Deconstruct"),
            ("ReportedInsertedCalls.SplitPair", 76, 7, "IReportedPair.Deconstruct"),
         ],
         (75, 12),
         (76, 7)),
      ["AwaitGetAwaiter"] = (
         "ReportedWaitable.GetAwaiter",
         [
            ("ReportedInsertedCalls.WaitFor", 82, 20, "IReportedWaitable.GetAwaiter"),
            ("ReportedInsertedCalls.WaitFor", 83, 14, "IReportedWaitable.GetAwaiter"),
         ],
         (82, 20),
         (83, 14)),
      ["CollectionInitializerAdd"] = (
         "IReportedAdder.Add",
         [
            ("ReportedInsertedCalls.Fill", 89, 13, null),
            ("ReportedInsertedCalls.Fill", 90, 22, null),
         ],
         (89, 13),
         (90, 22)),
   };

   private static (string Caller, int Line, int Column, string? Through)[] PairSites =>
   [
      ("InsertedCallListing.PairMatches", 85, 12, "IListingPair.Deconstruct"),
      ("InsertedCallListing.PairMatches", 86, 22, "IListingPair.Deconstruct"),
      ("InsertedCallListing.PairLabel", 91, 12, "IListingPair.Deconstruct"),
      ("InsertedCallListing.PairLabel", 94, 10, "IListingPair.Deconstruct"),
   ];

   /// <summary>
   /// The members of each kind that find_references and analyze_change_impact are run on, the interface member and its
   /// implementation where the fixture names both, and the sites in the fixture that they list for each, with the kind
   /// of each reference.
   /// </summary>
   /// <remarks>
   /// Each member's definitions hold the member that both calls of the kind bind to: the interface member, or for a
   /// collection expression ListingBag.Add, and for the using on a type parameter IDisposable.Dispose, which
   /// ListingResource.Dispose implements.
   /// </remarks>
   private static readonly Dictionary<string, (string[] Members, (int Line, int Column, ReferenceKind Kind)[] Sites)> ReferenceKinds = new()
   {
      ["PositionalPattern"] = (["ListingPair.Deconstruct", "IListingPair.Deconstruct"], PairReferenceSites),
      ["SwitchArmPattern"] = (["ListingPair.Deconstruct", "IListingPair.Deconstruct"], PairReferenceSites),
      ["CollectionExpressionAdd"] = (
         ["ListingBag.Add", "IListingAdder.Add"],
         [(101, 13, ReferenceKind.Call), (102, 25, ReferenceKind.Call), (102, 28, ReferenceKind.Call), (103, 11, ReferenceKind.Call)]),
      ["SpreadGetEnumerator"] = (
         ["ListingItems.GetEnumerator", "IListingItems.GetEnumerator"],
         [(109, 17, ReferenceKind.Call), (110, 15, ReferenceKind.Call)]),
      ["AwaitIsCompleted"] = (
         ["ListingAwaiter.IsCompleted", "IListingAwaiter.IsCompleted"],
         [(116, 19, ReferenceKind.Read), (118, 14, ReferenceKind.Read)]),
      ["AwaitGetResult"] = (
         ["ListingAwaiter.GetResult", "IListingAwaiter.GetResult"],
         [(117, 19, ReferenceKind.Call), (118, 14, ReferenceKind.Call)]),
      ["TypeParameterUsing"] = (["ListingResource.Dispose"], [(124, 16, ReferenceKind.Call), (125, 7, ReferenceKind.Call)]),
      ["ForEachGetEnumerator"] = (
         ["ReportedRows.GetEnumerator", "IReportedRows.GetEnumerator"],
         [(62, 25, ReferenceKind.Call), (65, 7, ReferenceKind.Call)]),
      ["ForEachMoveNext"] = (
         ["ReportedCursor.MoveNext", "IReportedCursor.MoveNext"],
         [(63, 18, ReferenceKind.Call), (65, 7, ReferenceKind.Call)]),
      ["ForEachCurrent"] = (
         ["ReportedCursor.Current", "IReportedCursor.Current"],
         [(64, 26, ReferenceKind.Read), (65, 7, ReferenceKind.Read)]),
      ["DeconstructionAssignment"] = (
         ["ReportedPair.Deconstruct", "IReportedPair.Deconstruct"],
         [(75, 12, ReferenceKind.Call), (76, 7, ReferenceKind.Call)]),
      ["AwaitGetAwaiter"] = (
         ["ReportedWaitable.GetAwaiter", "IReportedWaitable.GetAwaiter"],
         [(82, 20, ReferenceKind.Call), (83, 14, ReferenceKind.Call)]),
      ["CollectionInitializerAdd"] = (["IReportedAdder.Add"], [(89, 13, ReferenceKind.Call), (90, 22, ReferenceKind.Call)]),
   };

   private static (int Line, int Column, ReferenceKind Kind)[] PairReferenceSites =>
      [(85, 12, ReferenceKind.Call), (86, 22, ReferenceKind.Call), (91, 12, ReferenceKind.Call), (94, 10, ReferenceKind.Call)];

   public static TheoryData<string> KindNames => [.. Kinds.Keys];

   /// <summary>
   /// The callers outside the fixture count only for ListingResource.Dispose, whose IDisposable.Dispose every using and
   /// foreach of the project can call, so only the fixture's sites are compared.
   /// </summary>
   [Theory]
   [MemberData(nameof(KindNames))]
   public async Task FindCallers_InsertedCall_IsListedLikeTheWrittenCallToTheSameMember(string kind)
   {
      var (member, expected, written, inserted) = Kinds[kind];

      var result = await _tool.FindCallersAsync(new LookupByName { Name = member, Project = "CoreTestProject" }, maxResults: 1000, cancellationToken: CT);
      var callers = result.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers");
      var fixturePath = GetCoreTestProjectPath(FixtureOf(kind));
      var sites = callers
         .Where(caller => GetAbsolutePath(caller.Location.FilePath) == fixturePath)
         .Select(caller => (Describe(caller.CallingSymbol), caller.Location.Line, caller.Location.Column, caller.Through is { } through ? Describe(through) : null))
         .ToList();

      Assert.Equal(callers.Count, result.Data.TotalCallers);
      if (kind != "TypeParameterUsing")
         Assert.Equal(callers.Count, sites.Count);
      Assert.Equivalent(expected, sites, strict: true);
      var writtenSite = Assert.Single(sites, site => (site.Line, site.Column) == written);
      var insertedSite = Assert.Single(sites, site => (site.Line, site.Column) == inserted);
      Assert.Equal((writtenSite.Item1, writtenSite.Item4), (insertedSite.Item1, insertedSite.Item4));
   }

   /// <summary>
   /// The references outside the fixture count only for ListingResource.Dispose, whose IDisposable.Dispose every using
   /// and foreach of the project can call, so only the fixture's sites are compared.
   /// </summary>
   [Theory]
   [MemberData(nameof(KindNames))]
   public async Task FindReferences_InsertedCall_IsListedLikeTheWrittenCallToTheSameMember(string kind)
   {
      var (_, _, written, inserted) = Kinds[kind];
      var (members, expected) = ReferenceKinds[kind];
      var fixturePath = GetCoreTestProjectPath(FixtureOf(kind));

      Assert.NotEmpty(members);
      foreach (var member in members)
      {
         var result = await _references.FindReferencesAsync(new LookupByName { Name = member, Project = "CoreTestProject" }, maxResults: 1000, cancellationToken: CT);
         var references = result.Data.References ?? throw new InvalidOperationException("Compact verbosity lists references");
         var sites = references
            .Where(reference => GetAbsolutePath(reference.FilePath) == fixturePath)
            .Select(reference => (reference.Line, reference.Column, reference.Kind))
            .ToList();

         Assert.Equal(references.Count, result.Data.TotalReferences);
         if (kind != "TypeParameterUsing")
            Assert.Equal(references.Count, sites.Count);
         Assert.Equivalent(expected, sites, strict: true);
         var writtenSite = Assert.Single(sites, site => (site.Line, site.Column) == written);
         var insertedSite = Assert.Single(sites, site => (site.Line, site.Column) == inserted);
         Assert.Equal(writtenSite.Kind, insertedSite.Kind);
      }
   }

   /// <summary>
   /// analyze_change_impact takes its locations from the same search as find_references, see
   /// <see cref="FindReferences_InsertedCall_IsListedLikeTheWrittenCallToTheSameMember"/>.
   /// </summary>
   [Theory]
   [MemberData(nameof(KindNames))]
   public async Task AnalyzeChangeImpact_InsertedCall_IsListedLikeTheWrittenCallToTheSameMember(string kind)
   {
      var (_, _, written, inserted) = Kinds[kind];
      var (members, expected) = ReferenceKinds[kind];
      var fixturePath = GetCoreTestProjectPath(FixtureOf(kind));

      Assert.NotEmpty(members);
      foreach (var member in members)
      {
         var result = await _impact.AnalyzeChangeImpactAsync(
            new LookupByName { Name = member, Project = "CoreTestProject" }, ChangeType.Rename, "Renamed", maxLocations: 1000, cancellationToken: CT);
         var locations = result.Data.ImpactedLocations ?? throw new InvalidOperationException("Compact verbosity lists locations");
         var sites = locations
            .Where(location => GetAbsolutePath(location.FilePath) == fixturePath)
            .Select(location => (location.Line, location.Column, location.IsDefinition))
            .ToList();

         Assert.Equal(locations.Count, result.Data.ReferenceCount);
         if (kind != "TypeParameterUsing")
            Assert.Equal(locations.Count, sites.Count);
         Assert.Equivalent(expected.Select(site => (site.Line, site.Column, false)), sites, strict: true);
         Assert.Single(sites, site => (site.Line, site.Column) == written);
         Assert.Single(sites, site => (site.Line, site.Column) == inserted);
      }
   }

   /// <summary>
   /// The kind of the outgoing calls that the inserted call of each kind makes.
   /// </summary>
   private static readonly Dictionary<string, OutgoingCallKind> InsertedKinds = new()
   {
      ["PositionalPattern"] = OutgoingCallKind.PositionalPattern,
      ["SwitchArmPattern"] = OutgoingCallKind.PositionalPattern,
      ["CollectionExpressionAdd"] = OutgoingCallKind.CollectionExpression,
      ["SpreadGetEnumerator"] = OutgoingCallKind.Spread,
      ["AwaitIsCompleted"] = OutgoingCallKind.Await,
      ["AwaitGetResult"] = OutgoingCallKind.Await,
      ["TypeParameterUsing"] = OutgoingCallKind.Using,
      ["ForEachGetEnumerator"] = OutgoingCallKind.ForEach,
      ["ForEachMoveNext"] = OutgoingCallKind.ForEach,
      ["ForEachCurrent"] = OutgoingCallKind.ForEach,
      ["DeconstructionAssignment"] = OutgoingCallKind.Deconstruction,
      ["AwaitGetAwaiter"] = OutgoingCallKind.Await,
      ["CollectionInitializerAdd"] = OutgoingCallKind.CollectionInitializer,
   };

   /// <summary>
   /// The inserted site of a kind also calls members of other names, such as an await's GetAwaiter, so each site is
   /// compared on the calls of the searched member's name.
   /// </summary>
   [Theory]
   [MemberData(nameof(KindNames))]
   public async Task AnalyzeMethod_InsertedCall_IsListedLikeTheWrittenCallToTheSameMember(string kind)
   {
      var (member, sites, written, inserted) = Kinds[kind];
      var name = member[(member.LastIndexOf('.') + 1)..];
      var caller = sites.Single(site => (site.Line, site.Column) == written).Caller;
      var through = sites.Single(site => (site.Line, site.Column) == written).Through;

      var result = await _analyze.AnalyzeMethodAsync(
         new LookupByName { Name = caller, Project = "CoreTestProject" }, IncludeCalls.Outgoing, maxOutgoingCalls: 1000, cancellationToken: CT);
      var calls = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls");
      List<(string Callee, string? Through)> At((int Line, int Column) site, OutgoingCallKind callKind) =>
      [
         .. calls
            .Where(call => (call.CallSite.Line, call.CallSite.Column) == site && call.Symbol.Name == name)
            .Select(call =>
            {
               Assert.Equal(callKind, call.Kind);
               return (Describe(call.Symbol), call.Through is { } bound ? Describe(bound) : null);
            }),
      ];

      var writtenCalls = At(written, OutgoingCallKind.Explicit);
      Assert.Contains((member, through), writtenCalls);
      Assert.Equivalent(writtenCalls, At(inserted, InsertedKinds[kind]), strict: true);
      Assert.Equal(calls.Count, result.Data.OutgoingCallCount);
   }

   /// <summary>
   /// Nothing calls the methods of InsertedCallListing, and nothing names ListingPair, ListingItems or ListingResource,
   /// so these are the only unused symbols of the fixture. Every member that the methods' calls bind to or reach through
   /// an interface is used.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_MembersThatTheInsertedCallsCall_AreNotReported()
   {
      var tool = new FindUnusedCodeTool(Workspace);
      var kinds = Kinds.Keys.Where(kind => FixtureOf(kind) == Fixture).ToList();
      var called = kinds.Select(kind => Kinds[kind].Member).Concat(kinds.SelectMany(kind => ReferenceKinds[kind].Members)).ToHashSet();
      var fixturePath = GetCoreTestProjectPath(Fixture);

      var result = await tool.FindUnusedCodeAsync(projectName: "CoreTestProject", includeInternal: true, maxResults: 100_000, cancellationToken: CT);
      var unused = result.Data.UnusedSymbols
         .Where(symbol => GetAbsolutePath(symbol.Location?.FilePath ?? "") == fixturePath)
         .Select(symbol => symbol.ContainingType is null ? symbol.Name : Describe(symbol))
         .ToList();

      Assert.True(result.Data.UnusedSymbols.Count < 100_000);
      Assert.Equal(11, called.Count);
      Assert.Empty(unused.Intersect(called));
      Assert.Equivalent(
         new[]
         {
            "ListingPair",
            "ListingItems",
            "ListingResource",
            "InsertedCallListing",
            "InsertedCallListing.PairMatches",
            "InsertedCallListing.PairLabel",
            "InsertedCallListing.FillBag",
            "InsertedCallListing.SpreadItems",
            "InsertedCallListing.WaitForListing",
            "InsertedCallListing.ReleaseMarked",
         },
         unused,
         strict: true);
   }

   /// <summary>
   /// Nothing calls the methods of ReportedInsertedCalls, and nothing names ReportedRows, ReportedPair or
   /// ReportedWaitable, so these are the only unused symbols of the fixture.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_MembersThatReportedInsertedCallsCall_AreNotReported()
   {
      var tool = new FindUnusedCodeTool(Workspace);
      var called = ReportedKinds.Select(kind => Kinds[kind].Member).Concat(ReportedKinds.SelectMany(kind => ReferenceKinds[kind].Members)).ToHashSet();
      var fixturePath = GetCoreTestProjectPath(ReportedFixture);

      var result = await tool.FindUnusedCodeAsync(projectName: "CoreTestProject", includeInternal: true, maxResults: 100_000, cancellationToken: CT);
      var unused = result.Data.UnusedSymbols
         .Where(symbol => GetAbsolutePath(symbol.Location?.FilePath ?? "") == fixturePath)
         .Select(symbol => symbol.ContainingType is null ? symbol.Name : Describe(symbol))
         .ToList();

      Assert.True(result.Data.UnusedSymbols.Count < 100_000);
      Assert.Equal(11, called.Count);
      Assert.Empty(unused.Intersect(called));
      Assert.Equivalent(
         new[]
         {
            "ReportedRows",
            "ReportedPair",
            "ReportedWaitable",
            "ReportedInsertedCalls",
            "ReportedInsertedCalls.ReadRows",
            "ReportedInsertedCalls.SplitPair",
            "ReportedInsertedCalls.WaitFor",
            "ReportedInsertedCalls.Fill",
         },
         unused,
         strict: true);
   }

   private const string MultiTokenFixture = "Calls/MultiTokenInsertedCalls.cs";

   /// <summary>
   /// The declaration of each member of <see cref="MultiTokenFixture"/> that its methods call, and the sites of those
   /// calls, each as the calling member, the line and the column. Each inserted site sits at the first token of an
   /// element, a target, a keyword or a spread of more than one token. Only the fixture's sites are compared, because
   /// MultiTokenBag.GetEnumerator implements IEnumerable&lt;int&gt;.GetEnumerator, which every loop of the project can call,
   /// as its own call on Enumerable.Empty can.
   /// </summary>
   private static readonly Dictionary<string, (int Line, int Column, ReferenceKind Kind, (string Caller, int Line, int Column)[] Sites)> MultiTokenMembers = new()
   {
      ["MultiTokenBag.Add(int)"] = (
         11,
         16,
         ReferenceKind.Call,
         [
            ("MultiTokenInsertedCalls.Fill", 56, 62),
            ("MultiTokenInsertedCalls.Fill", 56, 84),
            ("MultiTokenInsertedCalls.Fill", 56, 89),
            ("MultiTokenInsertedCalls.FillNested", 58, 84),
            ("MultiTokenInsertedCalls.Collect", 60, 65),
            ("MultiTokenInsertedCalls.Collect", 60, 77),
            ("MultiTokenInsertedCalls.FillCreated", 83, 69),
            ("MultiTokenInsertedCalls.FillTargetTyped", 85, 61),
         ]),
      ["MultiTokenBag.Add(int, int)"] = (
         13,
         16,
         ReferenceKind.Call,
         [("MultiTokenInsertedCalls.Fill", 56, 74), ("MultiTokenInsertedCalls.FillNested", 58, 96), ("MultiTokenInsertedCalls.FillCreated", 83, 80)]),
      ["MultiTokenBag.GetEnumerator"] = (
         15,
         28,
         ReferenceKind.Call,
         [
            ("MultiTokenBag.GetEnumerator", 15, 71),
            ("MultiTokenBag.System.Collections.IEnumerable.GetEnumerator", 17, 47),
            ("MultiTokenInsertedCalls.Collect", 60, 77),
            ("MultiTokenInsertedCalls.Loop", 65, 7),
         ]),
      ["MultiTokenCursor.Current"] = (27, 15, ReferenceKind.Read, [("MultiTokenInsertedCalls.Loop", 67, 7)]),
      ["MultiTokenCursor.MoveNext"] = (29, 16, ReferenceKind.Call, [("MultiTokenInsertedCalls.Loop", 67, 7)]),
      ["MultiTokenPair.Deconstruct"] = (
         39,
         16,
         ReferenceKind.Call,
         [("MultiTokenInsertedCalls.Split", 74, 7), ("MultiTokenInsertedCalls.Split", 75, 7), ("MultiTokenInsertedCalls.Split", 76, 16)]),
      ["MultiTokenNest.Deconstruct"] = (44, 16, ReferenceKind.Call, [("MultiTokenInsertedCalls.Split", 74, 7)]),
      ["MultiTokenWaitable.GetAwaiter"] = (
         49,
         28,
         ReferenceKind.Call,
         [("MultiTokenInsertedCalls.WaitFor", 81, 77), ("MultiTokenInsertedCalls.WaitFor", 81, 98)]),
   };

   public static TheoryData<string> MultiTokenMemberNames => [.. MultiTokenMembers.Keys];

   [Theory]
   [MemberData(nameof(MultiTokenMemberNames))]
   public async Task InsertedCallsAtSitesOfSeveralTokens_AreEachListedOnce(string member)
   {
      var (line, column, kind, expected) = MultiTokenMembers[member];
      var fixturePath = GetCoreTestProjectPath(MultiTokenFixture);
      var lookup = new LookupByPosition { FilePath = fixturePath, Line = line, Column = column };

      var callers = await _tool.FindCallersAsync(lookup, maxResults: 1000, cancellationToken: CT);
      var references = await _references.FindReferencesAsync(lookup, maxResults: 1000, cancellationToken: CT);
      var impact = await _impact.AnalyzeChangeImpactAsync(lookup, ChangeType.Rename, "Renamed", maxLocations: 1000, cancellationToken: CT);

      var callerList = callers.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers");
      var referenceList = references.Data.References ?? throw new InvalidOperationException("Compact verbosity lists references");
      var impactList = impact.Data.ImpactedLocations ?? throw new InvalidOperationException("Compact verbosity lists locations");
      var callerSites = callerList
         .Where(caller => GetAbsolutePath(caller.Location.FilePath) == fixturePath)
         .Select(caller => (Describe(caller.CallingSymbol), caller.Location.Line, caller.Location.Column))
         .ToList();
      var referenceSites = referenceList
         .Where(reference => GetAbsolutePath(reference.FilePath) == fixturePath)
         .Select(reference => (reference.Line, reference.Column, reference.Kind))
         .ToList();
      var impactSites = impactList
         .Where(location => GetAbsolutePath(location.FilePath) == fixturePath)
         .Select(location => (location.Line, location.Column, location.IsDefinition))
         .ToList();

      Assert.Equal(callerList.Count, callers.Data.TotalCallers);
      Assert.Equal(referenceList.Count, references.Data.TotalReferences);
      Assert.Equal(impactList.Count, impact.Data.ReferenceCount);
      Assert.Equivalent(expected, callerSites, strict: true);
      Assert.Equivalent(expected.Select(site => (site.Line, site.Column, kind)), referenceSites, strict: true);
      Assert.Equivalent(expected.Select(site => (site.Line, site.Column, false)), impactSites, strict: true);
      Assert.All(expected, site =>
      {
         Assert.Single(callerSites, caller => (caller.Line, caller.Column) == (site.Line, site.Column));
         Assert.Single(referenceSites, reference => (reference.Line, reference.Column) == (site.Line, site.Column));
         Assert.Single(impactSites, location => (location.Line, location.Column) == (site.Line, site.Column));
      });
   }

   public static TheoryData<string> SiblingMembers => ["ListingResource.Dispose", "ListingLoopCursor.Dispose"];

   /// <summary>
   /// The written Dispose and the foreach both bind to ListingLoopCursor.Dispose, which links to ListingResource.Dispose
   /// only through IDisposable.Dispose, so the searches of ListingResource.Dispose list neither. See
   /// ReferenceSearch.FindLinkedThroughMetadataAsync for find_references.
   /// </summary>
   [Theory]
   [MemberData(nameof(SiblingMembers))]
   public async Task InsertedCallBoundToASiblingThroughMetadata_IsListedOnlyWhereTheWrittenCallIs(string member)
   {
      (int Line, int Column)[] expected = member == "ListingLoopCursor.Dispose" ? [(25, 14), (26, 7)] : [];
      var lookup = new LookupByName { Name = member, Project = "CoreTestProject" };
      var fixturePath = GetCoreTestProjectPath(SiblingFixture);

      var callers = (await _tool.FindCallersAsync(lookup, maxResults: 1000, cancellationToken: CT)).Data.Callers
         ?? throw new InvalidOperationException("Compact verbosity lists callers");
      var references = (await _references.FindReferencesAsync(lookup, maxResults: 1000, cancellationToken: CT)).Data.References
         ?? throw new InvalidOperationException("Compact verbosity lists references");
      var locations = (await _impact.AnalyzeChangeImpactAsync(lookup, ChangeType.Rename, "Renamed", maxLocations: 1000, cancellationToken: CT)).Data.ImpactedLocations
         ?? throw new InvalidOperationException("Compact verbosity lists locations");

      Assert.Equivalent(
         expected.Select(site => ("InsertedCallSiblings.ReleaseLoop", site.Line, site.Column, (string?)null)),
         callers
            .Where(caller => GetAbsolutePath(caller.Location.FilePath) == fixturePath)
            .Select(caller => (Describe(caller.CallingSymbol), caller.Location.Line, caller.Location.Column, caller.Through is { } through ? Describe(through) : null)),
         strict: true);
      Assert.Equivalent(
         expected.Select(site => (site.Line, site.Column, ReferenceKind.Call)),
         references.Where(reference => GetAbsolutePath(reference.FilePath) == fixturePath).Select(reference => (reference.Line, reference.Column, reference.Kind)),
         strict: true);
      Assert.Equivalent(
         expected.Select(site => (site.Line, site.Column, false)),
         locations.Where(location => GetAbsolutePath(location.FilePath) == fixturePath).Select(location => (location.Line, location.Column, location.IsDefinition)),
         strict: true);
   }

   // Names a member by its type and name, with the fixture's namespace left out.
   private static string Describe(SymbolResponse? symbol)
   {
      const string Namespace = "CoreTestProject.Calls.";
      var type = symbol?.ContainingType ?? "";
      return $"{(type.StartsWith(Namespace, StringComparison.Ordinal) ? type[Namespace.Length..] : type)}.{symbol?.Name}";
   }
}
