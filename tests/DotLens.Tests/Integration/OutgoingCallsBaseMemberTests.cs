using DotLens.Infrastructure.Results;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers the members that get_outgoing_calls and analyze_method list a named call or method group under when the
/// member it binds to overrides or implements them, against the sites that find_callers reports.
/// </summary>
public class OutgoingCallsBaseMemberTests : IClassFixture<ReferenceSearchFixtureWorkspace>
{
   private const string Fixture = "OutgoingCallsBaseMembers.cs";

   private readonly ReferenceSearchFixtureWorkspace _fixture;

   public OutgoingCallsBaseMemberTests(ReferenceSearchFixtureWorkspace fixture)
   {
      _fixture = fixture;
   }

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   /// <summary>
   /// The calls of each fixture method, each as the callee's type and name, the site's line and column, and the kind.
   /// </summary>
   private static readonly Dictionary<string, (string Callee, int Line, int Column, OutgoingCallKind Kind)[]> ExpectedCalls = new()
   {
      ["BasedLeadWorker.Group"] =
      [
         ("BasedLeadWorker.Labor", 25, 32, OutgoingCallKind.MethodGroup),
         ("BasedWorker.Labor", 25, 32, OutgoingCallKind.MethodGroup),
         ("IBasedWorker.Labor", 25, 32, OutgoingCallKind.MethodGroup),
      ],
      ["BasedLeadWorker.ThisGroup"] =
      [
         ("BasedLeadWorker.Labor", 27, 41, OutgoingCallKind.MethodGroup),
         ("BasedWorker.Labor", 27, 41, OutgoingCallKind.MethodGroup),
         ("IBasedWorker.Labor", 27, 41, OutgoingCallKind.MethodGroup),
      ],
      ["BasedLeadWorker.BaseGroup"] = [("BasedWorker.Labor", 29, 41, OutgoingCallKind.MethodGroup)],
      ["BasedUses.Read"] =
      [
         ("BasedLeadWorker.Capacity", 39, 57, OutgoingCallKind.Explicit),
         ("BasedWorker.Capacity", 39, 57, OutgoingCallKind.Explicit),
      ],
      ["BasedUses.Subscribe"] =
      [
         ("BasedLeadWorker.Shifted", 41, 85, OutgoingCallKind.Explicit),
         ("BasedWorker.Shifted", 41, 85, OutgoingCallKind.Explicit),
      ],
      ["BasedRankUses.Ranked"] =
      [
         ("BasedRanker.Rank", 63, 59, OutgoingCallKind.Explicit),
         ("RankedBase.Rank", 63, 59, OutgoingCallKind.Explicit),
         ("IBasedRanked.Rank", 63, 59, OutgoingCallKind.Explicit),
      ],
   };

   public static TheoryData<string> Methods => [.. ExpectedCalls.Keys];

   [Theory]
   [MemberData(nameof(Methods))]
   public async Task AnalyzeMethod_MethodGroupOrUseBoundToAnOverride_ListsEachBaseMemberWithTheKindOfTheSite(string method)
   {
      var result = await new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .AnalyzeMethodAsync(new LookupByName { Name = method }, IncludeCalls.Outgoing, maxOutgoingCalls: 100, cancellationToken: CT);

      var calls = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls");
      Assert.Equal(ExpectedCalls[method], calls.Select(c => (Describe(c.Symbol), c.CallSite.Line, c.CallSite.Column, c.Kind)));
      Assert.Equal(ExpectedCalls[method].Length, result.Data.OutgoingCallCount);
      Assert.All(calls, c => Assert.Equal(Fixture, c.CallSite.FilePath));
   }

   [Theory]
   [InlineData("BasedLeadWorker.Group", OutgoingCallKind.MethodGroup, new[] { "BasedLeadWorker.Labor", "BasedWorker.Labor", "IBasedWorker.Labor" })]
   [InlineData("BasedUses.Read", OutgoingCallKind.Explicit, new[] { "BasedLeadWorker.Capacity", "BasedWorker.Capacity" })]
   [InlineData("BasedUses.Subscribe", OutgoingCallKind.Explicit, new[] { "BasedLeadWorker.Shifted", "BasedWorker.Shifted" })]
   public async Task GetOutgoingCalls_MethodGroupOrUseBoundToAnOverride_ListsEachBaseMemberWithTheKindOfTheSite(string method, OutgoingCallKind kind, string[] callees)
   {
      var result = await new GetOutgoingCallsTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .GetOutgoingCallsAsync(new LookupByName { Name = method }, cancellationToken: CT);

      var listed = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls");
      Assert.Equal(callees.Select(callee => (callee, kind.ToString())), listed.Select(c => (Describe(c.Symbol), string.Join(", ", c.CallKinds))));
      Assert.Equal(callees.Length, result.Data.OutgoingCallCount);
   }

   /// <summary>
   /// BasedFault.Message overrides Exception.Message, which is in metadata.
   /// </summary>
   [Fact]
   public async Task OutgoingCalls_UseOfAnOverrideOfAMemberInMetadata_ListsOnlyTheOverride()
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var method = (await new SymbolLookupService(_fixture.Workspace)
         .FindSingleAsync<IMethodSymbol>(new LookupByName { Name = "BasedUses.Text" }, LookupFilters.CallableMethod, CT)).Symbol;

      var calls = await OutgoingCalls.FindAsync(method, solution, CT);

      Assert.Equal(
         [("ReferenceSearchTestProject.BasedFault.Message", 43, 57, OutgoingCallKind.Explicit)],
         calls.Select(c => (c.Callee.ToDisplayString(), Line(c.Location), Column(c.Location), c.Kind)));
   }

   /// <summary>
   /// Every method, property and event of the fixture, each compared on the sites of the fixture's methods.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_BaseMemberMethodGroupFixture_ListEachOtherInBothDirections()
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var project = solution.Projects.First();
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var tree = compilation.SyntaxTrees.Single(candidate => Path.GetFileName(candidate.FilePath) == Fixture);
      var model = compilation.GetSemanticModel(tree);
      var root = await tree.GetRootAsync(CT);
      var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
         .Select(declaration => model.GetDeclaredSymbol(declaration, CT) as IMethodSymbol ?? throw new InvalidOperationException("A method declares a method"))
         .ToList();
      var properties = root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
         .Select(declaration => model.GetDeclaredSymbol(declaration, CT) ?? throw new InvalidOperationException("A property declares a symbol"));
      var events = root.DescendantNodes().OfType<EventFieldDeclarationSyntax>()
         .SelectMany(declaration => declaration.Declaration.Variables)
         .Select(variable => model.GetDeclaredSymbol(variable, CT) ?? throw new InvalidOperationException("An event declares a symbol"));
      List<ISymbol> members = [.. methods, .. properties, .. events];
      var callsByMethod = new List<(IMethodSymbol Method, List<OutgoingCall> Calls)>();
      foreach (var method in methods)
         callsByMethod.Add((method, await OutgoingCalls.FindAsync(method, solution, CT)));

      Assert.Equal(18, members.Count);
      var differences = new List<string>();
      foreach (var member in members)
      {
         var listed = callsByMethod
            .SelectMany(entry => entry.Calls
               .Where(call => ReferenceSearch.DeclarationComparer.Instance.Equals(call.Callee, member))
               .Select(call => (entry.Method.Name, Line(call.Location), Column(call.Location))))
            .Distinct()
            .Order()
            .ToList();
         var reported = new List<(string Method, int Line, int Column)>();
         foreach (var caller in await ReferenceSearch.FindCallersAsync(member, solution, CT))
         {
            foreach (var (method, _) in callsByMethod.Where(entry => IsDeclaredIn(caller.CallingSymbol, entry.Method)))
               reported.AddRange(caller.Locations.Select(location => (method.Name, Line(location), Column(location))));
         }

         var found = reported.Distinct().Order().ToList();
         if (!listed.SequenceEqual(found))
            differences.Add($"{member.ToDisplayString()}: get_outgoing_calls lists [{string.Join(", ", listed)}], find_callers lists [{string.Join(", ", found)}]");
      }

      Assert.Empty(differences);
   }

   private static bool IsDeclaredIn(ISymbol? callingSymbol, ISymbol method)
   {
      for (var current = callingSymbol; current is not null; current = current.ContainingSymbol)
      {
         if (ReferenceSearch.DeclarationComparer.Instance.Equals(current, method))
            return true;
      }

      return false;
   }

   private static int Line(Location location) => location.GetLineSpan().StartLinePosition.Line + 1;

   private static int Column(Location location) => location.GetLineSpan().StartLinePosition.Character + 1;

   private static string Describe(SymbolResponse symbol) =>
      $"{symbol.ContainingType}.{symbol.Name}".Replace("ReferenceSearchTestProject.", "");
}
