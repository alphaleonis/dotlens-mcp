using DotLens.Infrastructure;
using DotLens.Infrastructure.Results;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tests.Integration;
using DotLens.Tools.Navigation;
using DotLens.Tools.Search;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace DotLens.Tests.Navigation;

[Collection("TestFixtures")]
public class FindCallersToolTests : TestFixtureTestBase, IClassFixture<ReferenceSearchFixtureWorkspace>
{
   private readonly ReferenceSearchFixtureWorkspace _referenceSearch;

   public FindCallersToolTests(TestFixturesCollectionFixture fixture, ReferenceSearchFixtureWorkspace referenceSearch) : base(fixture)
   {
      _referenceSearch = referenceSearch;
   }

   private FindCallersTool _tool = null!;
   private FindSymbolsTool _findSymbols = null!;
   private SymbolLookupService _symbolLookup = null!;

   public override async ValueTask InitializeAsync()
   {
      _symbolLookup = new SymbolLookupService(Workspace);
      _tool = new FindCallersTool(Workspace, _symbolLookup);
      _findSymbols = new FindSymbolsTool(Workspace);
   }

   private LookupByPosition CreateLookup(string filePath, int line, int column) =>
      new() { FilePath = filePath, Line = line, Column = column };

   private async Task<ToolResult<FindCallersResponse>> FindCallersAsync(
      string relativePath, int line, int column, int maxResults = 50)
   {
      var filePath = GetAbsolutePath(relativePath);
      return await _tool.FindCallersAsync(
         CreateLookup(filePath, line, column),
         maxResults,
         cancellationToken: CT);
   }

   #region Success Cases

   [Fact]
   public async Task FindCallers_FindsUsages()
   {
      // Search for VirtualMethod which is called from derived classes
      var searchResult = await _findSymbols.FindSymbolsAsync(name: "VirtualMethod", kinds: [SymbolKindFilter.Method], maxResults: 10, cancellationToken: CT);
      var results = GetData(searchResult)["items"]?.AsArray();
      Assert.NotNull(results);
      Assert.True(results.Count > 0, "Should find VirtualMethod");

      // Get the AbstractBase version
      var symbol = results.FirstOrDefault(s =>
         s?.GetStringOrNull("containingType")?.Contains("AbstractBase") == true) ?? results[0];

      var location = symbol?["location"];
      var relativePath = location?.GetStringOrNull("filePath");
      Assert.NotNull(relativePath);
      var line = location?.GetIntOrNull("line") ?? 0;
      var col = location?.GetIntOrNull("column") ?? 0;

      var result = await FindCallersAsync(relativePath, line, col);
      AssertSuccess(result);

      var data = GetData(result);
      // symbol should be the method we searched for
      var symbolNode = data.GetObject("symbol");
      Assert.Equal("VirtualMethod", symbolNode.GetString("name"));
      // callers is an array - GetArray throws if missing, so no need for NotNull
      var callers = data.GetArray("callers");
      // VirtualMethod is called by ConcreteClass.VirtualMethod via base.VirtualMethod()
      Assert.Single(callers);
   }

   [Fact]
   public async Task FindCallers_OnProperty_FindsUsages()
   {
      // Search for Id property which may be used in the project
      var searchResult = await _findSymbols.FindSymbolsAsync(name: "Id", kinds: [SymbolKindFilter.Property], maxResults: 10, cancellationToken: CT);
      var results = GetData(searchResult)["items"]?.AsArray();
      Assert.NotNull(results);
      Assert.True(results.Count > 0, "Should find Id property");

      var symbol = results[0];
      var location = symbol?["location"];
      var relativePath = location?.GetStringOrNull("filePath");
      Assert.NotNull(relativePath);
      var line = location?.GetIntOrNull("line") ?? 0;
      var col = location?.GetIntOrNull("column") ?? 0;

      var result = await FindCallersAsync(relativePath, line, col);
      AssertSuccess(result);

      var data = GetData(result);
      // symbol should be the property we searched for
      var symbolNode = data.GetObject("symbol");
      Assert.Equal("Id", symbolNode.GetString("name"));
      // callers is an array - GetArray throws if missing
      var callers = data.GetArray("callers");
      // Id property may have callers depending on test fixtures
      Assert.NotNull(callers); // Keep for documentation that array exists
   }

   [Fact]
   public async Task FindCallers_ByName_ReturnsCallers()
   {
      // Use name-based lookup
      var result = await _tool.FindCallersAsync(
         new LookupByName { Name = "AbstractBase.VirtualMethod" },
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      // symbol should match what we searched for
      var symbolNode = data.GetObject("symbol");
      Assert.Equal("VirtualMethod", symbolNode.GetString("name"));
      // VirtualMethod is called by ConcreteClass.VirtualMethod via base.VirtualMethod()
      Assert.Equal(1, data.GetInt("totalCallers"));
   }

   [Fact]
   public async Task FindCallers_WithSummaryVerbosity_ReturnsCountOnly()
   {
      var result = await _tool.FindCallersAsync(
         new LookupByName { Name = "AbstractBase.VirtualMethod" },
         verbosity: ToolResultVerbosity.Summary,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      // symbol should match what we searched for
      var symbolNode = data.GetObject("symbol");
      Assert.Equal("VirtualMethod", symbolNode.GetString("name"));
      // VirtualMethod is called by ConcreteClass.VirtualMethod via base.VirtualMethod()
      Assert.Equal(1, data.GetInt("totalCallers"));
      // Summary verbosity should not include the callers list
      Assert.Null(data["callers"]);
   }

   #endregion

   #region Calls Through Another Member

   private const string CallerThroughFixture = "Types/CallerThrough.cs";

   private async Task<List<(string Caller, int Line, int Column, string? Through)>> FindCallerSitesAsync(string member)
   {
      var result = await _tool.FindCallersAsync(new LookupByName { Name = member, Project = "CoreTestProject" }, cancellationToken: CT);
      var callers = result.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers");
      Assert.Equal(callers.Count, result.Data.TotalCallers);
      Assert.All(callers, caller => Assert.Equal(GetCoreTestProjectPath(CallerThroughFixture), GetAbsolutePath(caller.Location.FilePath)));
      return
      [
         .. callers.Select(caller => (
            Describe(caller.CallingSymbol),
            caller.Location.Line,
            caller.Location.Column,
            caller.Through is { } through ? Describe(through) : null)),
      ];

      // Names a member by its type and name, with the fixture's namespace left out.
      static string Describe(SymbolResponse? symbol)
      {
         const string Namespace = "CoreTestProject.Types.";
         var type = symbol?.ContainingType ?? "";
         return $"{(type.StartsWith(Namespace, StringComparison.Ordinal) ? type[Namespace.Length..] : type)}.{symbol?.Name}";
      }
   }

   /// <summary>
   /// Only a ref struct implements IThroughRefGreeter, so no value of the interface type can be a ThroughRefGreeter.
   /// </summary>
   [Fact]
   public async Task FindCallers_CallThroughAnInterfaceThatOnlyARefStructImplements_ListsTheCallThroughTheInterfaceMember()
   {
      var sites = await FindCallerSitesAsync("ThroughRefGreeter.RefGreet");

      Assert.Equivalent(
         new (string, int, int, string?)[]
         {
            ("ThroughRefGreeterCalls.RefGreetDirectly", 17, 71, null),
            ("ThroughRefGreeterCalls.RefGreetThroughInterface", 19, 89, "IThroughRefGreeter.RefGreet"),
         },
         sites,
         strict: true);
   }

   [Fact]
   public async Task FindCallers_VirtualMemberCalledThroughBaseByItsOverride_ListsTheBaseCallAndTheCallThroughTheOverride()
   {
      var sites = await FindCallerSitesAsync("ThroughShape.ShapeOutline");

      Assert.Equivalent(
         new (string, int, int, string?)[]
         {
            ("ThroughCircle.ShapeOutline", 29, 50, null),
            ("ThroughShapeCalls.OutlineOfShape", 34, 69, null),
            ("ThroughShapeCalls.OutlineOfCircle", 36, 73, "ThroughCircle.ShapeOutline"),
         },
         sites,
         strict: true);
   }

   /// <summary>
   /// The override's base.ShapeOutline() binds to ThroughShape.ShapeOutline, so it runs only that member.
   /// </summary>
   [Fact]
   public async Task FindCallers_OverrideThatCallsItsBaseMember_DoesNotListTheBaseCall()
   {
      var sites = await FindCallerSitesAsync("ThroughCircle.ShapeOutline");

      Assert.Equivalent(
         new (string, int, int, string?)[]
         {
            ("ThroughShapeCalls.OutlineOfCircle", 36, 73, null),
            ("ThroughShapeCalls.OutlineOfShape", 34, 69, "ThroughShape.ShapeOutline"),
         },
         sites,
         strict: true);
   }

   /// <summary>
   /// Roslyn's own caller search lists the call of the hiding ThroughCaptionDerived.HiddenCaption for
   /// ThroughCaptionBase.HiddenCaption, which no class overrides.
   /// </summary>
   [Fact]
   public async Task FindCallers_MemberHiddenWithNew_DoesNotListTheCallOfTheHidingMember()
   {
      var solution = Workspace.EnsureSolutionLoaded();
      var project = solution.Projects.Single(candidate => candidate.Name == "CoreTestProject");
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var hidden = Assert.Single(compilation.GetTypeByMetadataName("CoreTestProject.Types.ThroughCaptionBase")?.GetMembers("HiddenCaption") ?? []);
      var roslynCallers = await Microsoft.CodeAnalysis.FindSymbols.SymbolFinder.FindCallersAsync(hidden, solution, CT);

      var sites = await FindCallerSitesAsync("ThroughCaptionBase.HiddenCaption");
      var hidingSites = await FindCallerSitesAsync("ThroughCaptionDerived.HiddenCaption");

      Assert.Equivalent(
         new[] { "CaptionOfBase", "CaptionOfDerived" },
         roslynCallers.Select(caller => caller.CallingSymbol.Name),
         strict: true);
      Assert.Equal(new (string, int, int, string?)[] { ("ThroughCaptionCalls.CaptionOfBase", 53, 78, null) }, sites);
      Assert.Equal(new (string, int, int, string?)[] { ("ThroughCaptionCalls.CaptionOfDerived", 55, 84, null) }, hidingSites);
   }

   #endregion

   #region Delegate Invoke

   private const string DelegateInvokeFixture = "DelegateInvokeCallers.cs";

   private async Task<List<(string Caller, string File, int Line, int Column, string? Through)>> FindReferenceSearchCallersAsync(SymbolLookup lookup, string name = "Invoke")
   {
      var tool = new FindCallersTool(_referenceSearch.Workspace, new SymbolLookupService(_referenceSearch.Workspace));
      var result = await tool.FindCallersAsync(lookup, maxResults: 1000, cancellationToken: CT);
      var callers = result.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers");
      Assert.Equal(name, result.Data.Symbol.Name);
      Assert.Equal(callers.Count, result.Data.TotalCallers);
      return
      [
         .. callers.Select(caller => (
            $"{caller.CallingSymbol?.ContainingType}.{caller.CallingSymbol?.Name}".Replace("ReferenceSearchTestProject.", ""),
            caller.Location.FilePath,
            caller.Location.Line,
            caller.Location.Column,
            caller.Through is { } through ? $"{through.ContainingType}.{through.Name}".Replace("ReferenceSearchTestProject.", "") : null)),
      ];
   }

   /// <summary>
   /// The fixture also names the delegate types without invoking them: in local declarations, a cast, a typeof, a generic
   /// argument, member declarations, a delegate creation and method group conversions.
   /// </summary>
   [Theory]
   [InlineData("InvokedCallback.Invoke")]
   [InlineData("InvokedFactory<T>.Invoke")]
   public async Task FindCallers_SourceDelegateInvoke_ListsOnlyTheInvocations(string member)
   {
      (string, string, int, int, string?)[] expected = member switch
      {
         "InvokedCallback.Invoke" =>
         [
            ("InvokedNotifier.Raise", DelegateInvokeFixture, 15, 44, null),
            ("InvokedNotifier.RaiseDirectly", DelegateInvokeFixture, 17, 72, null),
            ("InvokedCallbackUses.Calls", DelegateInvokeFixture, 32, 15, null),
            ("InvokedCallbackUses.Calls", DelegateInvokeFixture, 32, 30, null),
            ("InvokedCallbackUses.Calls", DelegateInvokeFixture, 32, 50, null),
            ("InvokedCallbackUses.Field", DelegateInvokeFixture, 34, 75, null),
         ],
         "InvokedFactory<T>.Invoke" =>
         [
            ("InvokedCallbackUses.Generic", DelegateInvokeFixture, 37, 12, null),
            ("InvokedCallbackUses.Generic", DelegateInvokeFixture, 37, 35, null),
         ],
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };

      var callers = await FindReferenceSearchCallersAsync(new LookupByName { Name = member });

      Assert.Equivalent(expected, callers, strict: true);
   }

   /// <summary>
   /// Func&lt;TResult&gt;.Invoke comes from metadata and is looked up at an explicit call. The expected sites outside the
   /// fixture file are the invocations that the compiler binds to it in each file of the project.
   /// </summary>
   [Fact]
   public async Task FindCallers_MetadataDelegateInvoke_ListsOnlyTheInvocations()
   {
      var callers = await FindReferenceSearchCallersAsync(
         new LookupByPosition { FilePath = _referenceSearch.GetPath(DelegateInvokeFixture), Line = 32, Column = 82 });

      Assert.Equivalent(
         new (string, string, int, int, string?)[]
         {
            ("InvokedCallbackUses.Calls", DelegateInvokeFixture, 32, 72, null),
            ("InvokedCallbackUses.Calls", DelegateInvokeFixture, 32, 82, null),
            ("InvokedCallbackUses.Calls", DelegateInvokeFixture, 32, 105, null),
         },
         callers.Where(caller => caller.File == DelegateInvokeFixture),
         strict: true);
      Assert.All(callers, caller => Assert.Null(caller.Through));
      var invocations = await FindFuncInvocationsAsync(_referenceSearch.Workspace.EnsureSolutionLoaded());
      Assert.Contains((DelegateInvokeFixture, 32, 105), invocations);
      Assert.Equal(invocations.Order(), callers.Select(caller => (caller.File, caller.Line, caller.Column)).Order());
   }

   /// <summary>
   /// Returns the invocations of Func&lt;TResult&gt;.Invoke in the solution, each at the name of an explicit Invoke or at
   /// the open parenthesis of an invocation that leaves the name out.
   /// </summary>
   private async Task<List<(string File, int Line, int Column)>> FindFuncInvocationsAsync(Solution solution)
   {
      var sites = new HashSet<(string File, int Line, int Column)>();
      foreach (var document in solution.Projects.SelectMany(project => project.Documents))
      {
         var model = await document.GetSemanticModelAsync(CT) ?? throw new InvalidOperationException("The fixture compiles");
         var root = await model.SyntaxTree.GetRootAsync(CT);
         foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
         {
            if (model.GetSymbolInfo(invocation, CT).Symbol is not IMethodSymbol invoked
               || invoked.OriginalDefinition.GetDocumentationCommentId() != "M:System.Func`1.Invoke")
               continue;

            var site = invocation.Expression switch
            {
               MemberAccessExpressionSyntax access when model.GetSymbolInfo(access, CT).Symbol is IMethodSymbol => access.Name.GetLocation(),
               MemberBindingExpressionSyntax binding when model.GetSymbolInfo(binding, CT).Symbol is IMethodSymbol => binding.Name.GetLocation(),
               _ => invocation.ArgumentList.OpenParenToken.GetLocation(),
            };
            var start = site.GetLineSpan().StartLinePosition;
            sites.Add((Path.GetFileName(document.FilePath ?? ""), start.Line + 1, start.Character + 1));
         }
      }

      return [.. sites];
   }

   private const string DelegateConstructorFixture = "DelegateConstructorCallers.cs";

   private const string TargetTypedDelegateFixture = "TargetTypedDelegateCreations.cs";

   /// <summary>
   /// Roslyn's caller search reports each use of a delegate's constructor under the delegate type, with the code that
   /// only names the type, and does not report a creation with a target-typed new. CreatedCallbackUses also converts a
   /// method group and a cast method group to the delegate. TypedCallbackUses creates TypedCallback only with a
   /// target-typed new, in field and property initializers too.
   /// </summary>
   [Theory]
   [InlineData("CreatedCallback")]
   [InlineData("CreatedThing")]
   [InlineData("TypedCallback")]
   public async Task FindCallers_DelegateConstructor_ListsEachCreationWrittenWithNewLikeAClassConstructor(string type)
   {
      (string, string, int, int, string?)[] expected = type switch
      {
         "CreatedCallback" =>
         [
            ("CreatedCallbackUses.Create", DelegateConstructorFixture, 22, 25, null),
            ("CreatedCallbackUses.Create", DelegateConstructorFixture, 24, 24, null),
            ("CreatedCallbackUses.Create", DelegateConstructorFixture, 25, 31, null),
            ("CreatedCallbackUses.Create", DelegateConstructorFixture, 26, 24, null),
         ],
         "CreatedThing" =>
         [
            ("CreatedCallbackUses.Things", DelegateConstructorFixture, 34, 23, null),
            ("CreatedCallbackUses.Things", DelegateConstructorFixture, 35, 28, null),
         ],
         "TypedCallback" =>
         [
            ("TypedCallbackUses.Field", TargetTypedDelegateFixture, 11, 50, null),
            ("TypedCallbackUses.Property", TargetTypedDelegateFixture, 13, 52, null),
            ("TypedCallbackUses.Make", TargetTypedDelegateFixture, 21, 42, null),
            ("TypedCallbackUses.Pass", TargetTypedDelegateFixture, 25, 23, null),
            ("TypedCallbackUses.Pass", TargetTypedDelegateFixture, 26, 30, null),
            ("TypedCallbackUses.Pass", TargetTypedDelegateFixture, 27, 39, null),
            ("TypedCallbackUses.Pass", TargetTypedDelegateFixture, 28, 54, null),
         ],
         _ => throw new InvalidOperationException($"Unexpected type: {type}"),
      };

      var callers = await FindReferenceSearchCallersAsync(new LookupByName { Name = $"{type}..ctor" }, ".ctor");

      Assert.Equivalent(expected, callers, strict: true);
   }

   #endregion

   #region Events

   private const string EventFixture = "EventCallerUses.cs";

   /// <summary>
   /// Lamp.Dimmed is a field-like event that its class subscribes to, unsubscribes from and raises with ?.Invoke and
   /// with a call. Switchboard.Flipped has custom accessors. HarborBeacon.Flashed overrides the virtual Beacon.Flashed,
   /// and Flare.Signaled implements ISignal.Signaled. Each class that declares a field-like event raises it.
   /// </summary>
   [Theory]
   [InlineData("Lamp.Dimmed")]
   [InlineData("Switchboard.Flipped")]
   [InlineData("Beacon.Flashed")]
   [InlineData("HarborBeacon.Flashed")]
   [InlineData("ISignal.Signaled")]
   [InlineData("Flare.Signaled")]
   public async Task FindCallers_Event_ListsEachSubscriptionUnsubscriptionAndRaise(string member)
   {
      (string, string, int, int, string?)[] expected = member switch
      {
         "Lamp.Dimmed" =>
         [
            ("Lamp.Wire", EventFixture, 11, 7, null),
            ("Lamp.Wire", EventFixture, 12, 7, null),
            ("Lamp.Dim", EventFixture, 17, 7, null),
            ("Lamp.Dim", EventFixture, 18, 7, null),
         ],
         "Switchboard.Flipped" =>
         [
            ("LampUses.Board", EventFixture, 65, 13, null),
            ("LampUses.Board", EventFixture, 66, 13, null),
         ],
         "Beacon.Flashed" =>
         [
            ("Beacon.Flash", EventFixture, 39, 36, null),
            ("HarborBeacon.FlashHarbor", EventFixture, 46, 42, "HarborBeacon.Flashed"),
            ("LampUses.Beacons", EventFixture, 71, 14, null),
            ("LampUses.Beacons", EventFixture, 72, 14, "HarborBeacon.Flashed"),
         ],
         "HarborBeacon.Flashed" =>
         [
            ("Beacon.Flash", EventFixture, 39, 36, "Beacon.Flashed"),
            ("HarborBeacon.FlashHarbor", EventFixture, 46, 42, null),
            ("LampUses.Beacons", EventFixture, 71, 14, "Beacon.Flashed"),
            ("LampUses.Beacons", EventFixture, 72, 14, null),
         ],
         "ISignal.Signaled" =>
         [
            ("Flare.Fire", EventFixture, 58, 35, "Flare.Signaled"),
            ("LampUses.Signals", EventFixture, 77, 14, null),
            ("LampUses.Signals", EventFixture, 78, 13, "Flare.Signaled"),
         ],
         "Flare.Signaled" =>
         [
            ("Flare.Fire", EventFixture, 58, 35, null),
            ("LampUses.Signals", EventFixture, 77, 14, "ISignal.Signaled"),
            ("LampUses.Signals", EventFixture, 78, 13, null),
         ],
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };

      var callers = await FindReferenceSearchCallersAsync(new LookupByName { Name = member }, member[(member.IndexOf('.') + 1)..]);

      Assert.Equivalent(expected, callers, strict: true);
   }

   /// <summary>
   /// The tool's description sends a caller who wants only the subscriptions or only the unsubscriptions to the accessor.
   /// </summary>
   [Theory]
   [InlineData("Lamp.add_Dimmed")]
   [InlineData("Lamp.remove_Dimmed")]
   [InlineData("Switchboard.add_Flipped")]
   [InlineData("Switchboard.remove_Flipped")]
   public async Task FindCallers_EventAccessor_ListsOnlyTheUsesThatRunIt(string member)
   {
      (string, string, int, int, string?)[] expected = member switch
      {
         "Lamp.add_Dimmed" => [("Lamp.Wire", EventFixture, 11, 7, null)],
         "Lamp.remove_Dimmed" => [("Lamp.Wire", EventFixture, 12, 7, null)],
         "Switchboard.add_Flipped" => [("LampUses.Board", EventFixture, 65, 13, null)],
         "Switchboard.remove_Flipped" => [("LampUses.Board", EventFixture, 66, 13, null)],
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };

      var callers = await FindReferenceSearchCallersAsync(new LookupByName { Name = member }, member[(member.IndexOf('.') + 1)..]);

      Assert.Equivalent(expected, callers, strict: true);
   }

   #endregion

   #region Site Order

   private const string EarlyUsesFixture = "SiteOrderEarlyUses.cs";
   private const string LateUsesFixture = "SiteOrderLateUses.cs";
   private const string TargetFixture = "SiteOrderTarget.cs";

   /// <summary>
   /// SiteOrderTarget.Touch implements ISiteOrderTarget.Touch. SiteOrderEarlyUses.Mixed calls it through the interface
   /// before it calls it directly.
   /// </summary>
   private static readonly (string, string, int, int, string?)[] TouchSitesInOrder =
   [
      ("SiteOrderEarlyUses.Mixed", EarlyUsesFixture, 8, 14, null),
      ("SiteOrderLateUses.Direct", LateUsesFixture, 9, 14, null),
      ("SiteOrderLateUses.Direct", LateUsesFixture, 10, 14, null),
      ("SiteOrderTarget.TouchAgain", TargetFixture, 12, 32, null),
      ("SiteOrderEarlyUses.Mixed", EarlyUsesFixture, 7, 34, "ISiteOrderTarget.Touch"),
      ("SiteOrderEarlyUses.Indirect", EarlyUsesFixture, 11, 67, "ISiteOrderTarget.Touch"),
      ("SiteOrderLateUses.Indirect", LateUsesFixture, 5, 67, "ISiteOrderTarget.Touch"),
   ];

   [Fact]
   public async Task FindCallers_DirectAndIndirectSites_ListsTheDirectSitesFirstEachGroupInFileAndPositionOrder()
   {
      var callers = await FindReferenceSearchCallersAsync(new LookupByName { Name = "SiteOrderTarget.Touch" }, "Touch");

      Assert.Equal(TouchSitesInOrder, callers);
   }

   [Fact]
   public async Task FindCallers_MaxResultsBelowTheTotal_ReturnsTheFirstSitesOfTheOrder()
   {
      var tool = new FindCallersTool(_referenceSearch.Workspace, new SymbolLookupService(_referenceSearch.Workspace));

      var result = await tool.FindCallersAsync(new LookupByName { Name = "SiteOrderTarget.Touch" }, maxResults: 5, cancellationToken: CT);

      Assert.Equal(7, result.Data.TotalCallers);
      Assert.Equal(
         TouchSitesInOrder.Take(5).Select(site => (site.Item2, site.Item3, site.Item4)),
         (result.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers"))
            .Select(caller => (caller.Location.FilePath, caller.Location.Line, caller.Location.Column)));
   }

   #endregion

   #region Error Cases

   [Fact]
   public async Task FindCallers_FileNotFound_ThrowsToolException()
   {
      await AssertThrowsToolExceptionAsync(
         () => _tool.FindCallersAsync(
            CreateLookup("nonexistent.cs", 1, 1),
            cancellationToken: CT),
         "FILE_NOT_IN_SOLUTION");
   }

   [Fact]
   public async Task FindCallers_OnNonCallableSymbol_ThrowsToolException()
   {
      // Search for a class instead of a method/property
      var searchResult = await _findSymbols.FindSymbolsAsync(name: "AbstractBase", kinds: [SymbolKindFilter.Class], maxResults: 5, cancellationToken: CT);
      var results = GetData(searchResult)["items"]?.AsArray();
      Assert.NotNull(results);
      Assert.True(results.Count > 0, "Should find AbstractBase class");

      var symbol = results[0];
      var location = symbol?["location"];
      var relativePath = location?.GetStringOrNull("filePath");
      Assert.NotNull(relativePath);
      var line = location?.GetIntOrNull("line") ?? 0;
      var col = location?.GetIntOrNull("column") ?? 0;

      await AssertThrowsToolExceptionAsync(
         () => FindCallersAsync(relativePath, line, col),
         ErrorCodes.WrongSymbolKind);
   }

   #endregion
}
