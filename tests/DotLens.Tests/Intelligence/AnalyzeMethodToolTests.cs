using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tests.Integration;
using DotLens.Tools.Intelligence;
using Xunit;

namespace DotLens.Tests.Intelligence;

[Collection("TestFixtures")]
public class AnalyzeMethodToolTests : TestFixtureTestBase, IClassFixture<ReferenceSearchFixtureWorkspace>
{
   private readonly ReferenceSearchFixtureWorkspace _referenceSearch;

   public AnalyzeMethodToolTests(TestFixturesCollectionFixture fixture, ReferenceSearchFixtureWorkspace referenceSearch) : base(fixture)
   {
      _referenceSearch = referenceSearch;
   }

   private AnalyzeMethodTool _tool = null!;

   public override async ValueTask InitializeAsync()
   {
      var symbolLookup = new SymbolLookupService(Workspace);
      _tool = new AnalyzeMethodTool(Workspace, symbolLookup);
   }

   private static LookupByName ByName(string name) => new() { Name = name };

   [Fact]
   public async Task AnalyzeMethod_ByName_ReturnsSignatureAndCallers()
   {
      var result = await _tool.AnalyzeMethodAsync(
         ByName("SampleClass.Calculate"),
         includeCalls: IncludeCalls.Incoming,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      Assert.Equal("Calculate", data.GetStringOrNull("methodName"));
      Assert.Equal("CoreTestProject.Types.SampleClass", data.GetStringOrNull("typeName"));

      Assert.Equal("public int Calculate(int a, int b)", data.GetString("signature"));

      // Calculate has no callers in the test fixtures
      Assert.Equal(0, data.GetInt("callerCount"));
      // location should point to the method definition in Classes.cs
      var location = data.GetObject("location");
      Assert.Contains("Classes.cs", location.GetString("filePath"));
      Assert.True(location.GetInt("line") > 0, "Location should have positive line number");
   }

   [Fact]
   public async Task AnalyzeMethod_WithAsyncMethod_SignatureContainsTaskReturnType()
   {
      var result = await _tool.AnalyzeMethodAsync(
         ByName("AsyncService.DoWorkAsync"),
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      Assert.Equal("DoWorkAsync", data.GetStringOrNull("methodName"));
      // Async keyword is implementation detail, not in signature - just the return type
      Assert.Equal("public Task DoWorkAsync()", data.GetString("signature"));
   }

   [Fact]
   public async Task AnalyzeMethod_WithOutgoingCalls_ReturnsOutgoingCallInfo()
   {
      // Calculate is a simple method with no outgoing calls (just returns a + b)
      var result = await _tool.AnalyzeMethodAsync(
         ByName("SampleClass.Calculate"),
         includeCalls: IncludeCalls.Outgoing,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);

      // Calculate has no outgoing calls (just returns a + b)
      Assert.Equal(0, data.GetInt("outgoingCallCount"));
      var outgoingCalls = data.GetArray("outgoingCalls");
      Assert.Empty(outgoingCalls);
   }

   [Fact]
   public async Task AnalyzeMethod_SummaryVerbosity_ReturnsCountsOnly()
   {
      var result = await _tool.AnalyzeMethodAsync(
         ByName("SampleClass.Calculate"),
         includeCalls: IncludeCalls.Both,
         verbosity: ToolResultVerbosity.Summary,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      // Summary should have counts but no detailed lists
      // Calculate has no callers and no outgoing calls
      Assert.Equal(0, data.GetInt("callerCount"));
      Assert.Equal(0, data.GetInt("outgoingCallCount"));
      Assert.Null(data["callers"]);
      Assert.Null(data["outgoingCalls"]);
   }

   [Fact]
   public async Task AnalyzeMethod_CompactVerbosity_ReturnsDetailedLists()
   {
      var result = await _tool.AnalyzeMethodAsync(
         ByName("SampleClass.Calculate"),
         includeCalls: IncludeCalls.Both,
         verbosity: ToolResultVerbosity.Compact,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      // Compact should have all details (counts and arrays)
      // Calculate has no callers and no outgoing calls
      Assert.Equal(0, data.GetInt("callerCount"));
      Assert.Equal(0, data.GetInt("outgoingCallCount"));
      // Arrays should be present but empty
      Assert.Empty(data.GetArray("callers"));
      Assert.Empty(data.GetArray("outgoingCalls"));
   }

   [Fact]
   public async Task AnalyzeMethod_IncludeCallsNone_ReturnsNoCallInfo()
   {
      var result = await _tool.AnalyzeMethodAsync(
         ByName("SampleClass.Calculate"),
         includeCalls: IncludeCalls.None,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      Assert.Null(data["callerCount"]);
      Assert.Null(data["callers"]);
      Assert.Null(data["outgoingCallCount"]);
      Assert.Null(data["outgoingCalls"]);
   }

   [Fact]
   public async Task AnalyzeMethod_StaticMethod_SignatureContainsStatic()
   {
      var result = await _tool.AnalyzeMethodAsync(
         ByName("SampleClass.Create"),
         includeCalls: IncludeCalls.Outgoing,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);

      Assert.Equal("Create", data.GetStringOrNull("methodName"));
      Assert.Equal("CoreTestProject.Types.SampleClass", data.GetStringOrNull("typeName"));

      Assert.Equal("public static SampleClass Create(int id)", data.GetString("signature"));

      // Create calls exactly one constructor: new(id)
      Assert.Equal(1, data.GetInt("outgoingCallCount"));
   }

   [Fact]
   public async Task AnalyzeMethod_CallThroughAnInterfaceMember_ListsEachImplementationThroughTheInterfaceMember()
   {
      var result = await _tool.AnalyzeMethodAsync(
         new LookupByName { Name = "OutboundCalls.GreetThroughInterface", Project = "CoreTestProject" },
         includeCalls: IncludeCalls.Outgoing,
         cancellationToken: CT);

      var calls = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists the calls");
      Assert.Equal(4, result.Data.OutgoingCallCount);
      Assert.Equal(
         [
            ("CoreTestProject.Calls.IOutboundGreeter", "Greet", 48, 84, OutgoingCallKind.Explicit, null),
            ("CoreTestProject.Calls.OutboundLoudGreeter", "Greet", 48, 84, OutgoingCallKind.Explicit, "CoreTestProject.Calls.IOutboundGreeter.Greet"),
            ("CoreTestProject.Calls.OutboundLouderGreeter", "Greet", 48, 84, OutgoingCallKind.Explicit, "CoreTestProject.Calls.IOutboundGreeter.Greet"),
            ("CoreTestProject.Calls.OutboundPlainGreeter", "Greet", 48, 84, OutgoingCallKind.Explicit, "CoreTestProject.Calls.IOutboundGreeter.Greet"),
         ],
         calls.Select(call => (
            call.Symbol.ContainingType,
            call.Symbol.Name,
            call.CallSite.Line,
            call.CallSite.Column,
            call.Kind,
            call.Through is { } through ? $"{through.ContainingType}.{through.Name}" : null)));
   }

   [Fact]
   public async Task AnalyzeMethod_MethodNotFound_ThrowsToolException()
   {
      var ex = await Assert.ThrowsAsync<DotLens.Infrastructure.ToolException>(() =>
         _tool.AnalyzeMethodAsync(
            ByName("SampleClass.NonExistentMethod"),
            cancellationToken: CT));

      Assert.Equal(DotLens.Infrastructure.ErrorCodes.SymbolNotFound, ex.Code);
   }

   private const string DelegateConstructorFixture = "DelegateConstructorCallers.cs";

   /// <summary>
   /// Roslyn's reference search reports each use of a delegate's constructor under the delegate type, with the code that
   /// only names the type, and does not report the creation with a target-typed new. The fixture also converts a method
   /// group and a cast method group to the delegate. The class constructor of CreatedThing is the reference answer.
   /// maxIncomingCalls is the number of creations, so a type site listed before a creation would push that creation out.
   /// </summary>
   [Theory]
   [InlineData("CreatedCallback")]
   [InlineData("CreatedThing")]
   public async Task AnalyzeMethod_DelegateConstructor_ListsEachCreationWrittenWithNewLikeAClassConstructor(string type)
   {
      (string, int, int)[] expected = type switch
      {
         "CreatedCallback" =>
         [
            (DelegateConstructorFixture, 22, 25),
            (DelegateConstructorFixture, 24, 24),
            (DelegateConstructorFixture, 25, 31),
            (DelegateConstructorFixture, 26, 24),
         ],
         "CreatedThing" =>
         [
            (DelegateConstructorFixture, 34, 23),
            (DelegateConstructorFixture, 35, 28),
         ],
         _ => throw new InvalidOperationException($"Unexpected type: {type}"),
      };
      var tool = new AnalyzeMethodTool(_referenceSearch.Workspace, new SymbolLookupService(_referenceSearch.Workspace));

      var result = await tool.AnalyzeMethodAsync(new LookupByName { Name = $"{type}..ctor" }, maxIncomingCalls: expected.Length, cancellationToken: CT);

      var callers = result.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists the callers");
      Assert.Equal(($"ReferenceSearchTestProject.{type}", ".ctor", expected.Length), (result.Data.TypeName, result.Data.MethodName, result.Data.CallerCount));
      Assert.Equivalent(expected, callers.Select(caller => (Path.GetFileName(caller.FilePath), caller.Line, caller.Column)), strict: true);
   }

   [Fact]
   public async Task AnalyzeMethod_DelegateConstructorInSummary_CountsOnlyTheCreations()
   {
      var tool = new AnalyzeMethodTool(_referenceSearch.Workspace, new SymbolLookupService(_referenceSearch.Workspace));

      var result = await tool.AnalyzeMethodAsync(
         new LookupByName { Name = "CreatedCallback..ctor" },
         verbosity: ToolResultVerbosity.Summary,
         cancellationToken: CT);

      Assert.Equal((".ctor", 4), (result.Data.MethodName, result.Data.CallerCount));
      Assert.Null(result.Data.Callers);
   }

   /// <summary>
   /// Roslyn's reference search cascades from a delegate's BeginInvoke and EndInvoke to the delegate type too, and the
   /// fixture calls neither.
   /// </summary>
   [Theory]
   [InlineData("BeginInvoke")]
   [InlineData("EndInvoke")]
   public async Task AnalyzeMethod_DelegateAsyncInvoke_ListsNoCodeThatNamesTheType(string method)
   {
      var tool = new AnalyzeMethodTool(_referenceSearch.Workspace, new SymbolLookupService(_referenceSearch.Workspace));

      var result = await tool.AnalyzeMethodAsync(new LookupByName { Name = $"CreatedCallback.{method}" }, cancellationToken: CT);

      Assert.Equal((method, 0), (result.Data.MethodName, result.Data.CallerCount));
      Assert.Equal([], result.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists the callers"));
   }
}
