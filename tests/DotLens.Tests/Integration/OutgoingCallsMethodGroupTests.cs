using DotLens.Infrastructure.Results;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers the method groups that get_outgoing_calls and analyze_method list, against the sites that find_callers reports.
/// </summary>
public class OutgoingCallsMethodGroupTests : IClassFixture<ReferenceSearchFixtureWorkspace>
{
   private const string Fixture = "OutgoingCallsMethodGroups.cs";

   private readonly ReferenceSearchFixtureWorkspace _fixture;

   public OutgoingCallsMethodGroupTests(ReferenceSearchFixtureWorkspace fixture)
   {
      _fixture = fixture;
   }

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   /// <summary>
   /// The calls of each fixture method, each as the callee's type and name, the site's line and column, and the kind.
   /// </summary>
   private static readonly Dictionary<string, (string Callee, int Line, int Column, OutgoingCallKind Kind)[]> ExpectedCalls = new()
   {
      ["GroupedUses.Assignment"] =
      [
         ("GroupedUses.Produce", 81, 25, OutgoingCallKind.MethodGroup),
         ("GroupedUses.Parse", 83, 16, OutgoingCallKind.MethodGroup),
      ],
      ["GroupedUses.Argument"] =
      [
         ("GroupedUses.Apply", 87, 36, OutgoingCallKind.Explicit),
         ("GroupedUses.Parse", 87, 42, OutgoingCallKind.MethodGroup),
      ],
      ["GroupedUses.Creation"] =
      [
         ("System.Func<TResult>..ctor", 89, 46, OutgoingCallKind.Explicit),
         ("GroupedUses.Produce", 89, 56, OutgoingCallKind.MethodGroup),
      ],
      ["GroupedUses.Cast"] = [("GroupedUses.Produce", 91, 49, OutgoingCallKind.MethodGroup)],
      ["GroupedUses.Subscribe"] =
      [
         ("GroupedButton.Click", 93, 58, OutgoingCallKind.Explicit),
         ("GroupedUses.OnClick", 93, 67, OutgoingCallKind.MethodGroup),
      ],
      ["GroupedUses.Local"] = [("GroupedUses.Inner", 97, 14, OutgoingCallKind.MethodGroup)],
      ["GroupedUses.Static"] = [("GroupedMath.Square", 102, 57, OutgoingCallKind.MethodGroup)],
      ["GroupedUses.Extension"] = [("GroupedExtensions.GroupedLength", 104, 59, OutgoingCallKind.MethodGroup)],
      ["GroupedUses.Pointer"] = [("GroupedUses.Produce", 106, 54, OutgoingCallKind.MethodGroup)],
      ["GroupedUses.Virtual"] =
      [
         ("GroupedBase.Compute", 110, 64, OutgoingCallKind.MethodGroup),
         ("GroupedDerived.Compute", 110, 64, OutgoingCallKind.MethodGroup),
         ("GroupedLeaf.Compute", 110, 64, OutgoingCallKind.MethodGroup),
      ],
      ["GroupedUses.Abstract"] =
      [
         ("GroupedShape.Area", 112, 66, OutgoingCallKind.MethodGroup),
         ("GroupedCircle.Area", 112, 66, OutgoingCallKind.MethodGroup),
         ("GroupedSquare.Area", 112, 66, OutgoingCallKind.MethodGroup),
      ],
      ["GroupedUses.Interface"] =
      [
         ("IGroupedSource.Next", 114, 71, OutgoingCallKind.MethodGroup),
         ("GroupedNumbers.Next", 114, 71, OutgoingCallKind.MethodGroup),
         ("GroupedWords.Next", 114, 71, OutgoingCallKind.MethodGroup),
      ],
      ["GroupedDerived.BaseGroup"] = [("GroupedBase.Compute", 29, 41, OutgoingCallKind.MethodGroup)],
      ["GroupedUses.Both"] =
      [
         ("GroupedUses.Produce", 118, 25, OutgoingCallKind.MethodGroup),
         ("GroupedUses.Produce", 119, 14, OutgoingCallKind.Explicit),
         ("System.Func<TResult>.Invoke", 119, 31, OutgoingCallKind.DelegateInvoke),
      ],
      ["GroupedUses.ExtensionBoth"] =
      [
         ("GroupedExtensions.GroupedLength", 124, 30, OutgoingCallKind.MethodGroup),
         ("GroupedExtensions.GroupedLength", 125, 19, OutgoingCallKind.Explicit),
         ("System.Func<TResult>.Invoke", 125, 42, OutgoingCallKind.DelegateInvoke),
      ],
   };

   public static TheoryData<string> GroupMethods => [.. ExpectedCalls.Keys];

   [Theory]
   [MemberData(nameof(GroupMethods))]
   public async Task AnalyzeMethod_MethodGroupShapes_ListEachGroupAtTheSiteThatFindCallersReports(string method)
   {
      var lookup = new LookupByName { Name = method };

      var result = await new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .AnalyzeMethodAsync(lookup, IncludeCalls.Outgoing, maxOutgoingCalls: 100, cancellationToken: CT);

      var calls = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls");
      Assert.Equal(ExpectedCalls[method], calls.Select(c => (Describe(c.Symbol), c.CallSite.Line, c.CallSite.Column, c.Kind)));
      Assert.Equal(ExpectedCalls[method].Length, result.Data.OutgoingCallCount);
      Assert.All(calls, c => Assert.Equal(Fixture, c.CallSite.FilePath));
      await AssertFindCallersListsEachCallAsync(lookup);
   }

   [Fact]
   public async Task AnalyzeMethod_NameofOfAMethodGroup_ListsNoCall()
   {
      var result = await new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .AnalyzeMethodAsync(new LookupByName { Name = "GroupedUses.Named" }, IncludeCalls.Outgoing, maxOutgoingCalls: 100, cancellationToken: CT);

      Assert.Equal([], result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"));
      Assert.Equal(0, result.Data.OutgoingCallCount);
   }

   /// <summary>
   /// ExtensionBoth calls an extension method and passes it as a group, on the same receiver. Each method also invokes
   /// the delegate that holds the group.
   /// </summary>
   [Theory]
   [InlineData("GroupedUses.Both", "GroupedUses.Produce")]
   [InlineData("GroupedUses.ExtensionBoth", "GroupedExtensions.GroupedLength")]
   public async Task GetOutgoingCalls_CalleeBothCalledAndPassedAsMethodGroup_ListsTheExplicitAndMethodGroupKinds(string method, string callee)
   {
      var result = await new GetOutgoingCallsTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .GetOutgoingCallsAsync(new LookupByName { Name = method }, cancellationToken: CT);

      var callees = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls");
      Assert.Equal(
         [(callee, "Explicit, MethodGroup"), ("System.Func<TResult>.Invoke", "DelegateInvoke")],
         callees.Select(c => (Describe(c.Symbol), string.Join(", ", c.CallKinds))));
      Assert.Equal(2, result.Data.OutgoingCallCount);
   }

   /// <summary>
   /// Every method, event and local function of the fixture, each compared on the sites of the fixture's methods.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_MethodGroupFixture_ListEachOtherInBothDirections()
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
      var localFunctions = root.DescendantNodes().OfType<LocalFunctionStatementSyntax>()
         .Select(declaration => model.GetDeclaredSymbol(declaration, CT) ?? throw new InvalidOperationException("A local function declares a symbol"));
      var events = root.DescendantNodes().OfType<EventFieldDeclarationSyntax>()
         .SelectMany(declaration => declaration.Declaration.Variables)
         .Select(variable => model.GetDeclaredSymbol(variable, CT) ?? throw new InvalidOperationException("An event declares a symbol"));
      List<ISymbol> members = [.. methods, .. localFunctions, .. events];
      var callsByMethod = new List<(IMethodSymbol Method, List<OutgoingCall> Calls)>();
      foreach (var method in methods)
         callsByMethod.Add((method, await OutgoingCalls.FindAsync(method, solution, CT)));

      Assert.Equal(34, members.Count);
      var differences = new List<string>();
      foreach (var member in members)
      {
         var listed = callsByMethod
            .SelectMany(entry => entry.Calls
               .Where(call => ReferenceSearch.DeclarationComparer.Instance.Equals(call.Callee, member))
               .Select(call => (entry.Method.Name, Line(call.Location), Column(call.Location), call.Through?.ToDisplayString())))
            .Distinct()
            .Order()
            .ToList();
         var reported = new List<(string Method, int Line, int Column, string? Through)>();
         foreach (var caller in await ReferenceSearch.FindCallersAsync(member, solution, CT))
         {
            foreach (var (method, _) in callsByMethod.Where(entry => IsDeclaredIn(caller.CallingSymbol, entry.Method)))
               reported.AddRange(caller.Sites.Select(site => (method.Name, Line(site.Location), Column(site.Location), site.Through?.ToDisplayString())));
         }

         var found = reported.Distinct().Order().ToList();
         if (!listed.SequenceEqual(found))
            differences.Add($"{member.ToDisplayString()}: get_outgoing_calls lists [{string.Join(", ", listed)}], find_callers lists [{string.Join(", ", found)}]");
      }

      Assert.Empty(differences);
   }

   /// <summary>
   /// Asserts that find_callers on each callee of the method lists the call's site under the method.
   /// </summary>
   private async Task AssertFindCallersListsEachCallAsync(SymbolLookup lookup)
   {
      var method = (await new SymbolLookupService(_fixture.Workspace).FindSingleAsync<IMethodSymbol>(lookup, LookupFilters.CallableMethod, CT)).Symbol;
      var solution = _fixture.Workspace.EnsureSolutionLoaded();

      var calls = await OutgoingCalls.FindAsync(method, solution, CT);

      Assert.NotEmpty(calls);
      foreach (var call in calls)
      {
         var callers = await ReferenceSearch.FindCallersAsync(call.Callee, solution, CT);
         Assert.True(
            callers.Any(c => IsDeclaredIn(c.CallingSymbol, method) && c.Locations.Any(l => IsAt(l, call.Location))),
            $"find_callers on {call.Callee.ToDisplayString()} does not list {method.Name} at {Line(call.Location)}:{Column(call.Location)}");
      }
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

   private static bool IsAt(Location location, Location site) =>
      location.SourceTree?.FilePath == site.SourceTree?.FilePath && Line(location) == Line(site) && Column(location) == Column(site);

   private static int Line(Location location) => location.GetLineSpan().StartLinePosition.Line + 1;

   private static int Column(Location location) => location.GetLineSpan().StartLinePosition.Character + 1;

   private static string Describe(SymbolResponse symbol) =>
      $"{symbol.ContainingType}.{symbol.Name}".Replace("ReferenceSearchTestProject.", "");
}
