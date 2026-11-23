using DotLens.Infrastructure;
using DotLens.Infrastructure.Results;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers the calls that get_outgoing_calls and analyze_method list for a method, with their kinds, on a project with
/// two targets.
/// </summary>
public class OutgoingCallsParityTests : IClassFixture<ReferenceSearchFixtureWorkspace>
{
   private const string Fixture = "OutgoingCallsParity.cs";

   private readonly ReferenceSearchFixtureWorkspace _fixture;

   public OutgoingCallsParityTests(ReferenceSearchFixtureWorkspace fixture)
   {
      _fixture = fixture;
   }

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   /// <summary>
   /// The calls of each fixture method, by the name or position that the tests look it up with, each as the callee's
   /// type and name, the site's line and column, and the kind.
   /// </summary>
   private static readonly Dictionary<string, (string Callee, int Line, int Column, OutgoingCallKind Kind)[]> ExpectedCalls = new()
   {
      ["ParityUses.Loop"] =
      [
         ("ParitySequence.GetEnumerator", 296, 7, OutgoingCallKind.ForEach),
         ("ParityEnumerator.MoveNext", 296, 7, OutgoingCallKind.ForEach),
         ("ParityEnumerator.Current", 296, 7, OutgoingCallKind.ForEach),
         ("ParityEnumerator.Dispose", 296, 7, OutgoingCallKind.ForEach),
      ],
      ["ParityUses.Await"] =
      [
         ("ParityAwaitable.GetAwaiter", 301, 70, OutgoingCallKind.Await),
         ("ParityAwaiter.IsCompleted", 301, 70, OutgoingCallKind.Await),
         ("ParityAwaiter.GetResult", 301, 70, OutgoingCallKind.Await),
         ("ParityAwaiter.OnCompleted", 301, 70, OutgoingCallKind.Await),
      ],
      ["ParityUses.AsyncLoop"] =
      [
         ("ParityAsyncEnumerator.Current", 306, 7, OutgoingCallKind.ForEach),
         ("ParityAsyncSequence.GetAsyncEnumerator", 306, 7, OutgoingCallKind.ForEach),
         ("ParityAsyncEnumerator.MoveNextAsync", 306, 7, OutgoingCallKind.ForEach),
         ("ParityAsyncEnumerator.DisposeAsync", 306, 7, OutgoingCallKind.ForEach),
         ("ParityStep.GetAwaiter", 306, 7, OutgoingCallKind.Await),
         ("ParityStepAwaiter.IsCompleted", 306, 7, OutgoingCallKind.Await),
         ("ParityStepAwaiter.GetResult", 306, 7, OutgoingCallKind.Await),
         ("ParityStepAwaiter.OnCompleted", 306, 7, OutgoingCallKind.Await),
      ],
      ["ParityUses.AsyncRelease"] =
      [
         ("ParityAsyncResource.DisposeAsync", 313, 7, OutgoingCallKind.Using),
      ],
      ["ParityUses.Release"] =
      [
         ("ParityResource.Dispose", 320, 7, OutgoingCallKind.Using),
      ],
      ["ParityUses.GenericRelease"] =
      [
         ("ParityResource.Dispose", 328, 7, OutgoingCallKind.Using),
      ],
      ["ParityUses.Query"] =
      [
         ("ParityQuery.Where", 333, 79, OutgoingCallKind.Query),
         ("ParityQuery.Select", 333, 94, OutgoingCallKind.Query),
      ],
      ["ParityUses.Interpolate"] =
      [
         ("ParityLog.Write", 335, 59, OutgoingCallKind.Explicit),
         ("ParityHandler..ctor", 335, 65, OutgoingCallKind.InterpolatedStringHandler),
         ("ParityHandler.AppendLiteral", 335, 67, OutgoingCallKind.InterpolatedStringHandler),
         ("ParityHandler.AppendFormatted", 335, 73, OutgoingCallKind.InterpolatedStringHandler),
      ],
      ["ParityUses.Pin"] =
      [
         ("ParityPinned.GetPinnableReference", 339, 29, OutgoingCallKind.Fixed),
      ],
      ["ParityUses.IndexAndRange"] =
      [
         ("ParitySliced.this[]", 347, 24, OutgoingCallKind.Explicit),
         ("ParitySliced.Length", 347, 24, OutgoingCallKind.IndexOrRange),
         ("ParitySliced.Length", 348, 24, OutgoingCallKind.IndexOrRange),
         ("ParitySliced.Slice", 348, 24, OutgoingCallKind.IndexOrRange),
         ("ParitySliced.this[]", 349, 25, OutgoingCallKind.Explicit),
      ],
      ["ParityUses.ListPattern"] =
      [
         ("ParityListed.Count", 352, 65, OutgoingCallKind.ListPattern),
         ("ParityListed.this[]", 352, 65, OutgoingCallKind.ListPattern),
         ("ParityListed.Slice", 352, 69, OutgoingCallKind.ListPattern),
         ("ParityListed.this[]", 352, 89, OutgoingCallKind.Explicit),
      ],
      ["ParityUses.Callback"] =
      [
         ("ParityCallback.Invoke", 354, 67, OutgoingCallKind.DelegateInvoke),
      ],
      ["ParityUses.Convert"] =
      [
         ("ParityValue.op_Implicit", 358, 27, OutgoingCallKind.Conversion),
         ("ParityValue.op_Explicit", 359, 14, OutgoingCallKind.Conversion),
      ],
      ["ParityUses.Operators"] =
      [
         ("ParityValue.op_UnaryNegation", 362, 80, OutgoingCallKind.Operator),
         ("ParityValue.op_Addition", 362, 87, OutgoingCallKind.Operator),
      ],
      ["ParityUses.Condition"] =
      [
         ("ParityCondition.op_True", 364, 80, OutgoingCallKind.TrueOrFalse),
         ("ParityCondition.op_BitwiseAnd", 364, 85, OutgoingCallKind.Operator),
         ("ParityCondition.op_False", 364, 85, OutgoingCallKind.TrueOrFalse),
      ],
      ["ParityUses.TupleEquals"] =
      [
         ("ParityPoint.op_Equality", 366, 85, OutgoingCallKind.TupleEquality),
      ],
      ["ParityUses.Collect"] =
      [
         ("ParityBag..ctor", 368, 41, OutgoingCallKind.CollectionExpression),
         ("ParityBag.Add", 368, 42, OutgoingCallKind.CollectionExpression),
         ("ParityBag.Add", 368, 45, OutgoingCallKind.CollectionExpression),
      ],
      ["ParityUses.Initialize"] =
      [
         ("ParityBag..ctor", 370, 48, OutgoingCallKind.Explicit),
         ("ParityBag.Add", 370, 60, OutgoingCallKind.CollectionInitializer),
         ("ParityBag.Add", 370, 63, OutgoingCallKind.CollectionInitializer),
      ],
      ["ParityUses.Params"] =
      [
         ("ParityUses.Gather", 372, 35, OutgoingCallKind.Explicit),
         ("ParityBag..ctor", 372, 41, OutgoingCallKind.CollectionExpression),
         ("ParityBag.Add", 372, 42, OutgoingCallKind.CollectionExpression),
         ("ParityBag.Add", 372, 45, OutgoingCallKind.CollectionExpression),
      ],
      ["ParityUses.Spread"] =
      [
         ("ParitySpreadSource.Count", 378, 62, OutgoingCallKind.Spread),
         ("ParitySpreadSource.GetEnumerator", 378, 62, OutgoingCallKind.Spread),
         ("ParitySpreadEnumerator.MoveNext", 378, 62, OutgoingCallKind.Spread),
         ("ParitySpreadEnumerator.Current", 378, 62, OutgoingCallKind.Spread),
      ],
      ["ParityUses.Built"] =
      [
         ("ParityTaskBuilder.Create", 380, 18, OutgoingCallKind.AsyncMethodBuilder),
         ("ParityTaskBuilder.Task", 380, 18, OutgoingCallKind.AsyncMethodBuilder),
         ("ParityTaskBuilder.Start", 380, 18, OutgoingCallKind.AsyncMethodBuilder),
         ("ParityTaskBuilder.SetResult", 380, 18, OutgoingCallKind.AsyncMethodBuilder),
         ("ParityTaskBuilder.SetException", 380, 18, OutgoingCallKind.AsyncMethodBuilder),
         ("ParityTaskBuilder.SetStateMachine", 380, 18, OutgoingCallKind.AsyncMethodBuilder),
         ("ParityAwaitable.GetAwaiter", 382, 7, OutgoingCallKind.Await),
         ("ParityTaskBuilder.AwaitOnCompleted", 382, 7, OutgoingCallKind.AsyncMethodBuilder),
         ("ParityAwaiter.IsCompleted", 382, 7, OutgoingCallKind.Await),
         ("ParityAwaiter.GetResult", 382, 7, OutgoingCallKind.Await),
         ("ParityAwaiter.OnCompleted", 382, 7, OutgoingCallKind.Await),
         ("ParityAwaitable..ctor", 382, 17, OutgoingCallKind.Explicit),
      ],
      ["ParityUses.Accumulate"] =
      [
         ("ParityCounter.op_AdditionAssignment", 387, 15, OutgoingCallKind.CompoundAssignment),
         ("ParityCounter.op_IncrementAssignment", 388, 14, OutgoingCallKind.CompoundAssignment),
      ],
      ["ParityUses.Positional"] =
      [
         ("ParityPair.Deconstruct", 391, 70, OutgoingCallKind.PositionalPattern),
      ],
      ["ParityUses.Deconstruct"] =
      [
         ("ParityPair.Deconstruct", 395, 7, OutgoingCallKind.Deconstruction),
      ],
      ["ParityUses.With"] =
      [
         ("ParityRecord.Value", 399, 74, OutgoingCallKind.Explicit),
      ],
      ["ParityUses.Nested"] =
      [
         ("ParityDerived.Size", 403, 38, OutgoingCallKind.Explicit),
         ("ParityUses.Local", 404, 23, OutgoingCallKind.Explicit),
         ("ParityDerived.Read", 406, 30, OutgoingCallKind.Explicit),
      ],
      ["ParityUses.Mixed"] =
      [
         ("ParityPair.Deconstruct", 423, 12, OutgoingCallKind.Explicit),
         ("ParityPair.Deconstruct", 424, 7, OutgoingCallKind.Deconstruction),
         ("ParitySequence.GetEnumerator", 425, 7, OutgoingCallKind.ForEach),
         ("ParityEnumerator.MoveNext", 425, 7, OutgoingCallKind.ForEach),
         ("ParityEnumerator.Current", 425, 7, OutgoingCallKind.ForEach),
         ("ParityEnumerator.Dispose", 425, 7, OutgoingCallKind.ForEach),
         ("ParitySequence.GetEnumerator", 427, 40, OutgoingCallKind.Explicit),
         ("ParityEnumerator.Current", 427, 56, OutgoingCallKind.Explicit),
      ],
      ["ParityDispatchUses.NoEnumerator"] =
      [
         ("ParityNoneItems.GetEnumerator", 537, 7, OutgoingCallKind.ForEach),
      ],
      ["ParityDispatchUses.OneEnumerator"] =
      [
         ("ParityOneItems.GetEnumerator", 544, 7, OutgoingCallKind.ForEach),
         ("ParityOneCursor.MoveNext", 544, 7, OutgoingCallKind.ForEach),
         ("ParityOneCursor.Current", 544, 7, OutgoingCallKind.ForEach),
         ("ParityOneCursor.Dispose", 544, 7, OutgoingCallKind.ForEach),
      ],
      ["ParityDispatchUses.TwoEnumerators"] =
      [
         ("ParityTwoItems.GetEnumerator", 551, 7, OutgoingCallKind.ForEach),
         ("ParityTwoCursor.MoveNext", 551, 7, OutgoingCallKind.ForEach),
         ("ParityTwoCursor.Current", 551, 7, OutgoingCallKind.ForEach),
         ("ParityTwoCursor.Dispose", 551, 7, OutgoingCallKind.ForEach),
         ("ParityOtherTwoCursor.MoveNext", 551, 7, OutgoingCallKind.ForEach),
         ("ParityOtherTwoCursor.Current", 551, 7, OutgoingCallKind.ForEach),
         ("ParityOtherTwoCursor.Dispose", 551, 7, OutgoingCallKind.ForEach),
      ],
      ["ParityDispatchUses.Unsealed"] =
      [
         ("ParityBaseResource.Dispose", 558, 7, OutgoingCallKind.Using),
         ("ParityDerivedResource.Dispose", 558, 7, OutgoingCallKind.Using),
      ],
      ["ParityDispatchUses.Derived"] =
      [
         ("ParityDerivedResource.Dispose", 565, 7, OutgoingCallKind.Using),
      ],
      ["ParityReachUses.SealedLoop"] =
      [
         ("ParityBaseCollection.GetEnumerator", 654, 7, OutgoingCallKind.ForEach),
         ("ParitySequenceCursor.MoveNext", 654, 7, OutgoingCallKind.ForEach),
         ("ParitySequenceCursor.Current", 654, 7, OutgoingCallKind.ForEach),
      ],
      ["ParityReachUses.SealedDeconstruct"] =
      [
         ("ParityBasePoint.Deconstruct", 661, 7, OutgoingCallKind.Deconstruction),
      ],
      ["ParityReachUses.LeafRelease"] =
      [
         ("ParityLeafHandle.Dispose", 667, 7, OutgoingCallKind.Using),
      ],
      ["ParityReachUses.MiddleRelease"] =
      [
         ("ParityMiddleHandle.Dispose", 674, 7, OutgoingCallKind.Using),
         ("ParityLeafHandle.Dispose", 674, 7, OutgoingCallKind.Using),
      ],
      ["ParityReachUses.BaseRelease"] =
      [
         ("ParityBaseHandle.Dispose", 681, 7, OutgoingCallKind.Using),
         ("ParityMiddleHandle.Dispose", 681, 7, OutgoingCallKind.Using),
         ("ParityLeafHandle.Dispose", 681, 7, OutgoingCallKind.Using),
         ("ParityOtherHandle.Dispose", 681, 7, OutgoingCallKind.Using),
      ],
      ["ParityDispatchUses.Sealed"] =
      [
         ("ParityBaseResource.Dispose", 572, 7, OutgoingCallKind.Using),
      ],
      ["ParityEdgeUses.DefaultDeconstruct"] =
      [
         ("IParityDefaultPair.Deconstruct", 829, 7, OutgoingCallKind.Deconstruction),
         ("ParityOwnPair.Deconstruct", 829, 7, OutgoingCallKind.Deconstruction),
         ("ParityReabstractPair.Deconstruct", 829, 7, OutgoingCallKind.Deconstruction),
         ("IParityOverridePair.IParityDefaultPair.Deconstruct", 829, 7, OutgoingCallKind.Deconstruction),
      ],
      ["ParityEdgeUses.OverrideDeconstruct"] =
      [
         ("IParityOverridePair.IParityDefaultPair.Deconstruct", 835, 7, OutgoingCallKind.Deconstruction),
      ],
      ["ParityEdgeUses.SealedDeconstruct"] =
      [
         ("IParitySealedPair.Deconstruct", 841, 7, OutgoingCallKind.Deconstruction),
      ],
      ["ParityEdgeUses.ClassAndInterface"] =
      [
         ("ParityGuardDerived.Dispose", 848, 7, OutgoingCallKind.Using),
      ],
      ["ParityEdgeUses.StructAndInterface"] =
      [
         ("ParityGuardStruct.Dispose", 856, 7, OutgoingCallKind.Using),
      ],
      ["ParityEdgeUses.InterfaceOnly"] =
      [
         ("ParityGuardDerived.Dispose", 864, 7, OutgoingCallKind.Using),
         ("ParityGuardOther.Dispose", 864, 7, OutgoingCallKind.Using),
         ("ParityGuardStruct.Dispose", 864, 7, OutgoingCallKind.Using),
      ],
      ["ParityEdgeUses.StructRelease"] =
      [
         ("ParityGuardStruct.Dispose", 871, 7, OutgoingCallKind.Using),
      ],
      ["ParityEdgeUses.IntFeed"] =
      [
         ("ParityMultiFeed.IParityFeed<System.Int32>.GetEnumerator", 878, 7, OutgoingCallKind.ForEach),
      ],
      ["ParityEdgeUses.StringFeed"] =
      [
         ("ParityMultiFeed.IParityFeed<System.String>.GetEnumerator", 885, 7, OutgoingCallKind.ForEach),
      ],
      ["ParityEdgeUses.OpenInterpolate"] =
      [
         ("ParityOpenLog.Write", 890, 67, OutgoingCallKind.Explicit),
         ("ParityOpenHandler..ctor", 890, 73, OutgoingCallKind.InterpolatedStringHandler),
         ("ParityOpenHandler.AppendLiteral", 890, 75, OutgoingCallKind.InterpolatedStringHandler),
         ("ParityOpenHandler.AppendFormatted", 890, 81, OutgoingCallKind.InterpolatedStringHandler),
      ],
      ["ParityDerived.Read"] =
      [
         ("ParityDerived.Size", 279, 25, OutgoingCallKind.Explicit),
         ("ParityDerived.Next", 279, 33, OutgoingCallKind.Explicit),
         ("ParityDerived.Size", 279, 39, OutgoingCallKind.Explicit),
      ],
      ["ParityDerived()"] =
      [
         ("ParityBase..ctor", 266, 9, OutgoingCallKind.Explicit),
      ],
      ["ParityDerived(int)"] =
      [
         ("ParityDerived..ctor", 271, 9, OutgoingCallKind.Explicit),
      ],
   };

   /// <summary>
   /// The fixture method that makes the calls of each shape that find_callers adds to those of find-references.
   /// </summary>
   private static readonly Dictionary<ImplicitCallShapes, string> MethodsByShape = new()
   {
      [ImplicitCallShapes.PositionalPattern] = "ParityUses.Positional",
      [ImplicitCallShapes.Await] = "ParityUses.Await",
      [ImplicitCallShapes.AsyncForEach] = "ParityUses.AsyncLoop",
      [ImplicitCallShapes.ForEachDispose] = "ParityUses.Loop",
      [ImplicitCallShapes.AsyncUsing] = "ParityUses.AsyncRelease",
      [ImplicitCallShapes.Query] = "ParityUses.Query",
      [ImplicitCallShapes.InterpolatedStringHandler] = "ParityUses.Interpolate",
      [ImplicitCallShapes.Fixed] = "ParityUses.Pin",
      [ImplicitCallShapes.IndexOrRange] = "ParityUses.IndexAndRange",
      [ImplicitCallShapes.ListPattern] = "ParityUses.ListPattern",
      [ImplicitCallShapes.DelegateInvoke] = "ParityUses.Callback",
      [ImplicitCallShapes.Conversion] = "ParityUses.Convert",
      [ImplicitCallShapes.TrueOrFalse] = "ParityUses.Condition",
      [ImplicitCallShapes.TypeParameterUsing] = "ParityUses.GenericRelease",
      [ImplicitCallShapes.TupleEquality] = "ParityUses.TupleEquals",
      [ImplicitCallShapes.CollectionExpression] = "ParityUses.Collect",
      [ImplicitCallShapes.AsyncMethodBuilder] = "ParityUses.Built",
      [ImplicitCallShapes.CompoundAssignment] = "ParityUses.Accumulate",
      [ImplicitCallShapes.Spread] = "ParityUses.Spread",
   };

   public static TheoryData<string> ParityMethods => [.. ExpectedCalls.Keys];

   [Theory]
   [MemberData(nameof(ParityMethods))]
   public async Task AnalyzeMethod_FixtureMethod_ListsExactlyTheExpectedCallsAtSitesThatFindCallersReports(string method)
   {
      var lookup = Lookup(method);

      var result = await new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .AnalyzeMethodAsync(lookup, IncludeCalls.Outgoing, maxOutgoingCalls: 100, cancellationToken: CT);

      var calls = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls");
      Assert.Equivalent(ExpectedCalls[method], calls.Select(c => (Describe(c.Symbol), c.CallSite.Line, c.CallSite.Column, c.Kind)), strict: true);
      Assert.Equal(ExpectedCalls[method].Length, result.Data.OutgoingCallCount);
      Assert.All(calls, c => Assert.Equal(Fixture, c.CallSite.FilePath));
      await AssertFindCallersListsEachCallAsync(lookup);
   }

   [Fact]
   public void FixtureMethods_CoverEveryImplicitCallShape()
   {
      var shapes = Enum.GetValues<ImplicitCallShapes>().Where(shape => shape != ImplicitCallShapes.None).ToList();
      Assert.NotEmpty(shapes);
      foreach (var shape in shapes)
      {
         Assert.True(MethodsByShape.TryGetValue(shape, out var method), $"No fixture method makes the calls of {shape}");
         Assert.Contains(OutgoingCalls.GetKind(shape), ExpectedCalls[method].Select(call => call.Kind));
      }
   }

   [Fact]
   public async Task GetOutgoingCalls_CallKinds_ListEachKindByWhichTheMethodCallsTheCallee()
   {
      var result = await GetOutgoingCallsAsync(new LookupByName { Name = "ParityUses.Mixed" });

      Assert.Equal(
         [
            ("ParityPair.Deconstruct", Kinds(OutgoingCallKind.Explicit, OutgoingCallKind.Deconstruction)),
            ("ParityEnumerator.Current", Kinds(OutgoingCallKind.Explicit, OutgoingCallKind.ForEach)),
            ("ParityEnumerator.Dispose", Kinds(OutgoingCallKind.ForEach)),
            ("ParityEnumerator.MoveNext", Kinds(OutgoingCallKind.ForEach)),
            ("ParitySequence.GetEnumerator", Kinds(OutgoingCallKind.Explicit, OutgoingCallKind.ForEach)),
         ],
         Callees(result));
      Assert.Equal(5, result.Data.OutgoingCallCount);
   }

   [Fact]
   public async Task GetOutgoingCalls_CallKinds_ListOneKindForEachCompilerInsertedFamily()
   {
      var result = await GetOutgoingCallsAsync(new LookupByName { Name = "ParityUses.Built" });

      Assert.Equal(
         [
            ("ParityTaskBuilder.Create", Kinds(OutgoingCallKind.AsyncMethodBuilder)),
            ("ParityTaskBuilder.SetException", Kinds(OutgoingCallKind.AsyncMethodBuilder)),
            ("ParityTaskBuilder.SetResult", Kinds(OutgoingCallKind.AsyncMethodBuilder)),
            ("ParityTaskBuilder.SetStateMachine", Kinds(OutgoingCallKind.AsyncMethodBuilder)),
            ("ParityTaskBuilder.Start", Kinds(OutgoingCallKind.AsyncMethodBuilder)),
            ("ParityTaskBuilder.Task", Kinds(OutgoingCallKind.AsyncMethodBuilder)),
            ("ParityAwaitable.GetAwaiter", Kinds(OutgoingCallKind.Await)),
            ("ParityAwaiter.GetResult", Kinds(OutgoingCallKind.Await)),
            ("ParityAwaiter.IsCompleted", Kinds(OutgoingCallKind.Await)),
            ("ParityAwaiter.OnCompleted", Kinds(OutgoingCallKind.Await)),
            ("ParityTaskBuilder.AwaitOnCompleted", Kinds(OutgoingCallKind.AsyncMethodBuilder)),
            ("ParityAwaitable..ctor", Kinds(OutgoingCallKind.Explicit)),
         ],
         Callees(result));
      Assert.Equal(12, result.Data.OutgoingCallCount);
   }

   /// <summary>
   /// The method awaits a Task, loops over a List&lt;int&gt; and interpolates a string, whose framework members are no
   /// calls to list.
   /// </summary>
   [Fact]
   public async Task OutgoingCalls_LibraryCallees_ListOnlyTheLibraryCallsThatNameTheirCallee()
   {
      var lookup = new LookupByName { Name = "ParityUses.Library" };

      var callees = await GetOutgoingCallsAsync(lookup);
      var analysis = await new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .AnalyzeMethodAsync(lookup, IncludeCalls.Outgoing, cancellationToken: CT);

      Assert.Equal(
         [("System.Console.WriteLine", Kinds(OutgoingCallKind.Explicit)), ("ParityUses.Trace", Kinds(OutgoingCallKind.Explicit))],
         Callees(callees));
      Assert.Equal(
         [("System.Console.WriteLine", 413, 18, OutgoingCallKind.Explicit), ("ParityUses.Trace", 414, 7, OutgoingCallKind.Explicit)],
         (analysis.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
            .Select(c => (Describe(c.Symbol), c.CallSite.Line, c.CallSite.Column, c.Kind)));
      Assert.Equal(2, analysis.Data.OutgoingCallCount);
   }

   [Theory]
   [InlineData(284)]
   [InlineData(286)]
   public async Task OutgoingCalls_DeclarationsAndNested_PartialMethodByEitherDeclarationListsTheImplementationCalls(int line)
   {
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(Fixture), Line = line, Column = 23 };

      var analysis = await new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .AnalyzeMethodAsync(lookup, IncludeCalls.Outgoing, cancellationToken: CT);
      var callees = await GetOutgoingCallsAsync(lookup);

      Assert.Equal(
         [("ParityPartial.Helper", 286, 32, OutgoingCallKind.Explicit)],
         (analysis.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
            .Select(c => (Describe(c.Symbol), c.CallSite.Line, c.CallSite.Column, c.Kind)));
      Assert.Equal([("ParityPartial.Helper", Kinds(OutgoingCallKind.Explicit))], Callees(callees));
      await AssertFindCallersListsEachCallAsync(lookup);
   }

   /// <summary>
   /// Find-callers reports the call in the lambda under the method, and the call in the local function under the local
   /// function, which the method declares.
   /// </summary>
   [Fact]
   public async Task OutgoingCalls_DeclarationsAndNested_LambdaAndLocalFunctionCallsAreTheMethods()
   {
      var lookup = new LookupByName { Name = "ParityUses.Nested" };
      var method = (await new SymbolLookupService(_fixture.Workspace).FindSingleAsync<IMethodSymbol>(lookup, m => m.IsCallableMethod(), CT)).Symbol;
      var solution = _fixture.Workspace.EnsureSolutionLoaded();

      var calls = await OutgoingCalls.FindAsync(method, solution, CT);

      Assert.Equal(
         [("Size", 403, 38, OutgoingCallKind.Explicit), ("Local", 404, 23, OutgoingCallKind.Explicit), ("Read", 406, 30, OutgoingCallKind.Explicit)],
         calls.Select(c => (c.Callee.Name, Line(c.Location), Column(c.Location), c.Kind)));
      var callingSymbols = new List<string?>();
      foreach (var call in calls)
      {
         var callers = await ReferenceSearch.FindCallersAsync(call.Callee, solution, CT);
         callingSymbols.Add(Assert.Single(callers, c => c.Locations.Any(l => IsAt(l, call.Location))).CallingSymbol?.Name);
      }

      Assert.Equal(["Nested", "Nested", "Local"], callingSymbols);
   }

   /// <summary>
   /// The members that a value of each receiver type can run, computed from the types of the fixture alone: the nearest
   /// override of the bound member, or of its interface implementation, in each class or struct that converts to the
   /// receiver type.
   /// find_callers also lists members that the receiver's type overrides or never inherits, so this pins the other direction.
   /// </summary>
   [Theory]
   [InlineData("ParityReachUses", "SealedLoop", 654, "ParityBaseCollection.GetEnumerator", false)]
   [InlineData("ParityReachUses", "SealedDeconstruct", 661, "ParityBasePoint.Deconstruct", false)]
   [InlineData("ParityReachUses", "LeafRelease", 667, "System.IDisposable.Dispose", false)]
   [InlineData("ParityReachUses", "MiddleRelease", 674, "System.IDisposable.Dispose", false)]
   [InlineData("ParityReachUses", "BaseRelease", 681, "System.IDisposable.Dispose", false)]
   [InlineData("ParityDispatchUses", "Unsealed", 558, "System.IDisposable.Dispose", false)]
   [InlineData("ParityDispatchUses", "Derived", 565, "System.IDisposable.Dispose", false)]
   [InlineData("ParityDispatchUses", "Sealed", 572, "System.IDisposable.Dispose", false)]
   [InlineData("ParityDispatchUses", "NoEnumerator", 537, "System.Collections.IEnumerator.MoveNext", true)]
   [InlineData("ParityDispatchUses", "OneEnumerator", 544, "System.Collections.IEnumerator.MoveNext", true)]
   [InlineData("ParityDispatchUses", "TwoEnumerators", 551, "System.Collections.IEnumerator.MoveNext", true)]
   [InlineData("ParityDispatchUses", "TwoEnumerators", 551, "System.IDisposable.Dispose", true)]
   [InlineData("ParityEdgeUses", "DefaultDeconstruct", 829, "IParityDefaultPair.Deconstruct", false)]
   [InlineData("ParityEdgeUses", "OverrideDeconstruct", 835, "IParityDefaultPair.Deconstruct", false)]
   [InlineData("ParityEdgeUses", "StructRelease", 871, "System.IDisposable.Dispose", false)]
   [InlineData("ParityEdgeUses", "IntFeed", 878, "IParityFeed`1.GetEnumerator", false)]
   [InlineData("ParityEdgeUses", "StringFeed", 885, "IParityFeed`1.GetEnumerator", false)]
   public async Task OutgoingCalls_InsertedCall_ListsExactlyTheMembersThatAValueOfTheReceiverTypeCanRun(
      string type, string method, int line, string bound, bool onEnumerator)
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var compilation = await solution.Projects.First().GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var use = Assert.Single(compilation.GetTypeByMetadataName($"ReferenceSearchTestProject.{type}")?.GetMembers(method).OfType<IMethodSymbol>() ?? []);
      var parameterType = Assert.Single(use.Parameters).Type;
      var receiver = onEnumerator
         ? Assert.Single(parameterType.GetMembers("GetEnumerator").OfType<IMethodSymbol>()).ReturnType
         : parameterType;
      var boundMember = FindMember(compilation, bound);

      var runnable = RunnableMembers(compilation, receiver, boundMember);
      var listed = (await OutgoingCalls.FindAsync(use, solution, CT))
         .Where(call => Line(call.Location) == line && (call.Callee.Name == boundMember.Name || call.Callee.Name.EndsWith($".{boundMember.Name}", StringComparison.Ordinal)))
         .Select(call => call.Callee.ToDisplayString())
         .ToList();

      Assert.Equivalent(runnable, listed, strict: true);
   }

   private static ISymbol FindMember(Compilation compilation, string qualifiedName)
   {
      var separator = qualifiedName.LastIndexOf('.');
      var declaringType = compilation.GetTypeByMetadataName(qualifiedName[..separator])
         ?? compilation.GetTypeByMetadataName($"ReferenceSearchTestProject.{qualifiedName[..separator]}")
         ?? throw new InvalidOperationException($"No type declares {qualifiedName}");
      return Assert.Single(declaringType.GetMembers(qualifiedName[(separator + 1)..]));
   }

   /// <summary>
   /// Returns the members in source that a call of the bound member runs on a value of each class or struct of the
   /// compilation that is not abstract and converts to the receiver type.
   /// </summary>
   /// <remarks>
   /// The compiler's conversions decide which types and which constructions of a generic interface a value can have. A
   /// slot that an interface member fills runs that member, and a slot of a class runs its nearest override.
   /// </remarks>
   private static List<string> RunnableMembers(Compilation compilation, ITypeSymbol receiver, ISymbol bound)
   {
      var csharp = (CSharpCompilation)compilation;
      var declaring = bound.ContainingType.OriginalDefinition;
      List<ITypeSymbol> receiverConstructions = SymbolEqualityComparer.Default.Equals(receiver.OriginalDefinition, declaring)
         ? [receiver]
         : [.. receiver.AllInterfaces.Where(contract => SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, declaring))];
      var runnable = new List<string>();
      foreach (var type in SourceTypes(compilation.Assembly.GlobalNamespace))
      {
         if (type is not { TypeKind: TypeKind.Class or TypeKind.Struct, IsAbstract: false, IsGenericType: false } || !Converts(type, receiver))
            continue;

         IEnumerable<ISymbol?> slots = declaring.TypeKind == TypeKind.Interface
            ? type.AllInterfaces
               .Where(construction => SymbolEqualityComparer.Default.Equals(construction.OriginalDefinition, declaring)
                  && receiverConstructions.Any(target => Converts(construction, target)))
               .Select(construction => construction.GetMembers(bound.Name).Single(member => SymbolEqualityComparer.Default.Equals(member.OriginalDefinition, bound.OriginalDefinition)))
               .Select(type.FindImplementationForInterfaceMember)
            : [bound];
         foreach (var slot in slots.OfType<ISymbol>())
         {
            var runs = slot.ContainingType.TypeKind == TypeKind.Interface ? slot : NearestOverride(type, slot);
            if (runs is not null && runs.Locations.Any(location => location.IsInSource) && !runnable.Contains(runs.ToDisplayString()))
               runnable.Add(runs.ToDisplayString());
         }
      }

      return runnable;

      bool Converts(ITypeSymbol source, ITypeSymbol destination) =>
         csharp.ClassifyConversion(source, destination) is { IsIdentity: true } or { IsImplicit: true, IsReference: true } or { IsImplicit: true, IsBoxing: true };
   }

   private static IEnumerable<INamedTypeSymbol> SourceTypes(INamespaceSymbol scope) =>
      scope.GetNamespaceMembers().SelectMany(SourceTypes).Concat(scope.GetTypeMembers());

   private static ISymbol? NearestOverride(INamedTypeSymbol type, ISymbol bound)
   {
      for (var current = type; current is not null; current = current.BaseType)
      {
         foreach (var candidate in current.GetMembers(bound.Name).OfType<IMethodSymbol>())
         {
            for (var overridden = candidate; overridden is not null; overridden = overridden.OverriddenMethod)
            {
               if (SymbolEqualityComparer.Default.Equals(overridden.OriginalDefinition, bound.OriginalDefinition))
                  return candidate;
            }
         }
      }

      return null;
   }

   /// <summary>
   /// Two projects compile one file, as the targets of a multi-targeted project do, so a solution search finds each
   /// implementation once in each project.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task OutgoingCalls_LinkedFile_ListsEachCalleeOnceAsASymbolOfTheCallersCompilation(bool sameAssemblyName)
   {
      var code = @"
using System;

public sealed class Res : IDisposable
{
    public void Dispose() { }
}

public static class Uses
{
    public static void M(IDisposable resource, Res own)
    {
        using (resource) { }
        own.Dispose();
    }
}";
      using var workspace = new AdhocWorkspace();
      var solution = workspace.CurrentSolution;
      foreach (var name in new[] { "First", "Second" })
      {
         var projectId = ProjectId.CreateNewId();
         solution = solution
            .AddProject(ProjectInfo.Create(
               projectId,
               VersionStamp.Create(),
               name,
               sameAssemblyName ? "Linked" : name,
               LanguageNames.CSharp,
               compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
               metadataReferences: TestHelpers.CoreReferences))
            .AddDocument(DocumentId.CreateNewId(projectId), "Linked.cs", SourceText.From(code), filePath: Path.Combine(Path.GetTempPath(), "Linked.cs"));
      }

      var callees = new List<(string Project, string Callee, string Kinds, bool IsOwn)>();
      foreach (var project in solution.Projects)
      {
         var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         var method = Assert.Single(compilation.GetTypeByMetadataName("Uses")?.GetMembers("M").OfType<IMethodSymbol>() ?? []);
         callees.AddRange((await OutgoingCalls.FindAsync(method, solution, CT))
            .GroupBy(call => call.Callee, SymbolEqualityComparer.Default)
            .Select(group => (project.Name, group.Key?.ToDisplayString() ?? "", Kinds([.. group.Select(call => call.Kind).Order()]), SymbolEqualityComparer.Default.Equals(group.Key?.ContainingAssembly, compilation.Assembly))));
      }

      Assert.Equal(
         [
            ("First", "Res.Dispose()", Kinds(OutgoingCallKind.Explicit, OutgoingCallKind.Using), true),
            ("Second", "Res.Dispose()", Kinds(OutgoingCallKind.Explicit, OutgoingCallKind.Using), true),
         ],
         callees);
   }

   /// <summary>
   /// Each receiver's type is a type parameter that another type parameter constrains, through one or two steps, or that
   /// the type parameter of the enclosing class constrains.
   /// </summary>
   [Fact]
   public async Task OutgoingCalls_TypeParameterBoundByTypeParameter_ReachesTheTypesOfTheBoundsConstraints()
   {
      var code = @"
using System;
using System.Collections;
using System.Collections.Generic;

public class Holder : IDisposable { public void Dispose() { } }
public interface IMark : IDisposable { }
public sealed class Marked : IMark { public void Dispose() { } }
public sealed class Other : IDisposable { public void Dispose() { } }
public sealed class Seq : IEnumerable<int>
{
    public IEnumerator<int> GetEnumerator() => throw new InvalidOperationException();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class Uses
{
    public static void ToClass<U, T>(T value) where U : Holder where T : U { using (value) { } }
    public static void ToInterface<U, T>(T value) where U : IMark where T : U { using (value) { } }
    public static void TwoSteps<V, U, T>(T value) where V : IMark where U : V where T : U { using (value) { } }
    public static void Loop<U, T>(T items) where U : IEnumerable<int> where T : U { foreach (var item in items) { } }
}

public class Outer<U> where U : IMark
{
    public void InClass<T>(T value) where T : U { using (value) { } }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var listed = await ListInsertedCallsAsync(workspace.CurrentSolution, document.Project, [("Uses", "ToClass"), ("Uses", "ToInterface"), ("Uses", "TwoSteps"), ("Uses", "Loop"), ("Outer`1", "InClass")]);

         Assert.Equal(
            [
               ("ToClass", "Holder.Dispose()", 18),
               ("ToInterface", "Marked.Dispose()", 19),
               ("TwoSteps", "Marked.Dispose()", 20),
               ("Loop", "Seq.GetEnumerator()", 21),
               ("InClass", "Marked.Dispose()", 26),
            ],
            listed);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// The type parameters require new(), allow a ref struct or do neither. NoCtor has no public parameterless
   /// constructor, AbstractRes is abstract, and only RefRes is a ref struct.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_TypeParameterConstraints_ReachOnlyTheTypesThatMeetNewAndRefStruct()
   {
      var code = @"
using System;

public sealed class NoCtor : IDisposable { private NoCtor() { } public void Dispose() { } }
public sealed class WithCtor : IDisposable { public void Dispose() { } }
public abstract class AbstractRes : IDisposable { public void Dispose() { } }
public struct StructRes : IDisposable { public void Dispose() { } }
public ref struct RefRes : IDisposable { public void Dispose() { } }
public interface IPlain : IDisposable { }
public sealed class Plain : IPlain { public void Dispose() { } }

public static class Uses
{
    public static void New<T>(T value) where T : IDisposable, new() { using (value) { } }
    public static void NoRef<T>(T value) where T : IDisposable { using (value) { } }
    public static void AllowsRef<T>(T value) where T : IDisposable, allows ref struct { using (value) { } }
    public static void AllowsRefPlain<T>(T value) where T : IPlain, allows ref struct { using (value) { } }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var listed = await ListInsertedCallsAsync(solution, document.Project, [("Uses", "New"), ("Uses", "NoRef"), ("Uses", "AllowsRef"), ("Uses", "AllowsRefPlain")]);
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         var callers = new List<(string Member, string Caller)>();
         foreach (var type in new[] { "NoCtor", "WithCtor", "AbstractRes", "StructRes", "RefRes", "Plain" })
         {
            var dispose = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers("Dispose") ?? []);
            foreach (var caller in await ReferenceSearch.FindCallersAsync(dispose, solution, CT))
               callers.Add((type, caller.CallingSymbol?.Name ?? ""));
         }

         Assert.Equivalent(
            new[]
            {
               ("New", "WithCtor.Dispose()", 14), ("New", "StructRes.Dispose()", 14), ("New", "Plain.Dispose()", 14),
               ("NoRef", "NoCtor.Dispose()", 15), ("NoRef", "WithCtor.Dispose()", 15), ("NoRef", "StructRes.Dispose()", 15), ("NoRef", "Plain.Dispose()", 15),
               ("AllowsRef", "NoCtor.Dispose()", 16), ("AllowsRef", "WithCtor.Dispose()", 16), ("AllowsRef", "StructRes.Dispose()", 16),
               ("AllowsRef", "RefRes.Dispose()", 16), ("AllowsRef", "Plain.Dispose()", 16),
               ("AllowsRefPlain", "Plain.Dispose()", 17),
            },
            listed,
            strict: true);
         Assert.Equivalent(
            new[]
            {
               ("NoCtor", "NoRef"), ("NoCtor", "AllowsRef"),
               ("WithCtor", "New"), ("WithCtor", "NoRef"), ("WithCtor", "AllowsRef"),
               ("AbstractRes", "NoRef"), ("AbstractRes", "AllowsRef"),
               ("StructRes", "New"), ("StructRes", "NoRef"), ("StructRes", "AllowsRef"),
               ("RefRes", "AllowsRef"),
               ("Plain", "New"), ("Plain", "NoRef"), ("Plain", "AllowsRef"), ("Plain", "AllowsRefPlain"),
            },
            callers,
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Two projects compile one file whose #if leaves N.Foo out of the second project, which declares an N.Foo of its own
   /// with the same documentation ID in another file. Neither copy of N.Foo maps onto the other.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task OutgoingCalls_LinkedFileWithIf_ListsTheDeclarationThatEachProjectCompiles(bool sameAssemblyName)
   {
      var shared = @"
using System;

namespace N
{
#if FIRST
    public sealed class Foo : IDisposable { public void Dispose() { } }
#endif

    public static class Uses
    {
        public static void M(IDisposable resource) { using (resource) { } }
    }
}";
      var own = @"
using System;

namespace N
{
    public sealed class Foo : IDisposable { public void Dispose() { } }
}";
      using var workspace = new AdhocWorkspace();
      var (solution, first) = AddProject(workspace.CurrentSolution, "First", sameAssemblyName ? "Linked" : "First", ["FIRST"], [("Shared.cs", shared)]);
      (solution, var second) = AddProject(solution, "Second", sameAssemblyName ? "Linked" : "Second", [], [("Shared.cs", shared), ("Own.cs", own)]);

      var listed = new List<(string Project, string Callee, string File, bool IsOwn)>();
      foreach (var projectId in new[] { first, second })
      {
         var project = solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project");
         var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         var method = Assert.Single(compilation.GetTypeByMetadataName("N.Uses")?.GetMembers("M").OfType<IMethodSymbol>() ?? []);
         listed.AddRange((await OutgoingCalls.FindAsync(method, solution, CT)).Select(call => (
            project.Name,
            call.Callee.ToDisplayString(),
            Path.GetFileName(call.Callee.Locations.Single().SourceTree?.FilePath ?? ""),
            SymbolEqualityComparer.Default.Equals(call.Callee.ContainingAssembly, compilation.Assembly))));
         await AssertFindCallersListsEachInsertedCallAsync(solution, method);
      }

      // Every project can refer to IDisposable, so each can hold a value of the other's N.Foo.
      Assert.Equal(
         [
            ("First", "N.Foo.Dispose()", "Own.cs", false), ("First", "N.Foo.Dispose()", "Shared.cs", true),
            ("Second", "N.Foo.Dispose()", "Own.cs", true), ("Second", "N.Foo.Dispose()", "Shared.cs", false),
         ],
         listed);
   }

   /// <summary>
   /// The second project references the first and calls the N.Foo that the first project compiles from a file whose
   /// #if leaves it out of the second, which declares an N.Foo of its own.
   /// </summary>
   [Fact]
   public async Task OutgoingCalls_LinkedFileWithIf_ListsANamedCallUnderTheMemberItBindsTo()
   {
      var shared = @"
using System;

namespace N
{
#if FIRST
    public sealed class Foo : IDisposable { public void Dispose() { } }

    public static class Api
    {
        public static Foo Get() => new Foo();
    }
#endif
}";
      var own = @"
using System;

namespace N
{
    public sealed class Foo : IDisposable { public void Dispose() { } }

    public static class Uses
    {
        public static void M() => Api.Get().Dispose();
    }
}";
      using var workspace = new AdhocWorkspace();
      var (solution, first) = AddProject(workspace.CurrentSolution, "First", "First", ["FIRST"], [("Shared.cs", shared)]);
      (solution, var second) = AddProject(solution, "Second", "Second", [], [("Shared.cs", shared), ("Own.cs", own)], [first]);
      var compilation = await (solution.GetProject(second)?.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The solution holds the project"))
         ?? throw new InvalidOperationException("The project compiles");
      var method = Assert.Single(compilation.GetTypeByMetadataName("N.Uses")?.GetMembers("M").OfType<IMethodSymbol>() ?? []);

      var calls = await OutgoingCalls.FindAsync(method, solution, CT);

      Assert.Equal(
         [("N.Api.Get()", "Shared.cs", "First", OutgoingCallKind.Explicit), ("N.Foo.Dispose()", "Shared.cs", "First", OutgoingCallKind.Explicit)],
         calls.Select(call => (call.Callee.ToDisplayString(), Path.GetFileName(call.Callee.Locations.Single().SourceTree?.FilePath ?? ""), call.Callee.ContainingAssembly.Name, call.Kind)));
   }

   /// <summary>
   /// Lib uses its own interface and IDisposable through using statements, and App and Third, which reference only Lib,
   /// implement them.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ImplementationsInReferencingProjects_ListEachOtherInBothDirections()
   {
      var lib = @"
using System;

namespace L
{
    public interface ILibRes : IDisposable { }
    public sealed class LibRes : ILibRes { public void Dispose() { } }

    public static class Uses
    {
        public static void M(IDisposable resource) { using (resource) { } }
        public static void M2(ILibRes resource) { using (resource) { } }
    }
}";
      var app = @"
using System;

namespace A
{
    public sealed class AppRes : IDisposable { public void Dispose() { } }
    public sealed class AppLibRes : L.ILibRes { public void Dispose() { } }
}";
      var third = @"
namespace T
{
    public sealed class ThirdLibRes : L.ILibRes { public void Dispose() { } }
}";
      using var workspace = new AdhocWorkspace();
      var (solution, libId) = AddProject(workspace.CurrentSolution, "Lib", "Lib", [], [("Lib.cs", lib)]);
      (solution, var appId) = AddProject(solution, "App", "App", [], [("App.cs", app)], [libId]);
      (solution, var thirdId) = AddProject(solution, "Third", "Third", [], [("Third.cs", third)], [libId]);

      var listed = new List<(string Method, string Callee)>();
      var libCompilation = await (solution.GetProject(libId)?.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The solution holds Lib"))
         ?? throw new InvalidOperationException("Lib compiles");
      foreach (var name in new[] { "M", "M2" })
      {
         var method = Assert.Single(libCompilation.GetTypeByMetadataName("L.Uses")?.GetMembers(name).OfType<IMethodSymbol>() ?? []);
         listed.AddRange((await OutgoingCalls.FindAsync(method, solution, CT)).Select(call => (name, call.Callee.ToDisplayString())));
         await AssertFindCallersListsEachInsertedCallAsync(solution, method);
      }

      var reported = new List<(string Method, string Callee)>();
      foreach (var (projectId, type) in new[] { (libId, "L.LibRes"), (appId, "A.AppRes"), (appId, "A.AppLibRes"), (thirdId, "T.ThirdLibRes") })
      {
         var compilation = await (solution.GetProject(projectId)?.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The solution holds the project"))
            ?? throw new InvalidOperationException("The project compiles");
         var dispose = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers("Dispose") ?? []);
         foreach (var caller in await ReferenceSearch.FindCallersAsync(dispose, solution, CT))
            reported.Add((caller.CallingSymbol?.Name ?? "", dispose.ToDisplayString()));
      }

      Assert.Equivalent(
         new[]
         {
            ("M", "L.LibRes.Dispose()"), ("M", "A.AppRes.Dispose()"), ("M", "A.AppLibRes.Dispose()"), ("M", "T.ThirdLibRes.Dispose()"),
            ("M2", "L.LibRes.Dispose()"), ("M2", "A.AppLibRes.Dispose()"), ("M2", "T.ThirdLibRes.Dispose()"),
         },
         listed,
         strict: true);
      Assert.Subset(reported.ToHashSet(), listed.ToHashSet());
   }

   /// <summary>
   /// The type parameter requires unmanaged, so a struct passes when some construction of it is unmanaged. Its fields, a
   /// field-like event, an auto-property, a captured primary constructor parameter and the constraints of its type
   /// parameters decide that.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_UnmanagedConstraint_ReachOnlyTheStructsThatCanBeUnmanaged()
   {
      var code = @"
using System;
using System.Collections.Generic;

public struct Box<X> : IDisposable { private X _value; public void Dispose() { } }
public struct RefBox<X> : IDisposable { private X _value; private string _text; public void Dispose() { } }
public struct EBox<X> : IDisposable where X : struct, Enum { private X _value; public void Dispose() { } }
public struct In<X> { private X _value; }
public struct Two<X> : IDisposable { private In<X> _first; private In<List<X>> _second; public void Dispose() { } }
public struct Two2<X> : IDisposable { private In<List<X>> _first; private In<X> _second; public void Dispose() { } }
public struct EvBox<X> : IDisposable { private X _value; public event Action Changed; public void Dispose() { } }
public class Outer<X> { public class Mid { public struct Inner : IDisposable { private X _value; public void Dispose() { } } } }
public struct Flat : IDisposable { private int _value; public void Dispose() { } }
public struct Text : IDisposable { private string _text; public void Dispose() { } }
public struct NBox<X> : IDisposable where X : struct { private X? _value; public void Dispose() { } }
public record struct RBox<X>(X Value) : IDisposable { public void Dispose() { } }
public struct KvInt<X> : IDisposable { private KeyValuePair<X, int> _pair; public void Dispose() { } }
public struct CBox<X> : IDisposable where X : class { private X _value; public void Dispose() { } }
public struct Cap<X>(string s) : IDisposable { public string Text => s; public void Dispose() { } }
public struct AutoBox<X> : IDisposable { private X _value; public string Text { get; set; } public void Dispose() { } }
public struct ArrBox<X> : IDisposable { private In<X[]> _items; public void Dispose() { } }
public struct KvStr<X> : IDisposable { private KeyValuePair<X, string> _pair; public void Dispose() { } }
public struct DBox<X> : IDisposable where X : Delegate { private X _value; public void Dispose() { } }
public struct PBox<X, Y> : IDisposable where X : Y where Y : class { private X _value; public void Dispose() { } }
public struct QBox<X, Y> : IDisposable where X : Y where Y : Exception { private X _value; public void Dispose() { } }
public struct ZBox<X, Y, Z> : IDisposable where X : Y where Y : Z where Z : class { private X _value; public void Dispose() { } }
public struct IBox<X, Y> : IDisposable where X : Y where Y : IComparable { private X _value; public void Dispose() { } }

public static class Uses
{
    public static void M<T>(T value) where T : unmanaged, IDisposable { using (value) { } }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var listed = await ListInsertedCallsAsync(solution, document.Project, [("Uses", "M")]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project,
         [
            "Box`1", "RefBox`1", "EBox`1", "Two`1", "Two2`1", "EvBox`1", "Outer`1+Mid+Inner", "Flat", "Text", "NBox`1", "RBox`1",
            "KvInt`1", "CBox`1", "Cap`1", "AutoBox`1", "ArrBox`1", "KvStr`1", "DBox`1", "PBox`2", "QBox`2", "ZBox`3", "IBox`2",
         ]);

         string[] reached = ["Box`1", "EBox`1", "Outer`1+Mid+Inner", "Flat", "NBox`1", "RBox`1", "KvInt`1", "PBox`2", "ZBox`3", "IBox`2"];
         Assert.Equivalent(
            new[]
            {
               ("M", "Box<X>.Dispose()", 31), ("M", "EBox<X>.Dispose()", 31), ("M", "Outer<X>.Mid.Inner.Dispose()", 31), ("M", "Flat.Dispose()", 31),
               ("M", "NBox<X>.Dispose()", 31), ("M", "RBox<X>.Dispose()", 31), ("M", "KvInt<X>.Dispose()", 31), ("M", "PBox<X, Y>.Dispose()", 31),
               ("M", "ZBox<X, Y, Z>.Dispose()", 31), ("M", "IBox<X, Y>.Dispose()", 31),
            },
            listed,
            strict: true);
         Assert.Equivalent(reached.Select(type => (type, "M")), callers, strict: true);
         Assert.Equivalent(reached.Select(type => (type, 31, true)), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// T is constrained by type parameters that require IDisposable and IOther, directly, through a further type
   /// parameter, with a class or beside IOther itself. OnlyRes and PlainHolder lack IOther, and Both is no Holder. The
   /// other methods constrain X by a type parameter with a class, new(), base class or ref struct constraint, directly
   /// or through a further type parameter.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_SeveralTypeParameterConstraints_ReachOnlyTheTypesThatMeetEveryConstraint()
   {
      var code = @"
using System;

public interface IOther { }
public sealed class OnlyRes : IDisposable { public void Dispose() { } }
public sealed class OnlyOther : IOther { }
public sealed class Both : IDisposable, IOther { public void Dispose() { } }
public abstract class Holder : IDisposable { public abstract void Dispose(); }
public sealed class PlainHolder : Holder { public override void Dispose() { } }
public sealed class OtherHolder : Holder, IOther { public override void Dispose() { } }
public class Base : IDisposable { public virtual void Dispose() { } }
public sealed class Derived : Base { public Derived(int value) { } public override void Dispose() { } }
public struct Res : IDisposable { private int _value; public void Dispose() { } }
public struct TextRes : IDisposable { private string _text; public void Dispose() { } }
public ref struct RefRes : IDisposable { public void Dispose() { } }

public static class Uses
{
    public static void Pair<U, V, T>(T value) where U : IDisposable where V : IOther where T : U, V { using (value) { } }
    public static void Chain<W, U, V, T>(T value) where W : IDisposable where U : W where V : IOther where T : U, V { using (value) { } }
    public static void WithClass<U, V, T>(T value) where U : Holder where V : IOther where T : U, V { using (value) { } }
    public static void Mixed<U, T>(T value) where U : IDisposable where T : U, IOther { using (value) { } }
    public static void ClassBound<Y, X>(X value) where Y : class where X : Y, IDisposable { using (value) { } }
    public static void NewBound<U, T>(T value) where U : Base, new() where T : U { using (value) { } }
    public static void ClassTypeBound<Y, X>(X value) where Y : Base where X : Y, IDisposable { using (value) { } }
    public static void RefBound<Y, X>(X value) where Y : allows ref struct where X : Y, IDisposable, allows ref struct { using (value) { } }
    public static void NoRefBound<Y, X>(X value) where X : Y, IDisposable, allows ref struct { using (value) { } }
    public static void ClassChain<Z, Y, X>(X value) where Z : class where Y : Z where X : Y, IDisposable { using (value) { } }
    public static void ClassTypeChain<Z, Y, X>(X value) where Z : Base where Y : Z where X : Y, IDisposable { using (value) { } }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var listed = await ListInsertedCallsAsync(solution, document.Project,
         [
            ("Uses", "Pair"), ("Uses", "Chain"), ("Uses", "WithClass"), ("Uses", "Mixed"), ("Uses", "ClassBound"), ("Uses", "NewBound"),
            ("Uses", "ClassTypeBound"), ("Uses", "RefBound"), ("Uses", "NoRefBound"), ("Uses", "ClassChain"), ("Uses", "ClassTypeChain"),
         ]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project,
            ["OnlyRes", "Both", "PlainHolder", "OtherHolder", "Base", "Derived", "Res", "TextRes", "RefRes"]);

         string[] disposables = ["OnlyRes", "Both", "PlainHolder", "OtherHolder", "Base", "Derived", "Res", "TextRes"];
         var reached = new (string Method, int Line, string[] Types)[]
         {
            ("Pair", 19, ["Both", "OtherHolder"]),
            ("Chain", 20, ["Both", "OtherHolder"]),
            ("WithClass", 21, ["OtherHolder"]),
            ("Mixed", 22, ["Both", "OtherHolder"]),
            ("ClassBound", 23, disposables),
            ("NewBound", 24, ["Base", "Derived"]),
            ("ClassTypeBound", 25, ["Base", "Derived"]),
            ("RefBound", 26, [.. disposables, "RefRes"]),
            ("NoRefBound", 27, [.. disposables, "RefRes"]),
            ("ClassChain", 28, disposables),
            ("ClassTypeChain", 29, ["Base", "Derived"]),
         };
         Assert.Equivalent(reached.SelectMany(method => method.Types.Select(type => (method.Method, $"{type}.Dispose()", method.Line))), listed, strict: true);
         Assert.Equivalent(reached.SelectMany(method => method.Types.Select(type => (type, method.Method))), callers, strict: true);
         Assert.Equivalent(reached.SelectMany(method => method.Types.Select(type => (type, method.Line, true))), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// X is bound by a type parameter Y, directly or through a further type parameter. The new(), class or ref struct
   /// rule of Y leaves some types no type argument that they match and that meets every constraint of Y. No class from
   /// Leaf or GLeaf&lt;T&gt; up to Mid, and none from AbsLeaf up to AbsMid, has a public parameterless constructor. S12
   /// and Ref12 implement I1 and I2 apart, and SBoth and RefBoth implement I12, which extends both. Each class
   /// implements IDisposable with a Dispose of its own, so that each Dispose runs only on its own type.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_BoundWithoutOneTypeArgumentForEveryConstraint_DoNotReachTheType()
   {
      var code = @"
using System;

public interface I1 { }
public interface I2 { }
public interface I12 : I1, I2 { }
public class Mid : IDisposable { public Mid(int value) { } public void Dispose() { } }
public sealed class Leaf : Mid, IDisposable { public Leaf(int value) : base(value) { } public new void Dispose() { } }
public class Mid2 : Mid, IDisposable { public Mid2() : base(0) { } public new void Dispose() { } }
public sealed class Leaf2 : Mid2, IDisposable { public Leaf2(int value) { } public new void Dispose() { } }
public abstract class AbsMid : IDisposable { public void Dispose() { } }
public sealed class AbsLeaf : AbsMid, IDisposable { public AbsLeaf(int value) { } public new void Dispose() { } }
public sealed class GLeaf<T> : Mid, IDisposable { public GLeaf(int value) : base(value) { } public new void Dispose() { } }
public struct S12 : I1, I2, IDisposable { public void Dispose() { } }
public struct SBoth : I12, IDisposable { public void Dispose() { } }
public struct GS<T> : I1, I2, IDisposable { public void Dispose() { } }
public sealed class C12 : I1, I2, IDisposable { public void Dispose() { } }
public ref struct RefRes : IDisposable { public void Dispose() { } }
public ref struct Ref12 : I1, I2, IDisposable { public void Dispose() { } }
public ref struct RefBoth : I12, IDisposable { public void Dispose() { } }

public static class Uses
{
    public static void NewRef<Y, X>(X value) where Y : new() where X : Y, IDisposable, allows ref struct { using (value) { } }
    public static void NewRefDeep<Z, Y, X>(X value) where Z : IDisposable, new() where Y : Z, allows ref struct where X : Y, IDisposable, allows ref struct { using (value) { } }
    public static void NewAfterInterface<Z, Y, X>(X value) where Z : new() where Y : Z where X : Y, IDisposable, allows ref struct { using (value) { } }
    public static void NewClass<Y, X>(X value) where Y : Mid, new() where X : Y { using (value) { } }
    public static void NewAbstract<Y, X>(X value) where Y : AbsMid, new() where X : Y { using (value) { } }
    public static void NewClassDeep<Z, Y, X>(X value) where Z : Mid, new() where Y : Z where X : Y { using (value) { } }
    public static void RefPair<Y, X>(X value) where Y : I1, I2 where X : Y, IDisposable, allows ref struct { using (value) { } }
    public static void RefPairDeep<Z, Y, X>(X value) where Z : I1, I2 where Y : Z, allows ref struct where X : Y, IDisposable, allows ref struct { using (value) { } }
    public static void ClassPair<Y, X>(X value) where Y : class, I1, I2 where X : Y, IDisposable { using (value) { } }
    public static void ClassPairDeep<Z, Y, X>(X value) where Z : class, I1, I2 where Y : Z where X : Y, IDisposable { using (value) { } }
    public static void ClassSplit<Z, Y, X>(X value) where Z : I1, I2 where Y : class, Z where X : Y, IDisposable { using (value) { } }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         string[] methods = ["NewRef", "NewRefDeep", "NewAfterInterface", "NewClass", "NewAbstract", "NewClassDeep", "RefPair", "RefPairDeep", "ClassPair", "ClassPairDeep", "ClassSplit"];
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. methods.Select(method => ("Uses", method))]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project,
            ["Mid", "Leaf", "Mid2", "Leaf2", "AbsLeaf", "GLeaf`1", "S12", "SBoth", "GS`1", "C12", "RefRes", "Ref12", "RefBoth"]);

         string[] classes = ["Mid", "Leaf", "Mid2", "Leaf2", "AbsLeaf", "GLeaf`1", "C12"];
         string[] structs = ["S12", "SBoth", "GS`1"];
         var reached = new (string Method, int Line, string[] Types)[]
         {
            ("NewRef", 24, [.. classes, .. structs]),
            ("NewRefDeep", 25, ["Mid2", "Leaf2", "C12", .. structs]),
            ("NewAfterInterface", 26, [.. classes, .. structs, "RefRes", "Ref12", "RefBoth"]),
            ("NewClass", 27, ["Mid2", "Leaf2"]),
            ("NewAbstract", 28, []),
            ("NewClassDeep", 29, ["Mid2", "Leaf2"]),
            ("RefPair", 30, ["C12", .. structs, "RefBoth"]),
            ("RefPairDeep", 31, ["C12", .. structs, "RefBoth"]),
            ("ClassPair", 32, ["SBoth", "C12"]),
            ("ClassPairDeep", 33, ["SBoth", "C12"]),
            ("ClassSplit", 34, ["SBoth", "C12"]),
         };
         Assert.Equivalent(reached.SelectMany(method => method.Types.Select(type => (method.Method, $"{type.Replace("`1", "<T>")}.Dispose()", method.Line))), listed, strict: true);
         Assert.Equivalent(reached.SelectMany(method => method.Types.Select(type => (type, method.Method))), callers, strict: true);
         Assert.Equivalent(reached.SelectMany(method => method.Types.Select(type => (type, method.Line, true))), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// R2 implements IRes for int?, which neither a struct nor an unmanaged type argument can be.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_StructAndUnmanagedConstraints_DoNotReachANullableTypeArgument()
   {
      var code = @"
using System;
using System.Collections;
using System.Collections.Generic;

public interface IRes<X> : IEnumerator<int> { }
public interface ISeq<X> { IRes<X> GetEnumerator(); }
public sealed class R1 : IRes<int> { public int Current => 0; object IEnumerator.Current => 0; public bool MoveNext() => false; public void Reset() { } public void Dispose() { } }
public sealed class R2 : IRes<int?> { public int Current => 0; object IEnumerator.Current => 0; public bool MoveNext() => false; public void Reset() { } public void Dispose() { } }

public static class Uses
{
    public static void Struct<T>(IRes<T> value) where T : struct { using (value) { } }
    public static void Unmanaged<T>(IRes<T> value) where T : unmanaged { using (value) { } }
    public static void StructLoop<T>(ISeq<T> values) where T : struct { foreach (var value in values) { } }
    public static void UnmanagedLoop<T>(ISeq<T> values) where T : unmanaged { foreach (var value in values) { } }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var listed = await ListInsertedCallsAsync(solution, document.Project, [("Uses", "Struct"), ("Uses", "Unmanaged"), ("Uses", "StructLoop"), ("Uses", "UnmanagedLoop")]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, ["R1", "R2"]);

         Assert.Equivalent(
            new[]
            {
               ("Struct", "R1.Dispose()", 13), ("Unmanaged", "R1.Dispose()", 14),
               ("StructLoop", "R1.MoveNext()", 15), ("StructLoop", "R1.Current", 15), ("StructLoop", "R1.Dispose()", 15),
               ("UnmanagedLoop", "R1.MoveNext()", 16), ("UnmanagedLoop", "R1.Current", 16), ("UnmanagedLoop", "R1.Dispose()", 16),
            },
            listed,
            strict: true);
         Assert.Equivalent(
            new[] { ("R1", "Struct"), ("R1", "Unmanaged"), ("R1", "StructLoop"), ("R1", "UnmanagedLoop") },
            callers,
            strict: true);
         Assert.Equivalent(new[] { ("R1", 13, true), ("R1", 14, true), ("R1", 15, true), ("R1", 16, true) }, references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// RN implements IRes for int?, which meets only object, ValueType and its own type as a constraint type, so no
   /// interface constraint of a bound, directly or through a further type parameter. RI implements IRes for int.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_NullableArgumentUnderABound_ReachesOnlyTheBoundsThatObjectOrItselfMeets()
   {
      var code = @"
using System;

public interface I1 { }
public interface IRes<X> : IDisposable { }
public sealed class RI : IRes<int> { public void Dispose() { } }
public sealed class RN : IRes<int?> { public void Dispose() { } }

public static class Uses
{
    public static void Comparable<Y, X>(IRes<X> value) where X : Y where Y : IComparable { using (value) { } }
    public static void Reference<Y, X>(IRes<X> value) where X : Y where Y : class { using (value) { } }
    public static void Creatable<Y, X>(IRes<X> value) where X : Y where Y : new() { using (value) { } }
    public static void Free<Y, X>(IRes<X> value) where X : Y { using (value) { } }
    public static void ComparableDeep<Z, Y, X>(IRes<X> value) where X : Y where Y : Z where Z : IComparable { using (value) { } }
    public static void ReferenceDeep<Z, Y, X>(IRes<X> value) where X : Y where Y : Z where Z : class { using (value) { } }
    public static void Marked<Y, X>(IRes<X> value) where X : Y where Y : I1 { using (value) { } }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         string[] methods = ["Comparable", "Reference", "Creatable", "Free", "ComparableDeep", "ReferenceDeep", "Marked"];
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. methods.Select(method => ("Uses", method))]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, ["RI", "RN"]);

         var reached = new (string Method, int Line, string[] Types)[]
         {
            ("Comparable", 11, ["RI"]),
            ("Reference", 12, ["RI", "RN"]),
            ("Creatable", 13, ["RI", "RN"]),
            ("Free", 14, ["RI", "RN"]),
            ("ComparableDeep", 15, ["RI"]),
            ("ReferenceDeep", 16, ["RI", "RN"]),
            ("Marked", 17, []),
         };
         Assert.Equivalent(reached.SelectMany(method => method.Types.Select(type => (method.Method, $"{type}.Dispose()", method.Line))), listed, strict: true);
         Assert.Equivalent(reached.SelectMany(method => method.Types.Select(type => (type, method.Method))), callers, strict: true);
         Assert.Equivalent(reached.SelectMany(method => method.Types.Select(type => (type, method.Line, true))), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// The struct's X is bound by a type parameter Y, directly or through a further type parameter Z, so an unmanaged X
   /// needs a type argument for Y that it matches and that meets every constraint of Y: itself, object, or an interface
   /// it implements, and for an enum also System.Enum and its interfaces. A bound with class and new() leaves only
   /// object, which meets no interface or Enum constraint, and an enum implements no I1. One, Both and Kind give each
   /// reached struct an unmanaged construction.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_UnmanagedConstraintThroughABound_ReachOnlyTheStructsWhoseBoundAStructArgumentMeets()
   {
      var code = @"
using System;

public interface I1 { }
public interface I2 { }
public interface I12 : I1, I2 { }
public struct One : I1 { }
public struct Both : I12 { }
public enum Kind { A }
public struct QClass<X, Y> : IDisposable where X : Y where Y : class { private X _value; public void Dispose() { } }
public struct QNew<X, Y> : IDisposable where X : Y where Y : new() { private X _value; public void Dispose() { } }
public struct QClassNew<X, Y> : IDisposable where X : Y where Y : class, new() { private X _value; public void Dispose() { } }
public struct QClassNewMarked<X, Y> : IDisposable where X : Y where Y : class, I1, new() { private X _value; public void Dispose() { } }
public struct QMarked<X, Y> : IDisposable where X : Y where Y : I1 { private X _value; public void Dispose() { } }
public struct QClassMarked<X, Y> : IDisposable where X : Y where Y : class, I1 { private X _value; public void Dispose() { } }
public struct QClassPair<X, Y> : IDisposable where X : Y where Y : class, I1, I2 { private X _value; public void Dispose() { } }
public struct QNewMarked<X, Y> : IDisposable where X : Y where Y : I1, new() { private X _value; public void Dispose() { } }
public struct QDeepClassNewMarked<X, Y, Z> : IDisposable where X : Y where Y : Z where Z : class, I1, new() { private X _value; public void Dispose() { } }
public struct QDeepSplit<X, Y, Z> : IDisposable where X : Y where Y : class, Z where Z : I1, new() { private X _value; public void Dispose() { } }
public struct QDeepClassNew<X, Y, Z> : IDisposable where X : Y where Y : Z where Z : class, new() { private X _value; public void Dispose() { } }
public struct QDeepClassMarked<X, Y, Z> : IDisposable where X : Y where Y : class, Z where Z : I1 { private X _value; public void Dispose() { } }
public struct QEnum<X, Y> : IDisposable where X : Y where Y : Enum { private X _value; public void Dispose() { } }
public struct QClassComparable<X, Y> : IDisposable where X : Y where Y : class, IComparable { private X _value; public void Dispose() { } }
public struct QEnumClass<X, Y> : IDisposable where X : Y where Y : class, Enum { private X _value; public void Dispose() { } }
public struct QEnumClassConvertible<X, Y> : IDisposable where X : Y where Y : class, Enum, IConvertible { private X _value; public void Dispose() { } }
public struct QEnumClassMarked<X, Y> : IDisposable where X : Y where Y : class, Enum, I1 { private X _value; public void Dispose() { } }
public struct QEnumNew<X, Y> : IDisposable where X : Y where Y : Enum, new() { private X _value; public void Dispose() { } }
public struct QEnumClassNew<X, Y> : IDisposable where X : Y where Y : class, Enum, new() { private X _value; public void Dispose() { } }
public struct QEnumDeep<X, Y, Z> : IDisposable where X : Y where Y : Z where Z : Enum { private X _value; public void Dispose() { } }
public struct QClassThenEnum<X, Y, Z> : IDisposable where X : Y where Y : class, Z where Z : Enum { private X _value; public void Dispose() { } }
public struct QDeepClassEnum<X, Y, Z> : IDisposable where X : Y where Y : Z where Z : class, Enum { private X _value; public void Dispose() { } }
public struct QDeeperClassEnum<X, Y, W, Z> : IDisposable where X : Y where Y : W where W : Z where Z : class, Enum { private X _value; public void Dispose() { } }
public struct QMarkedEnumBound<X, Y> : IDisposable where X : I1, Y where Y : class, Enum { private X _value; public void Dispose() { } }
public struct QConvertibleEnumBound<X, Y> : IDisposable where X : IConvertible, Y where Y : class, Enum { private X _value; public void Dispose() { } }
public struct QEnumMarked<X> : IDisposable where X : Enum, I1 { private X _value; public void Dispose() { } }
public struct QEnumMarkedBound<X, Y> : IDisposable where X : Enum, Y where Y : class, I1 { private X _value; public void Dispose() { } }

public static class Uses
{
    public static void M<T>(T value) where T : unmanaged, IDisposable { using (value) { } }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var listed = await ListInsertedCallsAsync(solution, document.Project, [("Uses", "M")]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project,
         [
            "QClass`2",
            "QNew`2",
            "QClassNew`2",
            "QClassNewMarked`2",
            "QMarked`2",
            "QClassMarked`2",
            "QClassPair`2",
            "QNewMarked`2",
            "QDeepClassNewMarked`3",
            "QDeepSplit`3",
            "QDeepClassNew`3",
            "QDeepClassMarked`3",
            "QEnum`2",
            "QClassComparable`2",
            "QEnumClass`2",
            "QEnumClassConvertible`2",
            "QEnumClassMarked`2",
            "QEnumNew`2",
            "QEnumClassNew`2",
            "QEnumDeep`3",
            "QClassThenEnum`3",
            "QDeepClassEnum`3",
            "QDeeperClassEnum`4",
            "QMarkedEnumBound`2",
            "QConvertibleEnumBound`2",
            "QEnumMarked`1",
            "QEnumMarkedBound`2",
         ]);

         (string Type, string Display)[] reached =
         [
            ("QClass`2", "QClass<X, Y>"),
            ("QNew`2", "QNew<X, Y>"),
            ("QClassNew`2", "QClassNew<X, Y>"),
            ("QMarked`2", "QMarked<X, Y>"),
            ("QClassMarked`2", "QClassMarked<X, Y>"),
            ("QClassPair`2", "QClassPair<X, Y>"),
            ("QNewMarked`2", "QNewMarked<X, Y>"),
            ("QDeepClassNew`3", "QDeepClassNew<X, Y, Z>"),
            ("QDeepClassMarked`3", "QDeepClassMarked<X, Y, Z>"),
            ("QEnum`2", "QEnum<X, Y>"),
            ("QClassComparable`2", "QClassComparable<X, Y>"),
            ("QEnumClass`2", "QEnumClass<X, Y>"),
            ("QEnumClassConvertible`2", "QEnumClassConvertible<X, Y>"),
            ("QEnumNew`2", "QEnumNew<X, Y>"),
            ("QEnumDeep`3", "QEnumDeep<X, Y, Z>"),
            ("QClassThenEnum`3", "QClassThenEnum<X, Y, Z>"),
            ("QDeepClassEnum`3", "QDeepClassEnum<X, Y, Z>"),
            ("QDeeperClassEnum`4", "QDeeperClassEnum<X, Y, W, Z>"),
            ("QConvertibleEnumBound`2", "QConvertibleEnumBound<X, Y>"),
         ];
         Assert.Equivalent(reached.Select(type => ("M", $"{type.Display}.Dispose()", 40)), listed, strict: true);
         Assert.Equivalent(reached.Select(type => (type.Type, "M")), callers, strict: true);
         Assert.Equivalent(reached.Select(type => (type.Type, 40, true)), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// The loops, usings and awaits have receivers of interface, class, sealed class and type parameter types. The method
   /// Explicit calls MoveNext in a foreach collection, a using resource and a collection initializer, at sites whose
   /// own inserted calls cannot run on an En.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_InsertedCallsOnEachKindOfReceiver_ListOnlyTheReceiversThatCanRunTheMember()
   {
      var code = @"
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

public sealed class Item { }
public sealed class Other { }
public sealed class En : IEnumerator<Item> { public Item Current => new(); object IEnumerator.Current => Current; public bool MoveNext() => false; public void Reset() { } public void Dispose() { } }
public sealed class Items : IEnumerable<Item> { public IEnumerator<Item> GetEnumerator() => new En(); IEnumerator IEnumerable.GetEnumerator() => GetEnumerator(); }
public class Res : IDisposable { public virtual void Dispose() { } }
public class DerivedRes : Res { public override void Dispose() { } }
public sealed class SealedRes : Res { }
public sealed class Waiter : INotifyCompletion { public bool IsCompleted => true; public void GetResult() { } public void OnCompleted(Action next) { } }
public interface IWaitable { Waiter GetAwaiter(); }
public interface ISubWaitable : IWaitable { }
public sealed class Waitable : IWaitable { public Waiter GetAwaiter() => new(); }
public sealed class OtherWaitable : ISubWaitable { public Waiter GetAwaiter() => new(); }

public static class Uses
{
    public static void ItemLoop(IEnumerable<Item> items) { foreach (var item in items) { } }
    public static void OtherLoop(IEnumerable<Other> others) { foreach (var other in others) { } }
    public static void ObjectLoop(IEnumerable<object> values) { foreach (var value in values) { } }
    public static void PlainLoop(IEnumerable values) { foreach (var value in values) { } }
    public static void SealedLoop(Items items) { foreach (var item in items) { } }
    public static void ItemParameterLoop<T>(T items) where T : IEnumerable<Item> { foreach (var item in items) { } }
    public static void OtherParameterLoop<T>(T others) where T : IEnumerable<Other> { foreach (var other in others) { } }
    public static void AnyRelease(IDisposable resource) { using (resource) { } }
    public static void BaseRelease(Res resource) { using (resource) { } }
    public static void SealedRelease(SealedRes resource) { using (resource) { } }
    public static void DerivedRelease(DerivedRes resource) { using (resource) { } }
    public static void SealedParameterRelease<T>(T resource) where T : SealedRes { using (resource) { } }
    public static async Task Wait(IWaitable value) { await value; }
    public static async Task WaitSub(ISubWaitable value) { await value; }
    public static void Explicit(IEnumerable<Other> others, SealedRes resource, IEnumerator<Item> cursor)
    {
        foreach (var other in Pick(cursor.MoveNext(), others)) { }
        using (Pick(cursor.MoveNext(), resource)) { }
        var flags = new List<bool> { cursor.MoveNext() };
    }

    private static T Pick<T>(bool flag, T value) => value;
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         var uses = compilation.GetTypeByMetadataName("Uses") ?? throw new InvalidOperationException("The code declares Uses");
         string[] members = ["En.MoveNext()", "DerivedRes.Dispose()", "Waitable.GetAwaiter()"];
         var inserted = new List<(string Callee, string Method, int Line, int Column)>();
         foreach (var method in uses.GetMembers().OfType<IMethodSymbol>().Where(method => method.MethodKind == MethodKind.Ordinary))
         {
            inserted.AddRange((await OutgoingCalls.FindAsync(method, solution, CT))
               .Where(call => call.Kind != OutgoingCallKind.Explicit && members.Contains(call.Callee.ToDisplayString()))
               .Select(call => (call.Callee.ToDisplayString(), method.Name, Line(call.Location), Column(call.Location))));
         }

         var reported = new List<(string Callee, string Method, int Line, int Column)>();
         var implicitReferences = new List<(string Callee, int Line, int Column)>();
         foreach (var (type, name) in new[] { ("En", "MoveNext"), ("DerivedRes", "Dispose"), ("Waitable", "GetAwaiter") })
         {
            var member = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers(name) ?? []);
            foreach (var caller in await ReferenceSearch.FindCallersAsync(member, solution, CT))
               reported.AddRange(caller.Locations.Select(location => (member.ToDisplayString(), caller.CallingSymbol?.Name ?? "", Line(location), Column(location))));
            implicitReferences.AddRange((await ReferenceSearch.FindReferencesAsync(member, solution, CT))
               .Where(reference => reference.IsImplicit)
               .Select(reference => (member.ToDisplayString(), Line(reference.Location), Column(reference.Location))));
         }

         (string Callee, string Method, int Line, int Column)[] reachable =
         [
            ("En.MoveNext()", "ItemLoop", 23, 60), ("En.MoveNext()", "ObjectLoop", 25, 65), ("En.MoveNext()", "PlainLoop", 26, 56),
            ("En.MoveNext()", "SealedLoop", 27, 50), ("En.MoveNext()", "ItemParameterLoop", 28, 84),
            ("DerivedRes.Dispose()", "AnyRelease", 30, 59), ("DerivedRes.Dispose()", "BaseRelease", 31, 52), ("DerivedRes.Dispose()", "DerivedRelease", 33, 62),
            ("Waitable.GetAwaiter()", "Wait", 35, 54),
         ];
         Assert.Equivalent(reachable, inserted, strict: true);
         Assert.Equivalent(reachable.Select(site => (site.Callee, site.Line, site.Column)), implicitReferences, strict: true);
         Assert.Equivalent(
            reachable.Concat([("En.MoveNext()", "Explicit", 39, 43), ("En.MoveNext()", "Explicit", 40, 28), ("En.MoveNext()", "Explicit", 41, 45)]),
            reported,
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// The sites in the fixture project that use each member, as find_callers lists them, and whether each is implicit.
   /// The loops over IEnumerable&lt;object&gt; and over IEnumerable&lt;T&gt; can run ParityOneCursor, through covariance and
   /// with ParityOneItem for T. The other loops and the using on ParitySealedResource cannot.
   /// </summary>
   private static readonly Dictionary<string, (string Caller, string File, int Line, int Column, bool IsImplicit)[]> ReachingSites = new()
   {
      ["ParityOneCursor.MoveNext"] =
      [
         ("Loops", "CompilerInsertedDispatch.cs", 199, 7, true),
         ("Count", "CompilerInsertedGenericReceivers.cs", 40, 7, true),
         ("OneEnumerator", Fixture, 544, 7, true),
      ],
      ["ParityOneCursor.Current"] =
      [
         ("Loops", "CompilerInsertedDispatch.cs", 199, 7, true),
         ("Count", "CompilerInsertedGenericReceivers.cs", 40, 7, true),
         ("System.Collections.IEnumerator.Current", Fixture, 459, 34, false),
         ("OneEnumerator", Fixture, 544, 7, true),
      ],
      ["ParityDerivedResource.Dispose"] =
      [
         ("Unsealed", Fixture, 558, 7, true),
         ("Derived", Fixture, 565, 7, true),
      ],
   };

   [Theory]
   [InlineData("ParityOneCursor.MoveNext")]
   [InlineData("ParityOneCursor.Current")]
   [InlineData("ParityDerivedResource.Dispose")]
   public async Task FindCallersAndFindReferences_InsertedCallThroughABaseOrInterfaceMember_ListOnlyTheSitesWhoseReceiverCanRunTheMember(string member)
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var compilation = await solution.Projects.First().GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var symbol = FindMember(compilation, member);

      var callers = await ReferenceSearch.FindCallersAsync(symbol, solution, CT);
      var references = await ReferenceSearch.FindReferencesAsync(symbol, solution, CT);

      Assert.Equivalent(
         ReachingSites[member].Select(site => (site.Caller, site.File, site.Line, site.Column)),
         callers.SelectMany(caller => caller.Locations.Select(location => (caller.CallingSymbol?.Name ?? "", FileName(location), Line(location), Column(location)))),
         strict: true);
      Assert.Equivalent(
         ReachingSites[member].Where(site => site.IsImplicit).Select(site => (site.File, site.Line, site.Column)),
         references.Where(reference => reference.IsImplicit).Select(reference => (FileName(reference.Location), Line(reference.Location), Column(reference.Location))),
         strict: true);
   }

   /// <summary>
   /// The callees of the inserted calls in the fixture methods, each with the sites inside those methods where
   /// get_outgoing_calls lists it and where find_callers lists it. Find-callers also lists a site under each member
   /// that a callee listed there overrides or implements.
   /// </summary>
   [Fact]
   public async Task FindCallers_CalleesOfInsertedCalls_ListInTheFixtureMethodsExactlyTheSitesThatOutgoingCallsLists()
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var service = new SymbolLookupService(_fixture.Workspace);
      var callsByMethod = new List<(string Key, IMethodSymbol Method, List<OutgoingCall> Calls)>();
      foreach (var key in ExpectedCalls.Keys)
      {
         var method = (await service.FindSingleAsync<IMethodSymbol>(Lookup(key), m => m.IsCallableMethod(), CT)).Symbol;
         callsByMethod.Add((key, method.PartialImplementationPart ?? method, await OutgoingCalls.FindAsync(method, solution, CT)));
      }

      var callees = callsByMethod
         .SelectMany(entry => entry.Calls)
         .Where(call => call.Kind != OutgoingCallKind.Explicit)
         .Select(call => call.Callee)
         .Distinct(ReferenceSearch.DeclarationComparer.Instance)
         .ToList();
      Assert.NotEmpty(callees);
      var differences = new List<string>();
      foreach (var callee in callees)
      {
         var listed = callsByMethod
            .SelectMany(entry => entry.Calls
               .Where(call => ReferenceSearch.DeclarationComparer.Instance.Equals(call.Callee, callee))
               .Select(call => (entry.Key, Line(call.Location), Column(call.Location))))
            .Distinct()
            .Order()
            .ToList();
         var reported = new List<(string Key, int Line, int Column)>();
         foreach (var caller in await ReferenceSearch.FindCallersAsync(callee, solution, CT))
         {
            foreach (var (key, _, calls) in callsByMethod.Where(entry => IsDeclaredIn(caller.CallingSymbol, entry.Method)))
            {
               reported.AddRange(caller.Locations
                  .Where(location => calls.Any(call => IsAt(call.Location, location) && ReferenceSearch.DeclarationComparer.Instance.Equals(call.Callee, callee))
                     || !calls.Any(call => IsAt(call.Location, location) && OverridesOrImplements(call.Callee, callee)))
                  .Select(location => (key, Line(location), Column(location))));
            }
         }

         var found = reported.Distinct().Order().ToList();
         if (!listed.SequenceEqual(found))
            differences.Add($"{callee.ToDisplayString()}: get_outgoing_calls lists [{string.Join(", ", listed)}], find_callers lists [{string.Join(", ", found)}]");
      }

      Assert.True(differences.Count == 0, string.Join("\n", differences));
   }

   /// <summary>
   /// Returns whether <paramref name="member"/> overrides or implements <paramref name="baseMember"/>, directly or
   /// through other members, as the compiler binds them.
   /// </summary>
   private static bool OverridesOrImplements(ISymbol member, ISymbol baseMember)
   {
      var pending = new Stack<ISymbol>([member]);
      var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
      while (pending.TryPop(out var current))
      {
         if (!seen.Add(current.OriginalDefinition))
            continue;

         if (!ReferenceEquals(current, member) && ReferenceSearch.DeclarationComparer.Instance.Equals(current.OriginalDefinition, baseMember.OriginalDefinition))
            return true;

         IEnumerable<ISymbol?> declared = current switch
         {
            IMethodSymbol method => [method.OverriddenMethod, .. method.ExplicitInterfaceImplementations],
            IPropertySymbol property => [property.OverriddenProperty, .. property.ExplicitInterfaceImplementations],
            _ => [],
         };
         foreach (var candidate in declared.OfType<ISymbol>())
            pending.Push(candidate);

         var implemented = current.ContainingType.AllInterfaces
            .SelectMany(contract => contract.GetMembers())
            .Where(candidate => SymbolEqualityComparer.Default.Equals(current.ContainingType.FindImplementationForInterfaceMember(candidate)?.OriginalDefinition, current.OriginalDefinition));
         foreach (var candidate in implemented)
            pending.Push(candidate);
      }

      return false;
   }

   /// <summary>
   /// Returns, for the Dispose of each type, the methods that find_callers lists and the references that
   /// find_references lists, each reference as its line and whether it is implicit.
   /// </summary>
   private static async Task<(List<(string Type, string Caller)> Callers, List<(string Type, int Line, bool IsImplicit)> References)>
      FindDisposeCallersAndReferencesAsync(Solution solution, Project project, string[] types)
   {
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
      var callers = new List<(string Type, string Caller)>();
      var references = new List<(string Type, int Line, bool IsImplicit)>();
      foreach (var type in types)
      {
         var dispose = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers("Dispose") ?? []);
         foreach (var caller in await ReferenceSearch.FindCallersAsync(dispose, solution, CT))
            callers.Add((type, caller.CallingSymbol?.Name ?? ""));
         foreach (var reference in await ReferenceSearch.FindReferencesAsync(dispose, solution, CT))
            references.Add((type, Line(reference.Location), reference.IsImplicit));
      }

      return (callers, references);
   }

   /// <summary>
   /// Two target frameworks of Lib each compile Lib.cs, and each App target references its Lib target, so the search
   /// finds one copy of AppBase.Dispose in each App target.
   /// </summary>
   [Theory]
   [InlineData("Lib(a)")]
   [InlineData("Lib(b)")]
   public async Task OutgoingCalls_ImplementationInEachTargetFramework_ListsTheCalleeOnce(string caller)
   {
      var lib = @"
using System;

namespace L
{
    public interface ILib : IDisposable { }

    public static class Uses
    {
        public static void Both(ILib resource, IDisposable other) { using (resource) { } using (other) { } }
    }
}";
      var app = @"
namespace A
{
    public class AppBase : L.ILib { public void Dispose() { } }
}";
      using var workspace = new AdhocWorkspace();
      var (solution, libA) = AddProject(workspace.CurrentSolution, "Lib(a)", "Lib", [], [("Lib.cs", lib)]);
      (solution, var libB) = AddProject(solution, "Lib(b)", "Lib", [], [("Lib.cs", lib)]);
      (solution, _) = AddProject(solution, "App(b)", "App", [], [("App.cs", app)], [libB]);
      (solution, _) = AddProject(solution, "App(a)", "App", [], [("App.cs", app)], [libA]);
      var libDocument = (solution.GetProject(caller == "Lib(a)" ? libA : libB) ?? throw new InvalidOperationException("The solution holds the project")).Documents.Single();
      var workspaceView = FakeWorkspace(solution, libDocument);
      var lookup = new LookupByPosition { FilePath = libDocument.FilePath ?? "", Line = 10, Column = 28 };

      var callees = await new GetOutgoingCallsTool(workspaceView, new SymbolLookupService(workspaceView)).GetOutgoingCallsAsync(lookup, cancellationToken: CT);
      var analysis = await new AnalyzeMethodTool(workspaceView, new SymbolLookupService(workspaceView))
         .AnalyzeMethodAsync(lookup, IncludeCalls.Outgoing, cancellationToken: CT);

      Assert.Equal([("A.AppBase.Dispose", Kinds(OutgoingCallKind.Using))], (callees.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
         .Select(c => ($"{c.Symbol.ContainingType}.{c.Symbol.Name}", Kinds([.. c.CallKinds]))));
      Assert.Equal(1, callees.Data.OutgoingCallCount);
      Assert.Equal(
         [("A.AppBase.Dispose", 10, 69, OutgoingCallKind.Using), ("A.AppBase.Dispose", 10, 90, OutgoingCallKind.Using)],
         (analysis.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
            .Select(c => ($"{c.Symbol.ContainingType}.{c.Symbol.Name}", c.CallSite.Line, c.CallSite.Column, c.Kind)));
      Assert.Equal(2, analysis.Data.OutgoingCallCount);
   }

   /// <summary>
   /// A foreach makes four calls at its keyword, which come in the order of the callees' names.
   /// </summary>
   [Fact]
   public async Task AnalyzeMethod_CallsAtOneSite_ComeInTheOrderOfTheCalleesNames()
   {
      var result = await new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .AnalyzeMethodAsync(new LookupByName { Name = "ParityUses.Loop" }, IncludeCalls.Outgoing, cancellationToken: CT);

      Assert.Equal(
         ["ParityEnumerator.Current", "ParityEnumerator.Dispose", "ParityEnumerator.MoveNext", "ParitySequence.GetEnumerator"],
         (result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls")).Select(c => Describe(c.Symbol)));
   }

   /// <summary>
   /// The compiler declares a record's two Equals and two constructors, and a primary-constructor struct's two
   /// constructors, at their type's name, so each pair shares a location.
   /// </summary>
   [Fact]
   public async Task GetOutgoingCalls_GeneratedMembersAtOneLocation_ListsEachAsItsOwnCallee()
   {
      var code = @"
public record R;
public struct S(int x) { public int X => x; }

public record D : R
{
    public D(D other) : base(other)
    {
        var fresh = new R();
        var same = ((R)other).Equals((R)other);
        var equal = ((R)other).Equals((object)other);
        var empty = new S();
        var five = new S(5);
    }
}";
      using var workspace = new AdhocWorkspace();
      var (solution, projectId) = AddProject(workspace.CurrentSolution, "Records", "Records", [], [("Records.cs", code)]);
      var document = (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).Documents.Single();
      var view = FakeWorkspace(solution, document);

      var callees = await new GetOutgoingCallsTool(view, new SymbolLookupService(view))
         .GetOutgoingCallsAsync(new LookupByPosition { FilePath = document.FilePath ?? "", Line = 7, Column = 12 }, cancellationToken: CT);

      Assert.Equal(
         ["R.R(R original)", "R.R()", "bool R.Equals(R? other)", "bool R.Equals(object? obj)", "S.S()", "S.S(int x)"],
         (callees.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls")).Select(c => Signature(c.Symbol)));
      Assert.Equal(6, callees.Data.OutgoingCallCount);
   }

   /// <summary>
   /// Two projects compile one file whose #if puts the same code in namespace N1 in the first project and in N2 in the
   /// second, so the two Res types share a location but not a documentation ID.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task GetOutgoingCalls_SameCodeInAnotherNamespacePerProject_ListsTwoCallees(bool sameAssemblyName)
   {
      var shared = @"
using System;

#if FIRST
namespace N1
#else
namespace N2
#endif
{
    public sealed class Res : IDisposable { public void Dispose() { } }

    public static class Uses
    {
        public static void M(IDisposable resource) { using (resource) { } }
    }
}";
      using var workspace = new AdhocWorkspace();
      var (solution, first) = AddProject(workspace.CurrentSolution, "First", sameAssemblyName ? "Linked" : "First", ["FIRST"], [("Shared.cs", shared)]);
      (solution, _) = AddProject(solution, "Second", sameAssemblyName ? "Linked" : "Second", [], [("Shared.cs", shared)]);
      var document = (solution.GetProject(first) ?? throw new InvalidOperationException("The solution holds the project")).Documents.Single();
      var view = FakeWorkspace(solution, document);

      var callees = await new GetOutgoingCallsTool(view, new SymbolLookupService(view))
         .GetOutgoingCallsAsync(new LookupByPosition { FilePath = document.FilePath ?? "", Line = 14, Column = 28 }, cancellationToken: CT);

      Assert.Equivalent(
         new[] { "N1.Res.Dispose", "N2.Res.Dispose" },
         (callees.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls")).Select(c => $"{c.Symbol.ContainingType}.{c.Symbol.Name}"),
         strict: true);
      Assert.Equal(2, callees.Data.OutgoingCallCount);
   }

   private static IReadOnlyWorkspace FakeWorkspace(Solution solution, Document document)
   {
      var view = A.Fake<IReadOnlyWorkspace>();
      A.CallTo(() => view.Solution).Returns(solution);
      A.CallTo(() => view.EnsureSolutionLoaded()).Returns(solution);
      A.CallTo(() => view.UseAbsolutePaths).Returns(true);
      A.CallTo(() => view.FormatPath(A<string?>._)).ReturnsLazily((string? path) => path ?? "");
      A.CallTo(() => view.GetDocumentAsync(A<string>._, A<CancellationToken>._)).Returns(document);
      return view;
   }

   private static string Signature(SymbolResponse symbol) => symbol switch
   {
      MethodSymbolResponse { Signature: { } signature } => signature,
      ConstructorSymbolResponse { Signature: { } signature } => signature,
      _ => $"{symbol.ContainingType}.{symbol.Name}",
   };

   private static (Solution Solution, ProjectId Project) AddProject(
      Solution solution, string name, string assemblyName, string[] symbols, (string File, string Code)[] files, ProjectId[]? references = null)
   {
      var projectId = ProjectId.CreateNewId();
      solution = solution.AddProject(ProjectInfo.Create(
         projectId,
         VersionStamp.Create(),
         name,
         assemblyName,
         LanguageNames.CSharp,
         compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
         parseOptions: new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: symbols),
         metadataReferences: TestHelpers.CoreReferences,
         projectReferences: (references ?? []).Select(reference => new ProjectReference(reference))));
      foreach (var (fileName, code) in files)
         solution = solution.AddDocument(DocumentId.CreateNewId(projectId), fileName, SourceText.From(code), filePath: Path.Combine(Path.GetTempPath(), "OutgoingLinked", fileName));

      return (solution, projectId);
   }

   /// <summary>
   /// Returns the calls that the compiler inserts in each method, each as the method, the callee and the line, after
   /// asserting that find_callers lists each of them.
   /// </summary>
   private static async Task<List<(string Method, string Callee, int Line)>> ListInsertedCallsAsync(
      Solution solution, Project project, (string Type, string Method)[] methods)
   {
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
      var listed = new List<(string Method, string Callee, int Line)>();
      foreach (var (type, name) in methods)
      {
         var method = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers(name).OfType<IMethodSymbol>() ?? []);
         listed.AddRange((await OutgoingCalls.FindAsync(method, solution, CT))
            .Where(call => call.Kind != OutgoingCallKind.Explicit)
            .Select(call => (name, call.Callee.ToDisplayString(), Line(call.Location))));
         await AssertFindCallersListsEachInsertedCallAsync(solution, method);
      }

      return listed;
   }

   private static async Task AssertFindCallersListsEachInsertedCallAsync(Solution solution, IMethodSymbol method)
   {
      foreach (var call in (await OutgoingCalls.FindAsync(method, solution, CT)).Where(call => call.Kind != OutgoingCallKind.Explicit))
      {
         var callers = await ReferenceSearch.FindCallersAsync(call.Callee, solution, CT);
         Assert.True(
            callers.Any(c => IsDeclaredIn(c.CallingSymbol, method) && c.Locations.Any(l => IsAt(l, call.Location))),
            $"find_callers on {call.Callee.ToDisplayString()} does not list {method.Name} at {Line(call.Location)}:{Column(call.Location)}");
      }
   }

   /// <summary>
   /// The type implements IEnumerable&lt;T&gt; for two type arguments, and a type parameter without constraints has no
   /// type whose members an inserted call could reach.
   /// </summary>
   [Fact]
   public async Task OutgoingCalls_InsertedCall_ReachesTheImplementationOfTheReceiversConstruction()
   {
      var code = @"
using System;
using System.Collections;
using System.Collections.Generic;

public sealed class Multi : IEnumerable<int>, IEnumerable<string>
{
    IEnumerator<int> IEnumerable<int>.GetEnumerator() => throw new InvalidOperationException();
    IEnumerator<string> IEnumerable<string>.GetEnumerator() => throw new InvalidOperationException();
    IEnumerator IEnumerable.GetEnumerator() => throw new InvalidOperationException();
}

public sealed class Res : IDisposable
{
    public void Dispose() { }
}

public static class Uses
{
    public static void Ints(IEnumerable<int> items) { foreach (var item in items) { } }
    public static void Strings(IEnumerable<string> items) { foreach (var item in items) { } }
    public static void Objects(IEnumerable<object> items) { foreach (var item in items) { } }
    public static void Free<T>(T value) { }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         var uses = compilation.GetTypeByMetadataName("Uses") ?? throw new InvalidOperationException("The code declares Uses");
         var listed = new List<(string Method, string Callee, int Line, OutgoingCallKind Kind)>();
         foreach (var name in new[] { "Ints", "Strings", "Objects" })
         {
            var method = Assert.Single(uses.GetMembers(name).OfType<IMethodSymbol>());
            listed.AddRange((await OutgoingCalls.FindAsync(method, workspace.CurrentSolution, CT)).Select(c => (name, c.Callee.ToDisplayString(), Line(c.Location), c.Kind)));
         }

         var free = Assert.Single(uses.GetMembers("Free").OfType<IMethodSymbol>());
         var dispose = Assert.Single(compilation.GetSpecialType(SpecialType.System_IDisposable).GetMembers("Dispose"));
         var unconstrained = await ReferenceSearch.FindInsertedCallTargetsAsync(dispose, [free.TypeParameters[0]], workspace.CurrentSolution, CT);

         Assert.Equal(
            [
               ("Ints", "Multi.System.Collections.Generic.IEnumerable<int>.GetEnumerator()", 20, OutgoingCallKind.ForEach),
               ("Strings", "Multi.System.Collections.Generic.IEnumerable<string>.GetEnumerator()", 21, OutgoingCallKind.ForEach),
               ("Objects", "Multi.System.Collections.Generic.IEnumerable<string>.GetEnumerator()", 22, OutgoingCallKind.ForEach),
            ],
            listed);
         Assert.Empty(unconstrained);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// The enumerators and the resource have interface types, as in a loop over an IEnumerable&lt;int&gt;, a loop over a
   /// collection whose GetEnumerator returns IEnumerator&lt;int&gt;, and a using on an IDisposable.
   /// </summary>
   [Fact]
   public async Task OutgoingCalls_ImplicitDispatch_ListFrameworkInterfaceCallsUnderTheirImplementations()
   {
      var code = @"
using System;
using System.Collections;
using System.Collections.Generic;

public sealed class En : IEnumerator<int>
{
    public int Current => 0;
    object IEnumerator.Current => Current;
    public bool MoveNext() => false;
    public void Reset() { }
    public void Dispose() { }
}

public sealed class Coll : IEnumerable<int>
{
    public IEnumerator<int> GetEnumerator() => new En();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class Res : IDisposable
{
    public void Dispose() { }
}

public static class Uses
{
    public static void M(IEnumerable<int> sequence, Coll collection, IDisposable resource)
    {
        foreach (var item in sequence) { }
        foreach (var item in collection) { }
        using (resource) { }
    }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         var method = Assert.Single(compilation.GetTypeByMetadataName("Uses")?.GetMembers("M").OfType<IMethodSymbol>() ?? []);
         var members = new[] { "En", "Coll", "Res" }
            .SelectMany(name => compilation.GetTypeByMetadataName(name)?.GetMembers() ?? [])
            .Where(member => member is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation } or IPropertySymbol)
            .ToList();

         var calls = await OutgoingCalls.FindAsync(method, workspace.CurrentSolution, CT);

         var listed = calls.Select(c => (c.Callee.ToDisplayString(), Line(c.Location), Column(c.Location), c.Kind)).ToList();
         Assert.Equivalent(
            new[]
            {
               ("Coll.GetEnumerator()", 30, 9, OutgoingCallKind.ForEach),
               ("En.MoveNext()", 30, 9, OutgoingCallKind.ForEach),
               ("En.Current", 30, 9, OutgoingCallKind.ForEach),
               ("En.Dispose()", 30, 9, OutgoingCallKind.ForEach),
               ("Coll.GetEnumerator()", 31, 9, OutgoingCallKind.ForEach),
               ("En.MoveNext()", 31, 9, OutgoingCallKind.ForEach),
               ("En.Current", 31, 9, OutgoingCallKind.ForEach),
               ("En.Dispose()", 31, 9, OutgoingCallKind.ForEach),
               ("En.Dispose()", 32, 9, OutgoingCallKind.Using),
               ("Res.Dispose()", 32, 9, OutgoingCallKind.Using),
            },
            listed,
            strict: true);
         var reported = new List<(string, int, int)>();
         foreach (var member in members)
         {
            foreach (var caller in await ReferenceSearch.FindCallersAsync(member, workspace.CurrentSolution, CT))
            {
               if (caller.CallingSymbol?.Name == "M")
                  reported.AddRange(caller.Locations.Select(l => (member.ToDisplayString(), Line(l), Column(l))));
            }
         }

         Assert.Equivalent(reported, listed.Select(l => (l.Item1, l.Item2, l.Item3)), strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   private SymbolLookup Lookup(string method) => method switch
   {
      "ParityDerived()" => new LookupByPosition { FilePath = _fixture.GetPath(Fixture), Line = 265, Column = 11 },
      "ParityDerived(int)" => new LookupByPosition { FilePath = _fixture.GetPath(Fixture), Line = 270, Column = 11 },
      _ => new LookupByName { Name = method },
   };

   private async Task<ToolResult<OutgoingCallsResponse>> GetOutgoingCallsAsync(SymbolLookup lookup) =>
      await new GetOutgoingCallsTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .GetOutgoingCallsAsync(lookup, cancellationToken: CT);

   private static List<(string Callee, string Kinds)> Callees(ToolResult<OutgoingCallsResponse> result) =>
      [.. (result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
         .Select(c => (Describe(c.Symbol), Kinds([.. c.CallKinds])))];

   private static string Kinds(params OutgoingCallKind[] kinds) => string.Join(", ", kinds);

   /// <summary>
   /// Asserts that find_callers on each callee of the method lists the call's site under the method, or under a local
   /// function that the method declares.
   /// </summary>
   private async Task AssertFindCallersListsEachCallAsync(SymbolLookup lookup)
   {
      var method = (await new SymbolLookupService(_fixture.Workspace).FindSingleAsync<IMethodSymbol>(lookup, m => m.IsCallableMethod(), CT)).Symbol;
      var caller = method.PartialImplementationPart ?? method;
      var solution = _fixture.Workspace.EnsureSolutionLoaded();

      var calls = await OutgoingCalls.FindAsync(method, solution, CT);

      Assert.NotEmpty(calls);
      foreach (var call in calls)
      {
         var callers = await ReferenceSearch.FindCallersAsync(call.Callee, solution, CT);
         Assert.True(
            callers.Any(c => IsDeclaredIn(c.CallingSymbol, caller) && c.Locations.Any(l => IsAt(l, call.Location))),
            $"find_callers on {call.Callee.ToDisplayString()} does not list {caller.Name} at {Line(call.Location)}:{Column(call.Location)}");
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

   private static string FileName(Location location) => Path.GetFileName(location.SourceTree?.FilePath ?? "");

   private static string Describe(SymbolResponse symbol) =>
      $"{symbol.ContainingType}.{symbol.Name}".Replace("ReferenceSearchTestProject.", "");
}
