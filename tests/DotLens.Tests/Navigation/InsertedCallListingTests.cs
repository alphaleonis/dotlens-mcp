using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Navigation;
using DotLens.Tools.Shared;
using Xunit;

namespace DotLens.Tests.Navigation;

/// <summary>
/// Covers how find_callers lists a call that the compiler inserts: exactly as a written call to the member it binds
/// to in the same place, with the same calling member and the same <c>through</c>.
/// </summary>
[Collection("TestFixtures")]
public class InsertedCallListingTests : TestFixtureTestBase
{
   private const string Fixture = "Calls/InsertedCallListing.cs";

   private FindCallersTool _tool = null!;

   public InsertedCallListingTests(TestFixturesCollectionFixture fixture) : base(fixture) { }

   public override ValueTask InitializeAsync()
   {
      _tool = new FindCallersTool(Workspace, new SymbolLookupService(Workspace));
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
   };

   private static (string Caller, int Line, int Column, string? Through)[] PairSites =>
   [
      ("InsertedCallListing.PairMatches", 85, 12, "IListingPair.Deconstruct"),
      ("InsertedCallListing.PairMatches", 86, 22, "IListingPair.Deconstruct"),
      ("InsertedCallListing.PairLabel", 91, 12, "IListingPair.Deconstruct"),
      ("InsertedCallListing.PairLabel", 94, 10, "IListingPair.Deconstruct"),
   ];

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
      var fixturePath = GetCoreTestProjectPath(Fixture);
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

   // Names a member by its type and name, with the fixture's namespace left out.
   private static string Describe(SymbolResponse? symbol)
   {
      const string Namespace = "CoreTestProject.Calls.";
      var type = symbol?.ContainingType ?? "";
      return $"{(type.StartsWith(Namespace, StringComparison.Ordinal) ? type[Namespace.Length..] : type)}.{symbol?.Name}";
   }
}
