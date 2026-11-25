using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace DotLens.Tests.Intelligence;

[Collection("TestFixtures")]
public class GetOutgoingCallsToolTests : TestFixtureTestBase
{
   public GetOutgoingCallsToolTests(TestFixturesCollectionFixture fixture) : base(fixture) { }

   private GetOutgoingCallsTool _tool = null!;
   private SymbolLookupService _symbolLookup = null!;

   public override async ValueTask InitializeAsync()
   {
      _symbolLookup = new SymbolLookupService(Workspace);
      _tool = new GetOutgoingCallsTool(Workspace, _symbolLookup);
   }

   [Fact]
   public async Task GetOutgoingCalls_ByPosition_ReturnsCalledMethods()
   {
      // Find a method with outgoing calls using position lookup
      var target = new LookupByPosition
      {
         FilePath = GetCoreTestProjectPath("Patterns/AsyncPatterns.cs"),
         Line = 37, // Inside ProcessSequentialAsync (var step1 = await CalculateAsync(input);)
         Column = 10
      };

      var result = await _tool.GetOutgoingCallsAsync(target, cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      // ProcessSequentialAsync calls CalculateAsync at 3 sites, and each await calls the framework members of a Task's
      // awaiter. Task names no async method builder, so no builder member is listed.
      Assert.Equal(5, data.GetInt("outgoingCallCount"));
      var calls = data.GetArray("outgoingCalls");
      Assert.Equivalent(
         new[]
         {
            ("CalculateAsync", "explicit"),
            ("GetAwaiter", "await"),
            ("IsCompleted", "await"),
            ("GetResult", "await"),
            ("UnsafeOnCompleted", "await"),
         },
         calls.Select(c => (c.GetObject("symbol").GetString("name"), string.Join(", ", c.GetArray("callKinds").Select(k => k?.GetValue<string>())))),
         strict: true);
   }

   [Fact]
   public async Task GetOutgoingCalls_ByName_ReturnsCalledMethods()
   {
      // Use name-based lookup
      var target = new LookupByName { Name = "AsyncService.ProcessSequentialAsync" };

      var result = await _tool.GetOutgoingCallsAsync(target, cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      Assert.Equal("ProcessSequentialAsync", data.GetString("methodName"));
      // ProcessSequentialAsync calls CalculateAsync at 3 sites, and each await calls the framework members of a Task's awaiter.
      var calls = data.GetArray("outgoingCalls");
      var callNames = calls.Select(c => c.GetObject("symbol").GetString("name")).ToList();
      Assert.Equivalent(new[] { "CalculateAsync", "GetAwaiter", "IsCompleted", "GetResult", "UnsafeOnCompleted" }, callNames, strict: true);
   }

   [Fact]
   public async Task GetOutgoingCalls_WithSummaryVerbosity_ReturnsCountOnly()
   {
      var target = new LookupByName { Name = "AsyncService.ProcessSequentialAsync" };

      var result = await _tool.GetOutgoingCallsAsync(target, ToolResultVerbosity.Summary, cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      // CalculateAsync and the four awaiter members of a Task, see GetOutgoingCalls_ByPosition_ReturnsCalledMethods.
      Assert.Equal(5, data.GetInt("outgoingCallCount"));
      Assert.Null(data["outgoingCalls"]); // No details in summary mode
   }

   [Fact]
   public async Task GetOutgoingCalls_WithFullVerbosity_IncludesLocations()
   {
      var target = new LookupByName { Name = "AsyncService.ProcessSequentialAsync" };

      var result = await _tool.GetOutgoingCallsAsync(target, ToolResultVerbosity.Full, cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      var calls = data.GetArray("outgoingCalls");

      // Full verbosity should include locations for source symbols
      // ProcessSequentialAsync calls methods in the same file, so they should have locations
      var callWithLocation = calls.FirstOrDefault(c => c.GetObject("symbol")["location"] != null);
      Assert.NotNull(callWithLocation); // Should have at least one call with location
      var location = callWithLocation.GetObject("symbol").GetObject("location");
      Assert.Contains("AsyncPatterns.cs", location.GetString("filePath"));
      Assert.True(location.GetInt("line") > 0, "Call location should have positive line number");
   }

   [Fact]
   public async Task GetOutgoingCalls_FileNotFound_ThrowsToolException()
   {
      var target = new LookupByPosition
      {
         FilePath = "NonExistent/file.cs",
         Line = 10,
         Column = 1
      };

      var ex = await Assert.ThrowsAsync<ToolException>(() =>
         _tool.GetOutgoingCallsAsync(target, cancellationToken: CT));

      Assert.Equal(ErrorCodes.FileNotInSolution, ex.Code);
   }

   [Fact]
   public async Task GetOutgoingCalls_SymbolNotFound_ThrowsToolException()
   {
      var target = new LookupByName { Name = "NonExistent.Method" };

      var ex = await Assert.ThrowsAsync<ToolException>(() =>
         _tool.GetOutgoingCallsAsync(target, cancellationToken: CT));

      Assert.Equal(ErrorCodes.SymbolNotFound, ex.Code);
   }

   [Fact]
   public async Task GetOutgoingCalls_DetectsEventSubscriptions()
   {
      // EventSubscriber constructor subscribes to events (lines 114-122)
      // _publisher.StatusChanged += OnStatusChanged;
      // _publisher.DataReceived += OnDataReceived;
      // _publisher.MessageSent += OnMessageSent;
      var target = new LookupByPosition
      {
         FilePath = GetCoreTestProjectPath("Patterns/EventsAndDelegates.cs"),
         Line = 119, // Inside constructor, on event subscription line
         Column = 10
      };

      var result = await _tool.GetOutgoingCallsAsync(target, ToolResultVerbosity.Full, cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      var calls = data.GetArray("outgoingCalls");

      // Should detect event subscriptions as outgoing calls (kind is lowercase "event")
      var eventCalls = calls.Where(c =>
         string.Equals(c.GetObject("symbol").GetStringOrNull("kind"), "event", StringComparison.OrdinalIgnoreCase)).ToList();

      // Verify we found exactly the 3 expected events
      var eventNames = eventCalls.Select(c => c.GetObject("symbol").GetString("name")).ToList();
      Assert.Equivalent(new[] { "StatusChanged", "DataReceived", "MessageSent" }, eventNames);
   }

   #region Calls Through Another Member

   private const string OutgoingThroughFixture = "Calls/OutgoingThrough.cs";

   private async Task<List<(string Callee, string Kinds, string? Through)>> ListCalleesAsync(string method, string fixture = OutgoingThroughFixture)
   {
      var result = await _tool.GetOutgoingCallsAsync(new LookupByName { Name = method, Project = "CoreTestProject" }, ToolResultVerbosity.Full, cancellationToken: CT);
      var callees = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Full verbosity lists the callees");
      Assert.Equal(callees.Count, result.Data.OutgoingCallCount);
      Assert.All(callees, callee => Assert.Equal(GetCoreTestProjectPath(fixture), GetAbsolutePath(callee.Symbol.Location?.FilePath ?? "")));
      return [.. callees.Select(callee => (Describe(callee.Symbol), string.Join(", ", callee.CallKinds), callee.Through is { } through ? Describe(through) : null))];

      // Names a member by its type and name, with the fixture's namespace left out.
      static string Describe(SymbolResponse symbol)
      {
         const string Namespace = "CoreTestProject.Calls.";
         var type = symbol.ContainingType ?? "";
         return $"{(type.StartsWith(Namespace, StringComparison.Ordinal) ? type[Namespace.Length..] : type)}.{symbol.Name}";
      }
   }

   /// <summary>
   /// The second using of RcpCalls.Usings disposes a RcpResource held in an IDisposable local. The first using and the
   /// written call dispose a RcpResource local and parameter.
   /// </summary>
   [Fact]
   public async Task GetOutgoingCalls_UsingOnInterfaceTypedResource_ListsTheClassDisposeThroughIDisposableDispose()
   {
      const string ResourceDispose = "CoreTestProject.CallerParity.RcpResource.Dispose()";
      const string Dispose = "System.IDisposable.Dispose()";

      var result = await _tool.GetOutgoingCallsAsync(
         new LookupByName { Name = "RcpCalls.Usings", Project = "CoreTestProject" }, ToolResultVerbosity.Full, cancellationToken: CT);

      var callees = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Full verbosity lists the callees");
      Assert.Equivalent(
         new (string, string, string?)[]
         {
            (ResourceDispose, "Explicit, Using", null),
            (Dispose, "Using", null),
            (ResourceDispose, "Using", Dispose),
         },
         callees
            .Where(callee => callee.Symbol.FullyQualifiedName is ResourceDispose or Dispose)
            .Select(callee => (callee.Symbol.FullyQualifiedName, string.Join(", ", callee.CallKinds), callee.Through?.FullyQualifiedName)),
         strict: true);
   }

   [Fact]
   public async Task GetOutgoingCalls_CallThroughAnInterfaceMember_ListsEachImplementationThroughTheInterfaceMember()
   {
      var callees = await ListCalleesAsync("OutboundCalls.GreetThroughInterface");

      Assert.Equal(
         [
            ("IOutboundGreeter.Greet", "Explicit", null),
            ("OutboundLoudGreeter.Greet", "Explicit", "IOutboundGreeter.Greet"),
            ("OutboundLouderGreeter.Greet", "Explicit", "IOutboundGreeter.Greet"),
            ("OutboundPlainGreeter.Greet", "Explicit", "IOutboundGreeter.Greet"),
         ],
         callees);
   }

   [Fact]
   public async Task GetOutgoingCalls_ReadThroughAnInterfaceProperty_ListsEachImplementationThroughTheInterfaceProperty()
   {
      var callees = await ListCalleesAsync("OutboundCalls.NameThroughInterface");

      Assert.Equal(
         [
            ("IOutboundGreeter.Name", "Explicit", null),
            ("OutboundLoudGreeter.Name", "Explicit", "IOutboundGreeter.Name"),
            ("OutboundLouderGreeter.Name", "Explicit", "IOutboundGreeter.Name"),
            ("OutboundPlainGreeter.Name", "Explicit", "IOutboundGreeter.Name"),
         ],
         callees);
   }

   [Fact]
   public async Task GetOutgoingCalls_DirectCallOfAnImplementation_ListsTheImplementationWithoutThroughAndTheInterfaceMemberThroughIt()
   {
      var callees = await ListCalleesAsync("OutboundCalls.GreetDirectly");

      Assert.Equal(
         [
            ("OutboundText.Shout", "Explicit", null),
            ("OutboundPlainGreeter.Greet", "Explicit", null),
            ("IOutboundGreeter.Greet", "Explicit", "OutboundPlainGreeter.Greet"),
         ],
         callees);
   }

   [Fact]
   public async Task GetOutgoingCalls_CallThroughBase_ListsOnlyTheMemberItNames()
   {
      var callees = await ListCalleesAsync("OutboundLouderGreeter.Greet");

      Assert.Equal([("OutboundLoudGreeter.Greet", "Explicit", null)], callees);
   }

   /// <summary>
   /// Nothing overrides OutboundLabel.Text, and OutboundHidingLabel.Text hides it with new.
   /// </summary>
   [Fact]
   public async Task GetOutgoingCalls_CallsOfAHiddenAndAHidingMember_ListEachOnlyUnderTheMemberItBindsTo()
   {
      var callees = await ListCalleesAsync("OutboundCalls.TextOfLabels");

      Assert.Equal(
         [
            ("OutboundLabel.Text", "Explicit", null),
            ("OutboundHidingLabel.Text", "Explicit", null),
         ],
         callees);
   }

   [Fact]
   public async Task GetOutgoingCalls_MethodGroupOfAVirtualMember_ListsItsInterfaceMemberAndOverrideThroughIt()
   {
      var callees = await ListCalleesAsync("OutboundCalls.GreetingOfLoud");

      Assert.Equal(
         [
            ("OutboundLoudGreeter.Greet", "MethodGroup", null),
            ("IOutboundGreeter.Greet", "MethodGroup", "OutboundLoudGreeter.Greet"),
            ("OutboundLouderGreeter.Greet", "MethodGroup", "OutboundLoudGreeter.Greet"),
         ],
         callees);
   }

   #endregion

   #region Several Calls Into One Hierarchy At One Site

   private const string SharedSiteFixture = "Calls/OutgoingSharedSite.cs";

   /// <summary>
   /// The outer call binds to the override and the nested call to the member it overrides.
   /// </summary>
   [Fact]
   public async Task GetOutgoingCalls_NestedDeconstructionOfAnOverrideAndItsBaseMember_ListsBothAsDirectCalls()
   {
      var callees = await ListCalleesAsync("SharedSiteCalls.SplitLeaf", SharedSiteFixture);

      Assert.Equal(
         [
            ("SharedSiteLeaf.Deconstruct", "Deconstruction", null),
            ("SharedSiteNode.Deconstruct", "Deconstruction", null),
         ],
         callees);
   }

   /// <summary>
   /// The outer call binds to the base member and the nested call to its override, and a written call follows.
   /// </summary>
   [Fact]
   public async Task GetOutgoingCalls_NestedDeconstructionOfABaseMemberAndItsOverride_RanksBothBeforeALaterCall()
   {
      var callees = await ListCalleesAsync("SharedSiteCalls.SplitBranch", SharedSiteFixture);

      Assert.Equal(
         [
            ("SharedSiteBranch.Deconstruct", "Deconstruction", null),
            ("SharedSiteTwig.Deconstruct", "Deconstruction", null),
            ("SharedSiteMark.Touch", "Explicit", null),
         ],
         callees);
   }

   [Fact]
   public async Task GetOutgoingCalls_NestedDeconstructionOfOneMemberTwice_ListsItOnceAndItsOverrideThroughIt()
   {
      var callees = await ListCalleesAsync("SharedSiteCalls.SplitNode", SharedSiteFixture);

      Assert.Equal(
         [
            ("SharedSiteNode.Deconstruct", "Deconstruction", null),
            ("SharedSiteLeaf.Deconstruct", "Deconstruction", "SharedSiteNode.Deconstruct"),
         ],
         callees);
   }

   [Fact]
   public async Task GetOutgoingCalls_NestedDeconstructionOfUnrelatedMembers_ListsBothAsDirectCalls()
   {
      var callees = await ListCalleesAsync("SharedSiteCalls.SplitPair", SharedSiteFixture);

      Assert.Equal(
         [
            ("SharedSiteNode.Deconstruct", "Deconstruction", null),
            ("SharedSitePair.Deconstruct", "Deconstruction", null),
            ("SharedSiteLeaf.Deconstruct", "Deconstruction", "SharedSiteNode.Deconstruct"),
         ],
         callees);
   }

   /// <summary>
   /// The outer call binds to the lowest override and the nested call to the root member, so the middle override
   /// overrides one bound member and is overridden by the other.
   /// </summary>
   [Fact]
   public async Task GetOutgoingCalls_NestedDeconstructionOfTheLowestAndRootOfAHierarchy_ListsTheMiddleMemberThroughTheRoot()
   {
      var callees = await ListCalleesAsync("SharedSiteCalls.SplitTop", SharedSiteFixture);

      Assert.Equal(
         [
            ("SharedSiteRoot.Deconstruct", "Deconstruction", null),
            ("SharedSiteTop.Deconstruct", "Deconstruction", null),
            ("SharedSiteMiddle.Deconstruct", "Deconstruction", "SharedSiteRoot.Deconstruct"),
         ],
         callees);
   }

   /// <summary>
   /// The outer call binds to the root member and the nested call to the lowest override, the reverse of SplitTop.
   /// </summary>
   [Fact]
   public async Task GetOutgoingCalls_NestedDeconstructionOfTheRootAndLowestOfAHierarchy_ListsTheMiddleMemberThroughTheRoot()
   {
      var callees = await ListCalleesAsync("SharedSiteCalls.SplitBase", SharedSiteFixture);

      Assert.Equal(
         [
            ("SharedSiteBase.Deconstruct", "Deconstruction", null),
            ("SharedSiteLowest.Deconstruct", "Deconstruction", null),
            ("SharedSiteLower.Deconstruct", "Deconstruction", "SharedSiteBase.Deconstruct"),
         ],
         callees);
   }

   [Fact]
   public async Task OutgoingCallsAndFindCallers_NestedDeconstructions_ListEachOtherWithTheSameThrough()
   {
      var solution = Workspace.EnsureSolutionLoaded();
      var path = GetCoreTestProjectPath(SharedSiteFixture);
      var document = solution.Projects
         .Where(project => project.Name == "CoreTestProject")
         .SelectMany(project => project.Documents)
         .Single(document => GetAbsolutePath(document.FilePath ?? "") == path);
      var model = await document.GetSemanticModelAsync(CT) ?? throw new InvalidOperationException("The fixture has a semantic model");
      var root = await document.GetSyntaxRootAsync(CT) ?? throw new InvalidOperationException("The fixture has a syntax root");
      var methods = root.DescendantNodes()
         .OfType<MethodDeclarationSyntax>()
         .Select(declaration => model.GetDeclaredSymbol(declaration, CT) ?? throw new InvalidOperationException("Each method declares a symbol"))
         .ToList();
      var callers = methods.Where(method => method.ContainingType.Name == "SharedSiteCalls").ToList();
      var callees = methods.Except(callers, SymbolEqualityComparer.Default).ToList();
      Assert.Equal(6, callers.Count);
      Assert.Equal(12, callees.Count);

      var listed = new List<(string Caller, string Callee, int Line, int Column, string? Through)>();
      foreach (var caller in callers)
      {
         foreach (var call in await OutgoingCalls.FindAsync(caller, solution, CT))
            listed.Add((caller.Name, call.Callee.ToDisplayString(), Line(call.Location), Column(call.Location), call.Through?.ToDisplayString()));
      }

      var reported = new List<(string Caller, string Callee, int Line, int Column, string? Through)>();
      foreach (var callee in callees)
      {
         foreach (var caller in await ReferenceSearch.FindCallersAsync(callee, solution, CT))
         {
            if (caller.CallingSymbol is { ContainingType.Name: "SharedSiteCalls" } callingSymbol)
               reported.AddRange(caller.Sites.Select(site => (callingSymbol.Name, callee.ToDisplayString(), Line(site.Location), Column(site.Location), site.Through?.ToDisplayString())));
         }
      }

      Assert.Equal(16, listed.Count);
      Assert.Equal(listed.Order().ToList(), reported.Order().ToList());

      static int Line(Location location) => location.GetLineSpan().StartLinePosition.Line + 1;

      static int Column(Location location) => location.GetLineSpan().StartLinePosition.Character + 1;
   }

   #endregion
}
