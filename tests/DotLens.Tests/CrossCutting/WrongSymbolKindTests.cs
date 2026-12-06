using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tests.Integration;
using DotLens.Tools.Analysis;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Navigation;
using DotLens.Tools.Search;
using Xunit;

namespace DotLens.Tests.CrossCutting;

/// <summary>
/// Covers the WRONG_SYMBOL_KIND error of each read-only tool that accepts only some kinds of symbol, when its lookup
/// finds a symbol of another kind by position and by name.
/// </summary>
/// <remarks>
/// The symbols come from Types/EventOverrides.cs: the event ConcreteEventSource.StateChanged at 31:40, the class
/// ConcreteEventSource at 28:14 and the interface IEventSource at 6:18.
/// </remarks>
[Collection("TestFixtures")]
public class WrongSymbolKindTests : TestFixtureTestBase, IClassFixture<ReferenceSearchFixtureWorkspace>
{
   private const string Event = "ConcreteEventSource.StateChanged";
   private const string Class = "ConcreteEventSource";
   private const string Interface = "IEventSource";

   private readonly ReferenceSearchFixtureWorkspace _referenceSearch;
   private SymbolLookupService _lookup = null!;
   private string _file = null!;

   public WrongSymbolKindTests(TestFixturesCollectionFixture fixture, ReferenceSearchFixtureWorkspace referenceSearch) : base(fixture)
   {
      _referenceSearch = referenceSearch;
   }

   public override ValueTask InitializeAsync()
   {
      _lookup = new SymbolLookupService(Workspace);
      _file = GetCoreTestProjectPath("Types/EventOverrides.cs");
      return ValueTask.CompletedTask;
   }

   /// <summary>
   /// find_callers accepts an event, so the event that the other tools reject has callers: the raise in its own class,
   /// and the raise at 21:7 through the virtual event that it overrides.
   ///
   /// The raise at 21:7 loads the base declaration's own backing field, so handlers added through the override never
   /// run on it. That site is an over-report, which the permissive rule for caller analysis accepts.
   /// </summary>
   [Fact]
   public async Task FindCallers_Event_ListsTheRaises()
   {
      var tool = new FindCallersTool(Workspace, _lookup);

      foreach (var target in new SymbolLookup[] { At(31, 40), new LookupByName { Name = Event } })
      {
         var result = await tool.FindCallersAsync(target, cancellationToken: CT);

         var callers = result.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers");
         Assert.Equal(("StateChanged", 2), (result.Data.Symbol.Name, result.Data.TotalCallers));
         Assert.Equivalent(
            new (string, int, int, string?)[]
            {
               ("EventSourceBase.OnStateChanged", 21, 7, "EventSourceBase.StateChanged"),
               ("ConcreteEventSource.OnStateChanged", 41, 7, null),
            },
            callers.Select(caller => (
               $"{caller.CallingSymbol?.ContainingType}.{caller.CallingSymbol?.Name}".Replace("CoreTestProject.Types.", ""),
               caller.Location.Line,
               caller.Location.Column,
               caller.Through is { } through ? $"{through.ContainingType}.{through.Name}".Replace("CoreTestProject.Types.", "") : null)),
            strict: true);
      }
   }

   [Fact]
   public async Task FindOverrides_Class_ReportsWrongSymbolKind()
   {
      var tool = new FindOverridesTool(Workspace, _lookup);

      await AssertClassRejectedAsync(target => tool.FindOverridesAsync(target, cancellationToken: CT), "a method, property or event");
   }

   [Fact]
   public async Task FindBaseMember_Class_ReportsWrongSymbolKind()
   {
      var tool = new FindBaseMemberTool(Workspace, _lookup);

      await AssertClassRejectedAsync(target => tool.FindBaseMemberAsync(target, cancellationToken: CT), "a method, property or event");
   }

   [Fact]
   public async Task GetMethodSource_Event_ReportsWrongSymbolKind()
   {
      var tool = new GetMethodSourceTool(Workspace, _lookup);

      await AssertEventRejectedAsync(target => tool.GetMethodSourceAsync(target, cancellationToken: CT), "a callable method");
   }

   [Fact]
   public async Task AnalyzeMethod_Event_ReportsWrongSymbolKind()
   {
      var tool = new AnalyzeMethodTool(Workspace, _lookup);

      await AssertEventRejectedAsync(target => tool.AnalyzeMethodAsync(target, cancellationToken: CT), "a callable method");
   }

   /// <summary>
   /// A delegate's Invoke is a method of the kind that <see cref="DotLens.Tools.Shared.LookupFilters.CallableMethod"/> leaves out.
   /// </summary>
   [Fact]
   public async Task AnalyzeMethod_DelegateInvoke_ReportsWrongSymbolKind()
   {
      var tool = new AnalyzeMethodTool(_referenceSearch.Workspace, new SymbolLookupService(_referenceSearch.Workspace));

      var ex = await Assert.ThrowsAsync<ToolException>(() => tool.AnalyzeMethodAsync(new LookupByName { Name = "InvokedCallback.Invoke" }, cancellationToken: CT));

      Assert.Equal(
         (ErrorCodes.WrongSymbolKind, "Expected a callable method, but the symbol named 'InvokedCallback.Invoke' is the method 'InvokedCallback.Invoke(int)'"),
         (ex.Code, ex.Message));
   }

   [Fact]
   public async Task GetMethodInfo_Event_ReportsWrongSymbolKind()
   {
      var tool = new GetMethodInfoTool(Workspace, _lookup);

      await AssertEventRejectedAsync(target => tool.GetMethodInfoAsync(target, cancellationToken: CT), "a callable method");
   }

   [Fact]
   public async Task GetComplexityMetrics_Event_ReportsWrongSymbolKind()
   {
      var tool = new GetComplexityMetricsTool(Workspace, _lookup);

      await AssertEventRejectedAsync(
         target => tool.GetComplexityMetricsAsync(new ComplexityTargetMethod { Method = target }, cancellationToken: CT),
         "a callable method");
   }

   [Fact]
   public async Task AnalyzeDataFlow_Event_ReportsWrongSymbolKind()
   {
      var tool = new AnalyzeDataFlowTool(Workspace, _lookup);

      await AssertEventRejectedAsync(target => tool.AnalyzeDataFlowAsync(new DataFlowTargetByMethod { Method = target }, CT), "a method");
   }

   [Fact]
   public async Task AnalyzeControlFlow_Event_ReportsWrongSymbolKind()
   {
      var tool = new AnalyzeControlFlowTool(Workspace, _lookup);

      await AssertEventRejectedAsync(target => tool.AnalyzeControlFlowAsync(new ControlFlowTargetByMethod { Method = target }, CT), "a method");
   }

   [Fact]
   public async Task GetTypeOverview_Event_ReportsWrongSymbolKind()
   {
      var tool = new GetTypeOverviewTool(Workspace, _lookup);

      await AssertEventRejectedAsync(target => tool.GetTypeOverviewAsync(target, cancellationToken: CT), "a type");
   }

   [Fact]
   public async Task GetTypeMembers_Event_ReportsWrongSymbolKind()
   {
      var tool = new GetTypeMembersTool(Workspace, _lookup);

      await AssertEventRejectedAsync(target => tool.GetTypeMembersAsync(target, cancellationToken: CT), "a type");
   }

   [Fact]
   public async Task GetInstantiationOptions_Event_ReportsWrongSymbolKind()
   {
      var tool = new GetInstantiationOptionsTool(_lookup);

      await AssertEventRejectedAsync(target => tool.GetInstantiationOptionsAsync(target, cancellationToken: CT), "a type");
   }

   [Fact]
   public async Task GetMissingMembers_Interface_ReportsWrongSymbolKind()
   {
      var tool = new GetMissingMembersTool(Workspace, _lookup);

      await AssertInterfaceRejectedAsync(target => tool.GetMissingMembersAsync(target, cancellationToken: CT), "a class or struct");
   }

   [Fact]
   public async Task FindImplementations_Event_ReportsWrongSymbolKind()
   {
      var tool = new FindImplementationsTool(Workspace, _lookup);

      await AssertEventRejectedAsync(target => tool.FindImplementationsAsync(target, cancellationToken: CT), "a type");
   }

   [Fact]
   public async Task GetDerivedTypes_Event_ReportsWrongSymbolKind()
   {
      var tool = new GetDerivedTypesTool(Workspace, _lookup);

      await AssertEventRejectedAsync(target => tool.GetDerivedTypesAsync(target, cancellationToken: CT), "a type");
   }

   [Fact]
   public async Task GetTypeHierarchy_Event_ReportsWrongSymbolKind()
   {
      var tool = new GetTypeHierarchyTool(Workspace, _lookup);

      await AssertEventRejectedAsync(target => tool.GetTypeHierarchyAsync(target, cancellationToken: CT), "a type");
   }

   /// <summary>
   /// get_outgoing_calls looks up a position's enclosing method, so only its name lookup can find a symbol of another kind.
   /// </summary>
   [Fact]
   public async Task GetOutgoingCalls_EventByName_ReportsWrongSymbolKind()
   {
      var tool = new GetOutgoingCallsTool(Workspace, _lookup);

      var ex = await Assert.ThrowsAsync<ToolException>(() => tool.GetOutgoingCallsAsync(new LookupByName { Name = Event }, cancellationToken: CT));

      Assert.Equal(
         (ErrorCodes.WrongSymbolKind, $"Expected a method, but the symbol named '{Event}' is the event '{Event}'"),
         (ex.Code, ex.Message));
   }

   [Fact]
   public async Task GetOutgoingCalls_PositionOutsideMethods_ReportsNoEnclosingMethod()
   {
      var tool = new GetOutgoingCallsTool(Workspace, _lookup);

      var ex = await Assert.ThrowsAsync<ToolException>(() => tool.GetOutgoingCallsAsync(At(31, 40), cancellationToken: CT));

      Assert.Equal((ErrorCodes.SymbolNotFound, $"No enclosing method found at {_file}:31:40"), (ex.Code, ex.Message));
   }

   [Fact]
   public async Task GetTypeMembersBatch_EventName_ReportsWrongSymbolKindForItsEntry()
   {
      var tool = new GetTypeMembersBatchTool(Workspace, _lookup);

      var result = await tool.GetTypeMembersBatchAsync([Event, Class], cancellationToken: CT);

      Assert.Equal(["CoreTestProject.Types.ConcreteEventSource"], result.Data.Results.Select(type => type.TypeName));
      var error = Assert.Single(result.Data.Errors);
      Assert.Equal((Event, $"Expected a type, but the symbol named '{Event}' is the event '{Event}'"), (error.TypeName, error.Error));
   }

   private Task AssertEventRejectedAsync(Func<SymbolLookup, Task> call, string expected) =>
      AssertRejectedAsync(call, expected, At(31, 40), Event, $"the event '{Event}'");

   private Task AssertClassRejectedAsync(Func<SymbolLookup, Task> call, string expected) =>
      AssertRejectedAsync(call, expected, At(28, 14), Class, $"the class '{Class}'");

   private Task AssertInterfaceRejectedAsync(Func<SymbolLookup, Task> call, string expected) =>
      AssertRejectedAsync(call, expected, At(6, 18), Interface, $"the interface '{Interface}'");

   private static async Task AssertRejectedAsync(Func<SymbolLookup, Task> call, string expected, LookupByPosition position, string name, string found)
   {
      var byPosition = await Assert.ThrowsAsync<ToolException>(() => call(position));
      var byName = await Assert.ThrowsAsync<ToolException>(() => call(new LookupByName { Name = name }));

      Assert.Equal(
         (ErrorCodes.WrongSymbolKind, $"Expected {expected}, but the symbol at {position.FilePath}:{position.Line}:{position.Column} is {found}"),
         (byPosition.Code, byPosition.Message));
      Assert.Equal(
         (ErrorCodes.WrongSymbolKind, $"Expected {expected}, but the symbol named '{name}' is {found}"),
         (byName.Code, byName.Message));
   }

   private LookupByPosition At(int line, int column) => new() { FilePath = _file, Line = line, Column = column };
}
