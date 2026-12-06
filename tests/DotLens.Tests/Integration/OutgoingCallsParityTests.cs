using System.Diagnostics;
using DotLens.Infrastructure;
using DotLens.Infrastructure.Results;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Analysis;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Navigation;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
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
   /// The calls of each fixture method under the members they bind to, by the name or position that the tests look the
   /// method up with, each as the callee's type and name, the site's line and column, and the kind. Each call is also
   /// listed under the members of <see cref="SourceHierarchy"/>.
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
         ("System.Runtime.CompilerServices.INotifyCompletion.OnCompleted", 301, 70, OutgoingCallKind.Await),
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
         ("System.Runtime.CompilerServices.INotifyCompletion.OnCompleted", 306, 7, OutgoingCallKind.Await),
      ],
      ["ParityUses.AsyncRelease"] =
      [
         ("ParityAsyncResource.DisposeAsync", 313, 7, OutgoingCallKind.Using),
         ("System.Threading.Tasks.ValueTask.GetAwaiter", 313, 7, OutgoingCallKind.Await),
         ("System.Runtime.CompilerServices.ValueTaskAwaiter.IsCompleted", 313, 7, OutgoingCallKind.Await),
         ("System.Runtime.CompilerServices.ValueTaskAwaiter.GetResult", 313, 7, OutgoingCallKind.Await),
         ("System.Runtime.CompilerServices.ICriticalNotifyCompletion.UnsafeOnCompleted", 313, 7, OutgoingCallKind.Await),
      ],
      ["ParityUses.Release"] =
      [
         ("ParityResource.Dispose", 320, 7, OutgoingCallKind.Using),
      ],
      ["ParityUses.GenericRelease"] =
      [
         ("System.IDisposable.Dispose", 328, 7, OutgoingCallKind.Using),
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
         ("System.Index.op_Implicit", 348, 27, OutgoingCallKind.Conversion),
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
         ("System.Runtime.CompilerServices.INotifyCompletion.OnCompleted", 382, 7, OutgoingCallKind.Await),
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
         ("System.Func<TResult>.Invoke", 404, 18, OutgoingCallKind.DelegateInvoke),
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
         ("System.Collections.IEnumerator.MoveNext", 537, 7, OutgoingCallKind.ForEach),
         ("System.Collections.Generic.IEnumerator<T>.Current", 537, 7, OutgoingCallKind.ForEach),
         ("System.IDisposable.Dispose", 537, 7, OutgoingCallKind.ForEach),
      ],
      ["ParityDispatchUses.OneEnumerator"] =
      [
         ("ParityOneItems.GetEnumerator", 544, 7, OutgoingCallKind.ForEach),
         ("System.Collections.IEnumerator.MoveNext", 544, 7, OutgoingCallKind.ForEach),
         ("System.Collections.Generic.IEnumerator<T>.Current", 544, 7, OutgoingCallKind.ForEach),
         ("System.IDisposable.Dispose", 544, 7, OutgoingCallKind.ForEach),
      ],
      ["ParityDispatchUses.TwoEnumerators"] =
      [
         ("ParityTwoItems.GetEnumerator", 551, 7, OutgoingCallKind.ForEach),
         ("System.Collections.IEnumerator.MoveNext", 551, 7, OutgoingCallKind.ForEach),
         ("System.Collections.Generic.IEnumerator<T>.Current", 551, 7, OutgoingCallKind.ForEach),
         ("System.IDisposable.Dispose", 551, 7, OutgoingCallKind.ForEach),
      ],
      ["ParityDispatchUses.Unsealed"] =
      [
         ("ParityBaseResource.Dispose", 558, 7, OutgoingCallKind.Using),
      ],
      ["ParityDispatchUses.Derived"] =
      [
         ("ParityBaseResource.Dispose", 565, 7, OutgoingCallKind.Using),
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
         ("ParityBaseHandle.Dispose", 667, 7, OutgoingCallKind.Using),
      ],
      ["ParityReachUses.MiddleRelease"] =
      [
         ("ParityBaseHandle.Dispose", 674, 7, OutgoingCallKind.Using),
      ],
      ["ParityReachUses.BaseRelease"] =
      [
         ("ParityBaseHandle.Dispose", 681, 7, OutgoingCallKind.Using),
      ],
      ["ParityDispatchUses.Sealed"] =
      [
         ("ParityBaseResource.Dispose", 572, 7, OutgoingCallKind.Using),
      ],
      ["ParityEdgeUses.DefaultDeconstruct"] =
      [
         ("IParityDefaultPair.Deconstruct", 829, 7, OutgoingCallKind.Deconstruction),
      ],
      ["ParityEdgeUses.OverrideDeconstruct"] =
      [
         ("IParityDefaultPair.Deconstruct", 835, 7, OutgoingCallKind.Deconstruction),
      ],
      ["ParityEdgeUses.SealedDeconstruct"] =
      [
         ("IParitySealedPair.Deconstruct", 841, 7, OutgoingCallKind.Deconstruction),
      ],
      ["ParityEdgeUses.ClassAndInterface"] =
      [
         ("System.IDisposable.Dispose", 848, 7, OutgoingCallKind.Using),
      ],
      ["ParityEdgeUses.StructAndInterface"] =
      [
         ("System.IDisposable.Dispose", 856, 7, OutgoingCallKind.Using),
      ],
      ["ParityEdgeUses.InterfaceOnly"] =
      [
         ("System.IDisposable.Dispose", 864, 7, OutgoingCallKind.Using),
      ],
      ["ParityEdgeUses.StructRelease"] =
      [
         ("ParityGuardStruct.Dispose", 871, 7, OutgoingCallKind.Using),
      ],
      ["ParityEdgeUses.IntFeed"] =
      [
         ("IParityFeed<T>.GetEnumerator", 878, 7, OutgoingCallKind.ForEach),
         ("System.Collections.IEnumerator.MoveNext", 878, 7, OutgoingCallKind.ForEach),
         ("System.Collections.Generic.IEnumerator<T>.Current", 878, 7, OutgoingCallKind.ForEach),
         ("System.IDisposable.Dispose", 878, 7, OutgoingCallKind.ForEach),
      ],
      ["ParityEdgeUses.StringFeed"] =
      [
         ("IParityFeed<T>.GetEnumerator", 885, 7, OutgoingCallKind.ForEach),
         ("System.Collections.IEnumerator.MoveNext", 885, 7, OutgoingCallKind.ForEach),
         ("System.Collections.Generic.IEnumerator<T>.Current", 885, 7, OutgoingCallKind.ForEach),
         ("System.IDisposable.Dispose", 885, 7, OutgoingCallKind.ForEach),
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
   /// The fixture method that makes the calls of each shape that the scan for inserted calls finds.
   /// </summary>
   private static readonly Dictionary<ImplicitCallShapes, string> MethodsByShape = new()
   {
      [ImplicitCallShapes.PositionalPattern] = "ParityUses.Positional",
      [ImplicitCallShapes.Await] = "ParityUses.Await",
      [ImplicitCallShapes.AsyncForEach] = "ParityUses.AsyncLoop",
      [ImplicitCallShapes.ForEachDispose] = "ParityUses.Loop",
      [ImplicitCallShapes.ForEach] = "ParityUses.Loop",
      [ImplicitCallShapes.Deconstruction] = "ParityUses.Deconstruct",
      [ImplicitCallShapes.CollectionInitializer] = "ParityUses.Initialize",
      [ImplicitCallShapes.AsyncUsing] = "ParityUses.AsyncRelease",
      [ImplicitCallShapes.Query] = "ParityUses.Query",
      [ImplicitCallShapes.InterpolatedStringHandler] = "ParityUses.Interpolate",
      [ImplicitCallShapes.Fixed] = "ParityUses.Pin",
      [ImplicitCallShapes.IndexOrRange] = "ParityUses.IndexAndRange",
      [ImplicitCallShapes.ListPattern] = "ParityUses.ListPattern",
      [ImplicitCallShapes.DelegateInvoke] = "ParityUses.Callback",
      [ImplicitCallShapes.Conversion] = "ParityUses.Convert",
      [ImplicitCallShapes.TrueOrFalse] = "ParityUses.Condition",
      [ImplicitCallShapes.Using] = "ParityUses.GenericRelease",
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

      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var symbol = (await new SymbolLookupService(_fixture.Workspace).FindSingleAsync<IMethodSymbol>(lookup, LookupFilters.CallableMethod, CT)).Symbol;
      var compilation = await (solution.GetProject(symbol.ContainingAssembly, CT)?.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The solution holds the method's project"))
         ?? throw new InvalidOperationException("The fixture project compiles");

      var result = await new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .AnalyzeMethodAsync(lookup, IncludeCalls.Outgoing, maxOutgoingCalls: 1000, cancellationToken: CT);
      var found = await OutgoingCalls.FindAsync(symbol, solution, CT);

      var calls = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls");
      Assert.Equivalent(
         ExpectedCalls[method],
         calls.Where(c => c.Through is null).Select(c => (Describe(c.Symbol), c.CallSite.Line, c.CallSite.Column, c.Kind)),
         strict: true);
      var hierarchy = found
         .Where(call => call.Through is null)
         .SelectMany(call => SourceHierarchy(compilation, call.Callee).Select(member => (Name(member), Line(call.Location), Column(call.Location), call.Kind, Name(call.Callee))))
         .ToList();
      Assert.Equivalent(
         hierarchy,
         found.Where(call => call.Through is not null).Select(call => (Name(call.Callee), Line(call.Location), Column(call.Location), call.Kind, Name(call.Through ?? call.Callee))),
         strict: true);
      Assert.Equal(ExpectedCalls[method].Length + hierarchy.Count, result.Data.OutgoingCallCount);
      Assert.Equal(found.Select(call => (Line(call.Location), Column(call.Location), call.Kind)), calls.Select(c => (c.CallSite.Line, c.CallSite.Column, c.Kind)));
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
      var compilation = await _fixture.Workspace.EnsureSolutionLoaded().Projects.First().GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The fixture project compiles");
      var onCompleted = Assert.Single(compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.INotifyCompletion")?.GetMembers("OnCompleted") ?? []);

      var result = await GetOutgoingCallsAsync(new LookupByName { Name = "ParityUses.Built" });

      var callees = CalleesWithThrough(result);
      Assert.Equal(
         [
            ("ParityTaskBuilder.Create", Kinds(OutgoingCallKind.AsyncMethodBuilder), null),
            ("ParityTaskBuilder.SetException", Kinds(OutgoingCallKind.AsyncMethodBuilder), null),
            ("ParityTaskBuilder.SetResult", Kinds(OutgoingCallKind.AsyncMethodBuilder), null),
            ("ParityTaskBuilder.SetStateMachine", Kinds(OutgoingCallKind.AsyncMethodBuilder), null),
            ("ParityTaskBuilder.Start", Kinds(OutgoingCallKind.AsyncMethodBuilder), null),
            ("ParityTaskBuilder.Task", Kinds(OutgoingCallKind.AsyncMethodBuilder), null),
            ("ParityAwaitable.GetAwaiter", Kinds(OutgoingCallKind.Await), null),
            ("ParityAwaiter.GetResult", Kinds(OutgoingCallKind.Await), null),
            ("ParityAwaiter.IsCompleted", Kinds(OutgoingCallKind.Await), null),
            ("ParityTaskBuilder.AwaitOnCompleted", Kinds(OutgoingCallKind.AsyncMethodBuilder), null),
            ("System.Runtime.CompilerServices.INotifyCompletion.OnCompleted", Kinds(OutgoingCallKind.Await), null),
            ("ParityAwaitable..ctor", Kinds(OutgoingCallKind.Explicit), null),
         ],
         callees.Take(12));
      var implementations = SourceHierarchy(compilation, onCompleted);
      Assert.Equivalent(
         implementations.Select(member => (Name(member.ContainingType) + "." + member.Name, Kinds(OutgoingCallKind.Await), "System.Runtime.CompilerServices.INotifyCompletion.OnCompleted")),
         callees.Skip(12),
         strict: true);
      Assert.Equal(12 + implementations.Count, result.Data.OutgoingCallCount);
   }

   /// <summary>
   /// The method awaits a Task, loops over a List&lt;int&gt; and interpolates a string. The await and the loop call
   /// framework members, the Dispose of the struct List&lt;int&gt;.Enumerator included. The string converts to no
   /// handler, and Task names no async method builder, so neither makes a call to list.
   /// </summary>
   [Fact]
   public async Task OutgoingCalls_LibraryCallees_ListTheFrameworkMembersThatTheAwaitAndTheLoopCall()
   {
      var lookup = new LookupByName { Name = "ParityUses.Library" };
      var compilation = await _fixture.Workspace.EnsureSolutionLoaded().Projects.First().GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The fixture project compiles");
      var unsafeOnCompleted = Assert.Single(compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.ICriticalNotifyCompletion")?.GetMembers("UnsafeOnCompleted") ?? []);

      var callees = await GetOutgoingCallsAsync(lookup);
      var analysis = await new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .AnalyzeMethodAsync(lookup, IncludeCalls.Outgoing, maxOutgoingCalls: 1000, cancellationToken: CT);

      (string Callee, int Line, int Column, OutgoingCallKind Kind)[] bound =
      [
         ("System.Runtime.CompilerServices.ICriticalNotifyCompletion.UnsafeOnCompleted", 411, 7, OutgoingCallKind.Await),
         ("System.Runtime.CompilerServices.TaskAwaiter.GetResult", 411, 7, OutgoingCallKind.Await),
         ("System.Runtime.CompilerServices.TaskAwaiter.IsCompleted", 411, 7, OutgoingCallKind.Await),
         ("System.Threading.Tasks.Task.GetAwaiter", 411, 7, OutgoingCallKind.Await),
         ("System.Collections.Generic.List<T>.Enumerator.Current", 412, 7, OutgoingCallKind.ForEach),
         ("System.Collections.Generic.List<T>.Enumerator.Dispose", 412, 7, OutgoingCallKind.ForEach),
         ("System.Collections.Generic.List<T>.Enumerator.MoveNext", 412, 7, OutgoingCallKind.ForEach),
         ("System.Collections.Generic.List<T>.GetEnumerator", 412, 7, OutgoingCallKind.ForEach),
         ("System.Console.WriteLine", 413, 18, OutgoingCallKind.Explicit),
         ("ParityUses.Trace", 414, 7, OutgoingCallKind.Explicit),
      ];
      var calls = analysis.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls");
      Assert.Equal(bound, calls.Take(bound.Length).Select(c => (Describe(c.Symbol), c.CallSite.Line, c.CallSite.Column, c.Kind)));
      var hierarchy = SourceHierarchy(compilation, unsafeOnCompleted).Select(member => (Name(member.ContainingType) + "." + member.Name, 411, 7, OutgoingCallKind.Await, "System.Runtime.CompilerServices.ICriticalNotifyCompletion.UnsafeOnCompleted"))
         .ToList();
      Assert.Equivalent(
         hierarchy,
         calls.Skip(bound.Length).Select(c => (Describe(c.Symbol), c.CallSite.Line, c.CallSite.Column, c.Kind, c.Through is { } through ? Describe(through) : null)),
         strict: true);
      Assert.Equal(bound.Length + hierarchy.Count, analysis.Data.OutgoingCallCount);
      Assert.Equal(
         bound.Select(call => (call.Callee, Kinds(call.Kind), (string?)null)),
         CalleesWithThrough(callees).Take(bound.Length));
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
      var method = (await new SymbolLookupService(_fixture.Workspace).FindSingleAsync<IMethodSymbol>(lookup, LookupFilters.CallableMethod, CT)).Symbol;
      var solution = _fixture.Workspace.EnsureSolutionLoaded();

      var calls = await OutgoingCalls.FindAsync(method, solution, CT);

      Assert.Equal(
         [
            ("Size", 403, 38, OutgoingCallKind.Explicit),
            ("Invoke", 404, 18, OutgoingCallKind.DelegateInvoke),
            ("Local", 404, 23, OutgoingCallKind.Explicit),
            ("Read", 406, 30, OutgoingCallKind.Explicit),
         ],
         calls.Select(c => (c.Callee.Name, Line(c.Location), Column(c.Location), c.Kind)));
      var callingSymbols = new List<string?>();
      foreach (var call in calls)
      {
         var callers = await ReferenceSearch.FindCallersAsync(call.Callee, solution, CT);
         callingSymbols.Add(Assert.Single(callers, c => c.Locations.Any(l => IsAt(l, call.Location))).CallingSymbol?.Name);
      }

      Assert.Equal(["Nested", "Nested", "Nested", "Local"], callingSymbols);
   }

   private static ISymbol FindMember(Compilation compilation, string qualifiedName)
   {
      var separator = qualifiedName.LastIndexOf('.');
      var declaringType = compilation.GetTypeByMetadataName(qualifiedName[..separator])
         ?? compilation.GetTypeByMetadataName($"ReferenceSearchTestProject.{qualifiedName[..separator]}")
         ?? throw new InvalidOperationException($"No type declares {qualifiedName}");
      return Assert.Single(declaringType.GetMembers(qualifiedName[(separator + 1)..]));
   }

   private static IEnumerable<INamedTypeSymbol> SourceTypes(INamespaceSymbol scope) =>
      scope.GetNamespaceMembers().SelectMany(SourceTypes).Concat(scope.GetTypeMembers().SelectMany(WithNestedTypes));

   private static IEnumerable<INamedTypeSymbol> WithNestedTypes(INamedTypeSymbol type) =>
      [type, .. type.GetTypeMembers().SelectMany(WithNestedTypes)];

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
            ("First", "System.IDisposable.Dispose()", Kinds(OutgoingCallKind.Using), false),
            ("First", "Res.Dispose()", Kinds(OutgoingCallKind.Explicit, OutgoingCallKind.Using), true),
            ("Second", "System.IDisposable.Dispose()", Kinds(OutgoingCallKind.Using), false),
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

         Assert.Equivalent(
            new[]
            {
               ("ToClass", "System.IDisposable.Dispose()", 18),
               ("ToInterface", "System.IDisposable.Dispose()", 19),
               ("TwoSteps", "System.IDisposable.Dispose()", 20),
               ("Loop", "System.Collections.Generic.IEnumerable<T>.GetEnumerator()", 21),
               ("Loop", "System.Collections.IEnumerator.MoveNext()", 21),
               ("Loop", "System.Collections.Generic.IEnumerator<T>.Current", 21),
               ("Loop", "System.IDisposable.Dispose()", 21),
               ("InClass", "System.IDisposable.Dispose()", 26),
            },
            listed,
            strict: true);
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
               ("New", "System.IDisposable.Dispose()", 14), ("NoRef", "System.IDisposable.Dispose()", 15),
               ("AllowsRef", "System.IDisposable.Dispose()", 16), ("AllowsRefPlain", "System.IDisposable.Dispose()", 17),
            },
            listed,
            strict: true);
         Assert.Equivalent(
            UnderEveryImplementation(["NoCtor", "WithCtor", "AbstractRes", "StructRes", "RefRes", "Plain"], ["New", "NoRef", "AllowsRef", "AllowsRefPlain"]),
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

      // The using calls IDisposable.Dispose, which the N.Foo of each project implements.
      Assert.Equal(
         [
            ("First", "System.IDisposable.Dispose()", "", false), ("First", "N.Foo.Dispose()", "Own.cs", false), ("First", "N.Foo.Dispose()", "Shared.cs", true),
            ("Second", "System.IDisposable.Dispose()", "", false), ("Second", "N.Foo.Dispose()", "Own.cs", true), ("Second", "N.Foo.Dispose()", "Shared.cs", false),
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

      string[] implementations = ["L.LibRes.Dispose()", "A.AppRes.Dispose()", "A.AppLibRes.Dispose()", "T.ThirdLibRes.Dispose()"];
      string[] callees = ["System.IDisposable.Dispose()", .. implementations];
      Assert.Equivalent(
         new[] { "M", "M2" }.SelectMany(method => callees.Select(callee => (method, callee))),
         listed,
         strict: true);
      Assert.Equivalent(listed.Where(call => implementations.Contains(call.Callee)), reported, strict: true);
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
         string[] disposeTypes =
         [
            "Box`1", "RefBox`1", "EBox`1", "Two`1", "Two2`1", "EvBox`1", "Outer`1+Mid+Inner", "Flat", "Text", "NBox`1", "RBox`1",
            "KvInt`1", "CBox`1", "Cap`1", "AutoBox`1", "ArrBox`1", "KvStr`1", "DBox`1", "PBox`2", "QBox`2", "ZBox`3", "IBox`2",
         ];
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, disposeTypes);

         Assert.Equal([("M", "System.IDisposable.Dispose()", 31)], listed);
         Assert.Equivalent(UnderEveryImplementation(disposeTypes, ["M"]), callers, strict: true);
         Assert.Equivalent(WithEveryType(disposeTypes, [31]), references, strict: true);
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
         string[] disposeTypes = ["OnlyRes", "Both", "PlainHolder", "OtherHolder", "Base", "Derived", "Res", "TextRes", "RefRes"];
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, disposeTypes);

         var sites = new (string Method, int Line)[]
         {
            ("Pair", 19),
            ("Chain", 20),
            ("WithClass", 21),
            ("Mixed", 22),
            ("ClassBound", 23),
            ("NewBound", 24),
            ("ClassTypeBound", 25),
            ("RefBound", 26),
            ("NoRefBound", 27),
            ("ClassChain", 28),
            ("ClassTypeChain", 29),
         };
         Assert.Equivalent(sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)), listed, strict: true);
         Assert.Equivalent(UnderEveryImplementation(disposeTypes, sites.Select(site => site.Method)), callers, strict: true);
         Assert.Equivalent(WithEveryType(disposeTypes, [.. sites.Select(site => site.Line)]), references, strict: true);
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
         string[] disposeTypes = ["Mid", "Leaf", "Mid2", "Leaf2", "AbsLeaf", "GLeaf`1", "S12", "SBoth", "GS`1", "C12", "RefRes", "Ref12", "RefBoth"];
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, disposeTypes);

         var sites = new (string Method, int Line)[]
         {
            ("NewRef", 24),
            ("NewRefDeep", 25),
            ("NewAfterInterface", 26),
            ("NewClass", 27),
            ("NewAbstract", 28),
            ("NewClassDeep", 29),
            ("RefPair", 30),
            ("RefPairDeep", 31),
            ("ClassPair", 32),
            ("ClassPairDeep", 33),
            ("ClassSplit", 34),
         };
         Assert.Equivalent(sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)), listed, strict: true);
         Assert.Equivalent(UnderEveryImplementation(disposeTypes, methods), callers, strict: true);
         Assert.Equivalent(WithEveryType(disposeTypes, [.. sites.Select(site => site.Line)]), references, strict: true);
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
               ("Struct", "System.IDisposable.Dispose()", 13), ("Unmanaged", "System.IDisposable.Dispose()", 14),
               ("StructLoop", "ISeq<X>.GetEnumerator()", 15), ("StructLoop", "System.Collections.IEnumerator.MoveNext()", 15),
               ("StructLoop", "System.Collections.Generic.IEnumerator<T>.Current", 15), ("StructLoop", "System.IDisposable.Dispose()", 15),
               ("UnmanagedLoop", "ISeq<X>.GetEnumerator()", 16), ("UnmanagedLoop", "System.Collections.IEnumerator.MoveNext()", 16),
               ("UnmanagedLoop", "System.Collections.Generic.IEnumerator<T>.Current", 16), ("UnmanagedLoop", "System.IDisposable.Dispose()", 16),
            },
            listed,
            strict: true);
         Assert.Equivalent(
            UnderEveryImplementation(["R1", "R2"], ["Struct", "Unmanaged", "StructLoop", "UnmanagedLoop"]),
            callers,
            strict: true);
         Assert.Equivalent(WithEveryType(["R1", "R2"], [13, 14, 15, 16]), references, strict: true);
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

         var sites = new (string Method, int Line)[]
         {
            ("Comparable", 11),
            ("Reference", 12),
            ("Creatable", 13),
            ("Free", 14),
            ("ComparableDeep", 15),
            ("ReferenceDeep", 16),
            ("Marked", 17),
         };
         Assert.Equivalent(sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)), listed, strict: true);
         Assert.Equivalent(UnderEveryImplementation(["RI", "RN"], methods), callers, strict: true);
         Assert.Equivalent(new[] { "RI", "RN" }.SelectMany(type => sites.Select(site => (type, site.Line, true))), references, strict: true);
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
   /// object, which meets no interface or Enum constraint, and an enum implements no I1. One, Both and Kind give some
   /// of the structs an unmanaged construction.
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
         string[] disposeTypes =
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
         ];
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, disposeTypes);

         Assert.Equal([("M", "System.IDisposable.Dispose()", 40)], listed);
         Assert.Equivalent(UnderEveryImplementation(disposeTypes, ["M"]), callers, strict: true);
         Assert.Equivalent(WithEveryType(disposeTypes, [40]), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// A type parameter can hold a value whose own type fails a constraint, through a type argument that the value
   /// converts to and that meets every constraint. DerivedNoCtor and CompDerived have no parameterless constructor,
   /// the structs box to an interface, RD converts to IRes&lt;BaseNew&gt; by variance, and EqDerived is no
   /// IEquatable&lt;EqDerived&gt;. SOther boxes only to interfaces that are no IComparable of themselves, and IRes&lt;S&gt;
   /// has no variant conversion, so neither reaches Self or VarClass.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_NewOrClassConstraint_ReachTheTypesThatConvertToATypeArgumentMeetingEveryConstraint()
   {
      var code = @"using System;

public interface IRes<out X> : IDisposable { }
public interface ISelf : IComparable<ISelf>, IDisposable { }
public interface IOther : IComparable<int>, IDisposable { }
public class BaseNew : IDisposable { public BaseNew() { } public void Dispose() { } }
public sealed class DerivedNoCtor : BaseNew, IDisposable { public DerivedNoCtor(int value) { } public new void Dispose() { } }
public class BaseNoCtor : IDisposable { public BaseNoCtor(int value) { } public void Dispose() { } }
public sealed class DerivedNoCtor2 : BaseNoCtor, IDisposable { public DerivedNoCtor2(int value) : base(value) { } public new void Dispose() { } }
public class CompBase : IComparable<CompBase>, IDisposable { public int CompareTo(CompBase other) => 0; public void Dispose() { } }
public sealed class CompDerived : CompBase, IDisposable { public CompDerived(int value) { } public new void Dispose() { } }
public struct S : IDisposable { public void Dispose() { } }
public struct SSelf : ISelf { public int CompareTo(ISelf other) => 0; public void Dispose() { } }
public struct SOther : IOther { public int CompareTo(int other) => 0; public void Dispose() { } }
public struct SComp : IComparable<SComp>, IDisposable { public int CompareTo(SComp other) => 0; public void Dispose() { } }
public ref struct R : IDisposable { public void Dispose() { } }
public sealed class RD : IRes<DerivedNoCtor> { public void Dispose() { } }
public sealed class RS : IRes<S> { public void Dispose() { } }
public class EqBase : IEquatable<EqBase>, IDisposable { public bool Equals(EqBase other) => true; public void Dispose() { } }
public sealed class EqDerived : EqBase, IDisposable { public new void Dispose() { } }

public static class Uses
{
    public static void New<T>(T value) where T : IDisposable, new() { using (value) { } }
    public static void Class<T>(T value) where T : class, IDisposable { using (value) { } }
    public static void ClassNew<T>(T value) where T : class, IDisposable, new() { using (value) { } }
    public static void Self<T>(T value) where T : class, IComparable<T>, IDisposable { using (value) { } }
    public static void VarNew<T>(IRes<T> value) where T : new() { using (value) { } }
    public static void VarClass<T>(IRes<T> value) where T : class { using (value) { } }
    public static void Equatable<T>(T value) where T : IEquatable<T>, IDisposable { using (value) { } }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         string[] methods = ["New", "Class", "ClassNew", "Self", "VarNew", "VarClass", "Equatable"];
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. methods.Select(method => ("Uses", method))]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project,
            ["BaseNew", "DerivedNoCtor", "BaseNoCtor", "DerivedNoCtor2", "CompBase", "CompDerived", "S", "SSelf", "SOther", "SComp", "R", "RD", "RS", "EqBase", "EqDerived"]);

         var sites = new (string Method, int Line)[]
         {
            ("New", 24),
            ("Class", 25),
            ("ClassNew", 26),
            ("Self", 27),
            ("VarNew", 28),
            ("VarClass", 29),
            ("Equatable", 30),
         };
         Assert.Equivalent(sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)), listed, strict: true);
         Assert.Equivalent(
            UnderEveryImplementation(["BaseNew", "DerivedNoCtor", "BaseNoCtor", "DerivedNoCtor2", "CompBase", "CompDerived", "S", "SSelf", "SOther", "SComp", "R", "RD", "RS", "EqBase", "EqDerived"], methods),
            callers,
            strict: true);
         Assert.Equivalent(
            WithEveryType(["BaseNew", "DerivedNoCtor", "BaseNoCtor", "DerivedNoCtor2", "CompBase", "CompDerived", "S", "SSelf", "SOther", "SComp", "R", "RD", "RS", "EqBase", "EqDerived"], [.. sites.Select(site => site.Line)]),
            references,
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// An enum implements only the interfaces of System.Enum, none of them generic, so no enum meets IEquatable or
   /// IComparable of a type argument, and System.Enum meets neither. A ref struct meets IEnumerable&lt;object&gt;
   /// through its IEnumerable&lt;string&gt;, as the compiler accepts the variant conversion for a constraint.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ConstraintTypesOverATypeParameter_ReachOnlyTheTypesWhoseConstructionsCompile()
   {
      var code = @"using System;
using System.Collections;
using System.Collections.Generic;

public struct SEq : IEquatable<SEq> { public bool Equals(SEq other) => true; }
public ref struct RVar : IEnumerable<string>, IDisposable { public IEnumerator<string> GetEnumerator() => null; IEnumerator IEnumerable.GetEnumerator() => null; public void Dispose() { } }
public ref struct RSame : IEnumerable<object>, IDisposable { public IEnumerator<object> GetEnumerator() => null; IEnumerator IEnumerable.GetEnumerator() => null; public void Dispose() { } }
public struct QEq<X> : IDisposable where X : Enum, IEquatable<X> { private X _value; public void Dispose() { } }
public struct QComparableOf<X> : IDisposable where X : Enum, IComparable<X> { private X _value; public void Dispose() { } }
public struct QStructEq<X> : IDisposable where X : struct, Enum, IEquatable<X> { private X _value; public void Dispose() { } }
public struct QBoundEq<X, Y> : IDisposable where X : Y where Y : Enum, IEquatable<X> { private X _value; public void Dispose() { } }
public struct QBoundEnumSelf<X, Y> : IDisposable where X : Y where Y : Enum, IEquatable<Y> { private X _value; public void Dispose() { } }
public struct QComparable<X> : IDisposable where X : Enum, IComparable { private X _value; public void Dispose() { } }
public struct QConvertible<X> : IDisposable where X : Enum, IConvertible { private X _value; public void Dispose() { } }
public struct QSpan<X> : IDisposable where X : Enum, ISpanFormattable { private X _value; public void Dispose() { } }
public struct QEqOnly<X> : IDisposable where X : IEquatable<X> { private X _value; public void Dispose() { } }
public struct QBoundSelf<X, Y> : IDisposable where X : Y where Y : IEquatable<Y> { private X _value; public void Dispose() { } }
public struct QBoundComparable<X, Y> : IDisposable where X : Y where Y : IComparable { private X _value; public void Dispose() { } }

public static class Uses
{
    public static void Unmanaged<T>(T value) where T : unmanaged, IDisposable { using (value) { } }
    public static void Variant<T>(T value) where T : IEnumerable<object>, IDisposable, allows ref struct { using (value) { } }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var listed = await ListInsertedCallsAsync(solution, document.Project, [("Uses", "Unmanaged"), ("Uses", "Variant")]);
         string[] disposeTypes =
         [
            "RVar",
            "RSame",
            "QEq`1",
            "QComparableOf`1",
            "QStructEq`1",
            "QBoundEq`2",
            "QBoundEnumSelf`2",
            "QComparable`1",
            "QConvertible`1",
            "QSpan`1",
            "QEqOnly`1",
            "QBoundSelf`2",
            "QBoundComparable`2",
         ];
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, disposeTypes);

         Assert.Equivalent(new[] { ("Unmanaged", "System.IDisposable.Dispose()", 22), ("Variant", "System.IDisposable.Dispose()", 23) }, listed, strict: true);
         Assert.Equivalent(UnderEveryImplementation(disposeTypes, ["Unmanaged", "Variant"]), callers, strict: true);
         Assert.Equivalent(WithEveryType(disposeTypes, [22, 23]), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// The compiler creates the handler of Write as exactly OpenHandler, so the interpolation runs OpenHandler's members
   /// and never the overrides of DerivedHandler. find_callers and find_references still list it under those overrides,
   /// through OpenHandler's members, as they list a written call to them.
   /// </summary>
   [Fact]
   public async Task FindCallers_DerivedInterpolatedStringHandler_ListsTheInterpolationUnderTheOverridesThroughTheBaseMembers()
   {
      var code = """
using System.Runtime.CompilerServices;

[InterpolatedStringHandler]
public class OpenHandler
{
    public OpenHandler(int literalLength, int formattedCount) { }
    public virtual void AppendLiteral(string text) { }
    public virtual void AppendFormatted<T>(T value) { }
}

public sealed class DerivedHandler : OpenHandler
{
    public DerivedHandler(int literalLength, int formattedCount) : base(literalLength, formattedCount) { }
    public override void AppendLiteral(string text) { }
    public override void AppendFormatted<T>(T value) { }
}

public static class Log
{
    public static void Write(OpenHandler handler) { }
}

public static class Uses
{
    public static void Interpolate(int value) => Log.Write($"value {value}");
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         var listed = await ListInsertedCallsAsync(solution, document.Project, [("Uses", "Interpolate")]);
         var found = new List<(string Member, string Caller, int Line, bool IsImplicit)>();
         foreach (var type in new[] { "OpenHandler", "DerivedHandler" })
         {
            foreach (var name in new[] { "AppendLiteral", "AppendFormatted" })
            {
               var member = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers(name) ?? []);
               foreach (var caller in await ReferenceSearch.FindCallersAsync(member, solution, CT))
                  found.AddRange(caller.Locations.Select(location => ($"{type}.{name}", caller.CallingSymbol?.Name ?? "", Line(location), false)));
               foreach (var reference in await ReferenceSearch.FindReferencesAsync(member, solution, CT))
                  found.Add(($"{type}.{name}", "", Line(reference.Location), reference.IsImplicit));
            }
         }

         Assert.Equivalent(
            new[]
            {
               ("Interpolate", "OpenHandler.OpenHandler(int, int)", 25),
               ("Interpolate", "OpenHandler.AppendLiteral(string)", 25),
               ("Interpolate", "OpenHandler.AppendFormatted<T>(T)", 25),
            },
            listed,
            strict: true);
         Assert.Equivalent(
            new[]
            {
               ("OpenHandler.AppendLiteral", "Interpolate", 25, false),
               ("OpenHandler.AppendLiteral", "", 25, true),
               ("OpenHandler.AppendFormatted", "Interpolate", 25, false),
               ("OpenHandler.AppendFormatted", "", 25, true),
               ("DerivedHandler.AppendLiteral", "Interpolate", 25, false),
               ("DerivedHandler.AppendLiteral", "", 25, true),
               ("DerivedHandler.AppendFormatted", "Interpolate", 25, false),
               ("DerivedHandler.AppendFormatted", "", 25, true),
            },
            found,
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Each method passes an interpolation to a handler parameter of one shape: a generic base, a generic derived
   /// handler over it, a non-generic handler over a construction of it, a handler nested in a generic type, a handler
   /// constructed with the method's type parameter, a struct and a ref struct. The handler runs the members of exactly
   /// the parameter's handler type. find_callers lists the site under them, the members they override and the overrides
   /// of those members, as it lists a written call to them. find_references lists it under every member that its
   /// cascade links to them through members in source, so under the whole GHandler family.
   /// </summary>
   [Fact]
   public async Task FindCallers_GenericInterpolatedStringHandlers_ListEachSiteUnderTheMembersThatItsHandlerTypeRuns()
   {
      var code = """
using System.Runtime.CompilerServices;

[InterpolatedStringHandler]
public class GHandler<T>
{
    public GHandler(int literalLength, int formattedCount) { }
    public virtual void AppendLiteral(string text) { }
    public virtual void AppendFormatted<X>(X value) { }
}

[InterpolatedStringHandler]
public class GDerived<T> : GHandler<T>
{
    public GDerived(int literalLength, int formattedCount) : base(literalLength, formattedCount) { }
    public override void AppendLiteral(string text) { }
    public override void AppendFormatted<X>(X value) { }
}

[InterpolatedStringHandler]
public sealed class Leaf : GDerived<int>
{
    public Leaf(int literalLength, int formattedCount) : base(literalLength, formattedCount) { }
    public override void AppendLiteral(string text) { }
    public override void AppendFormatted<X>(X value) { }
}

public class Outer<T>
{
    [InterpolatedStringHandler]
    public sealed class Nested : GHandler<T>
    {
        public Nested(int literalLength, int formattedCount) : base(literalLength, formattedCount) { }
        public override void AppendLiteral(string text) { }
        public override void AppendFormatted<X>(X value) { }
    }
}

[InterpolatedStringHandler]
public struct SHandler<T>
{
    public SHandler(int literalLength, int formattedCount) { }
    public void AppendLiteral(string text) { }
    public void AppendFormatted<X>(X value) { }
}

[InterpolatedStringHandler]
public ref struct RHandler<T>
{
    public RHandler(int literalLength, int formattedCount) { }
    public void AppendLiteral(string text) { }
    public void AppendFormatted<X>(X value) { }
}

public static class Log
{
    public static void Base(GHandler<int> handler) { }
    public static void Derived(GDerived<int> handler) { }
    public static void OfLeaf(Leaf handler) { }
    public static void OfNested(Outer<int>.Nested handler) { }
    public static void OfMethod<U>(GDerived<U> handler) { }
    public static void OfStruct(SHandler<int> handler) { }
    public static void OfRefStruct(RHandler<int> handler) { }
}

public static class Uses
{
    public static void ToBase(int value) => Log.Base($"value {value}");
    public static void ToDerived(int value) => Log.Derived($"value {value}");
    public static void ToLeaf(int value) => Log.OfLeaf($"value {value}");
    public static void ToNested(int value) => Log.OfNested($"value {value}");
    public static void ToMethod<U>(U value) => Log.OfMethod<U>($"value {value}");
    public static void ToStruct(int value) => Log.OfStruct($"value {value}");
    public static void ToRefStruct(int value) => Log.OfRefStruct($"value {value}");
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         string[] methods = ["ToBase", "ToDerived", "ToLeaf", "ToNested", "ToMethod", "ToStruct", "ToRefStruct"];
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. methods.Select(method => ("Uses", method))]);
         var callers = new List<(string Type, string Member, string Caller)>();
         var references = new List<(string Type, string Member, int Line, bool IsImplicit)>();
         foreach (var type in new[] { "GHandler`1", "GDerived`1", "Leaf", "Outer`1+Nested", "SHandler`1", "RHandler`1" })
         {
            foreach (var name in new[] { "AppendLiteral", "AppendFormatted" })
            {
               var member = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers(name) ?? []);
               foreach (var caller in await ReferenceSearch.FindCallersAsync(member, solution, CT))
                  callers.Add((type, name, caller.CallingSymbol?.Name ?? ""));
               foreach (var reference in await ReferenceSearch.FindReferencesAsync(member, solution, CT))
                  references.Add((type, name, Line(reference.Location), reference.IsImplicit));
            }
         }

         Assert.Equivalent(
            new[]
            {
               ("ToBase", "GHandler<T>.GHandler(int, int)", 67),
               ("ToBase", "GHandler<T>.AppendLiteral(string)", 67),
               ("ToBase", "GHandler<T>.AppendFormatted<X>(X)", 67),
               ("ToDerived", "GDerived<T>.GDerived(int, int)", 68),
               ("ToDerived", "GDerived<T>.AppendLiteral(string)", 68),
               ("ToDerived", "GDerived<T>.AppendFormatted<X>(X)", 68),
               ("ToLeaf", "Leaf.Leaf(int, int)", 69),
               ("ToLeaf", "Leaf.AppendLiteral(string)", 69),
               ("ToLeaf", "Leaf.AppendFormatted<X>(X)", 69),
               ("ToNested", "Outer<T>.Nested.Nested(int, int)", 70),
               ("ToNested", "Outer<T>.Nested.AppendLiteral(string)", 70),
               ("ToNested", "Outer<T>.Nested.AppendFormatted<X>(X)", 70),
               ("ToMethod", "GDerived<T>.GDerived(int, int)", 71),
               ("ToMethod", "GDerived<T>.AppendLiteral(string)", 71),
               ("ToMethod", "GDerived<T>.AppendFormatted<X>(X)", 71),
               ("ToStruct", "SHandler<T>.SHandler(int, int)", 72),
               ("ToStruct", "SHandler<T>.AppendLiteral(string)", 72),
               ("ToStruct", "SHandler<T>.AppendFormatted<X>(X)", 72),
               ("ToRefStruct", "RHandler<T>.RHandler(int, int)", 73),
               ("ToRefStruct", "RHandler<T>.AppendLiteral(string)", 73),
               ("ToRefStruct", "RHandler<T>.AppendFormatted<X>(X)", 73),
            },
            listed,
            strict: true);
         string[] family = ["GHandler`1", "GDerived`1", "Leaf", "Outer`1+Nested"];
         var referencedUnder = new (int Line, string[] Types)[]
         {
            (67, family), (68, family), (69, family), (70, family), (71, family), (72, ["SHandler`1"]), (73, ["RHandler`1"]),
         };
         string[] members = ["AppendLiteral", "AppendFormatted"];
         var listedUnder = new (string Method, string[] Types)[]
         {
            ("ToBase", ["GHandler`1", "GDerived`1", "Leaf", "Outer`1+Nested"]),
            ("ToDerived", ["GDerived`1", "GHandler`1", "Leaf"]),
            ("ToLeaf", ["Leaf", "GDerived`1", "GHandler`1"]),
            ("ToNested", ["Outer`1+Nested", "GHandler`1"]),
            ("ToMethod", ["GDerived`1", "GHandler`1", "Leaf"]),
            ("ToStruct", ["SHandler`1"]),
            ("ToRefStruct", ["RHandler`1"]),
         };
         Assert.Equivalent(
            listedUnder.SelectMany(site => site.Types.SelectMany(type => members.Select(member => (type, member, site.Method)))),
            callers,
            strict: true);
         Assert.Equivalent(
            referencedUnder.SelectMany(site => site.Types.SelectMany(type => members.Select(member => (type, member, site.Line, true)))),
            references,
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// The constraint types are interfaces nested in generic types, with the type parameter in an outer type, in both
   /// types, two levels out, in an array, or nowhere. Each class implements one construction of them.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ConstraintTypeNestedInAGenericType_ReachOnlyTheTypesOfItsConstruction()
   {
      var code = @"using System;

public class Outer<X>
{
    public interface IInner : IDisposable { }
    public interface IPair<Y> : IDisposable { }
    public class Mid<Y> { public interface IDeep : IDisposable { } }
}

public sealed class A : Outer<A>.IInner { public void Dispose() { } }
public sealed class A2 : Outer<int>.IInner { public void Dispose() { } }
public sealed class A3 : Outer<string>.IInner { public void Dispose() { } }
public sealed class B : Outer<B>.IPair<B> { public void Dispose() { } }
public sealed class B2 : Outer<B2>.IPair<int> { public void Dispose() { } }
public sealed class B3 : Outer<int>.IPair<B3> { public void Dispose() { } }
public sealed class C : Outer<int>.Mid<C>.IDeep { public void Dispose() { } }
public sealed class C2 : Outer<int>.Mid<int>.IDeep { public void Dispose() { } }
public sealed class C3 : Outer<string>.Mid<C3>.IDeep { public void Dispose() { } }
public sealed class D : Outer<D>.Mid<int>.IDeep { public void Dispose() { } }
public sealed class E : Outer<E[]>.IInner { public void Dispose() { } }
public sealed class E2 : Outer<int[]>.IInner { public void Dispose() { } }

public static class Uses
{
    public static void OuterOnly<T>(T value) where T : Outer<T>.IInner { using (value) { } }
    public static void Both<T>(T value) where T : Outer<T>.IPair<T> { using (value) { } }
    public static void Middle<T>(T value) where T : Outer<int>.Mid<T>.IDeep { using (value) { } }
    public static void Top<T>(T value) where T : Outer<T>.Mid<int>.IDeep { using (value) { } }
    public static void Array<T>(T value) where T : Outer<T[]>.IInner { using (value) { } }
    public static void Fixed<T>(T value) where T : Outer<int>.IInner { using (value) { } }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         string[] methods = ["OuterOnly", "Both", "Middle", "Top", "Array", "Fixed"];
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. methods.Select(method => ("Uses", method))]);
         string[] disposeTypes = ["A", "A2", "A3", "B", "B2", "B3", "C", "C2", "C3", "D", "E", "E2"];
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, disposeTypes);

         var sites = new (string Method, int Line)[]
         {
            ("OuterOnly", 25),
            ("Both", 26),
            ("Middle", 27),
            ("Top", 28),
            ("Array", 29),
            ("Fixed", 30),
         };
         Assert.Equivalent(sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)), listed, strict: true);
         Assert.Equivalent(UnderEveryImplementation(disposeTypes, methods), callers, strict: true);
         Assert.Equivalent(WithEveryType(disposeTypes, [.. sites.Select(site => site.Line)]), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Each class implements an interface over a construction of its own type parameter X: a type nested in a generic
   /// over X, a List of X, an array of X, a type two levels into a generic over X, or itself. A construction over X
   /// matches only a receiver or a constraint of the same shape, so no X makes Outer&lt;X&gt;.Inner a Bar or an
   /// Outer&lt;int&gt;.Other. IVar is covariant, so VarImpl also converts to IVar&lt;IEnumerable&lt;int&gt;&gt; and IVar&lt;object&gt;.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_TypeArgumentOverATypeParameter_ReachOnlyTheReceiversOfItsShape()
   {
      var code = @"using System;
using System.Collections.Generic;

public interface IFoo<X> : IDisposable { }
public interface IVar<out X> : IDisposable { }
public class Outer<X> { public class Inner { } public class Other { } public class Mid<Y> { public class Deep { } } }
public sealed class Bar { }
public sealed class NestedImpl<X> : IFoo<Outer<X>.Inner> { public void Dispose() { } }
public sealed class ListImpl<X> : IFoo<List<X>> { public void Dispose() { } }
public sealed class ArrayImpl<X> : IFoo<X[]> { public void Dispose() { } }
public sealed class DeepImpl<X> : IFoo<Outer<X>.Mid<int>.Deep> { public void Dispose() { } }
public sealed class VarImpl<X> : IVar<List<X>> { public void Dispose() { } }

public interface IPair<X, Y> : IDisposable { }
public sealed class PairNested<X> : IPair<Outer<X>.Inner, int> { public void Dispose() { } }
public sealed class PairSelf<X> : IPair<PairSelf<X>, int> { public void Dispose() { } }
public sealed class PairArray<X> : IPair<PairArray<X>[], int> { public void Dispose() { } }
public sealed class PairWrong<X> : IPair<Bar, int> { public void Dispose() { } }

public static class Uses
{
    public static void ToBar(IFoo<Bar> value) { using (value) { } }
    public static void ToInner(IFoo<Outer<int>.Inner> value) { using (value) { } }
    public static void ToOther(IFoo<Outer<int>.Other> value) { using (value) { } }
    public static void ToList(IFoo<List<int>> value) { using (value) { } }
    public static void ToListArray(IFoo<List<string[]>> value) { using (value) { } }
    public static void ToArray(IFoo<int[]> value) { using (value) { } }
    public static void ToInt(IFoo<int> value) { using (value) { } }
    public static void ToDeep(IFoo<Outer<string>.Mid<int>.Deep> value) { using (value) { } }
    public static void ToDeepOther(IFoo<Outer<string>.Mid<string>.Deep> value) { using (value) { } }
    public static void ToVarEnumerable(IVar<IEnumerable<int>> value) { using (value) { } }
    public static void ToVarObject(IVar<object> value) { using (value) { } }
    public static void ToVarBar(IVar<Bar> value) { using (value) { } }
    public static void Pair<T, Z>(T value) where T : IPair<T, Z> { using (value) { } }
    public static void PairOfArray<T, Z>(T value) where T : IPair<T[], Z> { using (value) { } }
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         string[] methods = ["ToBar", "ToInner", "ToOther", "ToList", "ToListArray", "ToArray", "ToInt", "ToDeep", "ToDeepOther", "ToVarEnumerable", "ToVarObject", "ToVarBar", "Pair", "PairOfArray"];
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. methods.Select(method => ("Uses", method))]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project,
            ["NestedImpl`1", "ListImpl`1", "ArrayImpl`1", "DeepImpl`1", "VarImpl`1", "PairNested`1", "PairSelf`1", "PairArray`1", "PairWrong`1"]);

         var sites = new (string Method, int Line)[]
         {
            ("ToBar", 22),
            ("ToInner", 23),
            ("ToOther", 24),
            ("ToList", 25),
            ("ToListArray", 26),
            ("ToArray", 27),
            ("ToInt", 28),
            ("ToDeep", 29),
            ("ToDeepOther", 30),
            ("ToVarEnumerable", 31),
            ("ToVarObject", 32),
            ("ToVarBar", 33),
            ("Pair", 34),
            ("PairOfArray", 35),
         };
         Assert.Equivalent(sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)), listed, strict: true);
         Assert.Equivalent(
            UnderEveryImplementation(
               ["NestedImpl`1", "ListImpl`1", "ArrayImpl`1", "DeepImpl`1", "VarImpl`1", "PairNested`1", "PairSelf`1", "PairArray`1", "PairWrong`1"],
               methods),
            callers,
            strict: true);
         Assert.Equivalent(
            WithEveryType(
               ["NestedImpl`1", "ListImpl`1", "ArrayImpl`1", "DeepImpl`1", "VarImpl`1", "PairNested`1", "PairSelf`1", "PairArray`1", "PairWrong`1"],
               [.. Enumerable.Range(22, 14)]),
            references,
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// A constraint of Y names X or a further type parameter Z, in an invariant or a variant position, in an array or in
   /// a nested type. The Pair methods use a free Y twice or bind it to a class or an interface, and OutBox uses Y in a
   /// variant and an invariant position. OutDerived runs the Dispose of OutParent.
   /// find_callers and find_references list the using under every Dispose, see <see cref="UnderEveryImplementation"/>.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ConstraintTypesOverAnotherTypeParameter_ReachOnlyTheTypesOfAConstructionThatCompiles()
   {
      var code = """
using System;

public interface IPair<A, B> { }
public interface IBox<A> { }
public interface IOut<out A> { }
public interface IMark { }
public sealed class Mark : IMark { }
public class Outer<A> { public interface INested { } }
public class Base { }

public struct SInt : IComparable<int>, IDisposable { public int CompareTo(int other) => 0; public void Dispose() { } }
public struct SSelf : IComparable<SSelf>, IDisposable { public int CompareTo(SSelf other) => 0; public void Dispose() { } }
public struct BInt : IBox<int>, IDisposable { public void Dispose() { } }
public struct BSelf : IBox<BSelf>, IDisposable { public void Dispose() { } }
public struct ArrInt : IBox<int[]>, IDisposable { public void Dispose() { } }
public struct ArrSelf : IBox<ArrSelf[]>, IDisposable { public void Dispose() { } }
public struct NestInt : IBox<Outer<int>.INested>, IDisposable { public void Dispose() { } }
public struct NestSelf : IBox<Outer<NestSelf>.INested>, IDisposable { public void Dispose() { } }
public sealed class OutSelf : IOut<OutSelf>, IDisposable { public void Dispose() { } }
public sealed class OutChild : IDisposable { public void Dispose() { } }
public class OutParent : IOut<OutDerived>, IDisposable { public void Dispose() { } }
public sealed class OutDerived : OutParent { }
public sealed class OutObj : IOut<object>, IDisposable { public void Dispose() { } }
public struct OutInt : IOut<int>, IDisposable { public void Dispose() { } }
public struct PSelfInt : IPair<PSelfInt, int>, IDisposable { public void Dispose() { } }
public struct PSelfStr : IPair<PSelfStr, string>, IDisposable { public void Dispose() { } }
public struct PSelfBase : IPair<PSelfBase, Base>, IDisposable { public void Dispose() { } }
public struct PSelfMark : IPair<PSelfMark, Mark>, IDisposable { public void Dispose() { } }
public struct PSame : IPair<int, int>, IDisposable { public void Dispose() { } }
public struct PDiff : IPair<int, string>, IDisposable { public void Dispose() { } }
public sealed class VOk : IOut<string>, IBox<object>, IDisposable { public void Dispose() { } }
public sealed class VBad : IOut<object>, IBox<string>, IDisposable { public void Dispose() { } }
public class CBoth : Base, IBox<CBoth>, IDisposable { public void Dispose() { } }
public class CNoBase : IBox<CNoBase>, IDisposable { public void Dispose() { } }
public class CWrong : Base, IBox<int>, IDisposable { public void Dispose() { } }

public static class Uses
{
    public static void Chain<X, Y>(X value) where X : Y, IDisposable where Y : IComparable<X> { using (value) { } }
    public static void ChainBox<X, Y>(X value) where X : Y, IDisposable where Y : IBox<X> { using (value) { } }
    public static void ChainDeep<X, Y, Z>(X value) where X : Y, IDisposable where Y : Z where Z : IBox<X> { using (value) { } }
    public static void ChainFree<X, Y, Z>(X value) where X : Y, IDisposable where Y : IPair<X, Z> where Z : struct { using (value) { } }
    public static void ChainArray<X, Y>(X value) where X : Y, IDisposable where Y : IBox<X[]> { using (value) { } }
    public static void ChainNested<X, Y>(X value) where X : Y, IDisposable where Y : IBox<Outer<X>.INested> { using (value) { } }
    public static void ChainOut<X, Y>(X value) where X : Y, IDisposable where Y : IOut<X> { using (value) { } }
    public static void ChainClass<X, Y>(X value) where X : Y, IDisposable where Y : Base, IBox<X> { using (value) { } }
    public static void PairSame<X, Y>(X value) where X : IPair<Y, Y>, IDisposable { using (value) { } }
    public static void PairClass<X, Y>(X value) where X : IPair<X, Y>, IDisposable where Y : Base { using (value) { } }
    public static void PairMark<X, Y>(X value) where X : IPair<X, Y>, IDisposable where Y : IMark { using (value) { } }
    public static void OutBox<X, Y>(X value) where X : IOut<Y>, IBox<Y>, IDisposable { using (value) { } }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var sites = new (string Method, int Line)[]
         {
            ("Chain", 39),
            ("ChainBox", 40),
            ("ChainDeep", 41),
            ("ChainFree", 42),
            ("ChainArray", 43),
            ("ChainNested", 44),
            ("ChainOut", 45),
            ("ChainClass", 46),
            ("PairSame", 47),
            ("PairClass", 48),
            ("PairMark", 49),
            ("OutBox", 50),
         };
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. sites.Select(site => ("Uses", site.Method))]);
         string[] disposeTypes = ["SInt", "SSelf", "BInt", "BSelf", "ArrInt", "ArrSelf", "NestInt", "NestSelf", "OutSelf", "OutChild", "OutParent", "OutObj", "OutInt", "PSelfInt", "PSelfStr", "PSelfBase", "PSelfMark", "PSame", "PDiff", "VOk", "VBad", "CBoth", "CNoBase", "CWrong"];
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, disposeTypes);

         Assert.Equivalent(sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)), listed, strict: true);
         Assert.Equivalent(UnderEveryImplementation(disposeTypes, sites.Select(site => site.Method)), callers, strict: true);
         Assert.Equivalent(WithEveryType(disposeTypes, [.. sites.Select(site => site.Line)]), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Y takes its type argument from IBox, IOut or IIn of Y, and X reaches it only through a variance, boxing, array
   /// covariance or ref struct interface conversion, through another type parameter Z, or as the bound of Y in MRev.
   /// The receivers of the To methods take an array through a covariant IOutRes, and ArrayUses constrains an array type
   /// argument by IEnumerable or IList of object.
   /// find_callers and find_references list the using under every Dispose, see <see cref="UnderEveryImplementation"/>.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_TypeArgumentReachedByAConversion_ReachTheTypesOfAConstructionThatCompiles()
   {
      var code = """
using System;
using System.Collections.Generic;

public interface IBox<A> { }
public interface IOut<out A> { }
public interface IIn<in A> { }
public interface IMark { }

public sealed class C : IOut<string>, IBox<IOut<object>>, IDisposable { public void Dispose() { } }
public sealed class V : IOut<IOut<string>>, IBox<IOut<object>>, IDisposable { public void Dispose() { } }
public sealed class Arr : IOut<string[]>, IBox<object[]>, IDisposable { public void Dispose() { } }
public sealed class ArrInt : IOut<int[]>, IBox<object[]>, IDisposable { public void Dispose() { } }
public sealed class CIn : IIn<object>, IBox<IIn<string>>, IDisposable { public void Dispose() { } }
public sealed class CInBad : IIn<string>, IBox<IIn<object>>, IDisposable { public void Dispose() { } }
public struct SBox : IOut<string>, IBox<IOut<object>>, IDisposable { public void Dispose() { } }
public ref struct RBox : IOut<string>, IBox<IOut<object>>, IDisposable { public void Dispose() { } }
public ref struct RMark : IMark, IBox<IMark>, IDisposable { public void Dispose() { } }
public sealed class G<T> : IOut<T>, IBox<IOut<object>>, IDisposable { public void Dispose() { } }
public interface IOutRes<out A> : IDisposable { }
public sealed class OutStrArr : IOutRes<string[]> { public void Dispose() { } }
public sealed class OutIntArr : IOutRes<int[]> { public void Dispose() { } }

public static class Uses
{
    public static void M<X, Y>(X value) where X : Y, IBox<Y>, IDisposable { using (value) { } }
    public static void MSwap<X, Y>(X value) where X : IBox<Y>, Y, IDisposable { using (value) { } }
    public static void N<X, Y>(X value) where X : IOut<Y>, IBox<Y>, IDisposable { using (value) { } }
    public static void NIn<X, Y>(X value) where X : IIn<Y>, IBox<Y>, IDisposable { using (value) { } }
    public static void M3<X, Y, Z>(X value) where X : Y, Z, IDisposable where Z : IBox<Y> { using (value) { } }
    public static void MRef<X, Y>(X value) where X : Y, IBox<Y>, IDisposable, allows ref struct { using (value) { } }
    public static void MRev<X, Y>(Y value) where Y : X, IBox<X>, IDisposable { using (value) { } }
    public static void ToObjectArray(IOutRes<object[]> value) { using (value) { } }
    public static void ToObjectList(IOutRes<IList<object>> value) { using (value) { } }
    public static void ToArray(IOutRes<Array> value) { using (value) { } }
}

public sealed class PArr : IBox<string[]>, IDisposable { public void Dispose() { } }
public sealed class PIntArr : IBox<int[]>, IDisposable { public void Dispose() { } }

public static class ArrayUses
{
    public static void Enumerable<X, Y>(X value) where X : IBox<Y>, IDisposable where Y : IEnumerable<object> { using (value) { } }
    public static void List<X, Y>(X value) where X : IBox<Y>, IDisposable where Y : IList<object> { using (value) { } }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var sites = new (string Type, string Method, int Line)[]
         {
            ("Uses", "M", 25),
            ("Uses", "MSwap", 26),
            ("Uses", "N", 27),
            ("Uses", "NIn", 28),
            ("Uses", "M3", 29),
            ("Uses", "MRef", 30),
            ("Uses", "MRev", 31),
            ("Uses", "ToObjectArray", 32),
            ("Uses", "ToObjectList", 33),
            ("Uses", "ToArray", 34),
            ("ArrayUses", "Enumerable", 42),
            ("ArrayUses", "List", 43),
         };
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. sites.Select(site => (site.Type, site.Method))]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project,
            ["C", "V", "Arr", "ArrInt", "CIn", "CInBad", "SBox", "RBox", "RMark", "G`1", "OutStrArr", "OutIntArr", "PArr", "PIntArr"]);

         Assert.Equivalent(
            sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)),
            listed,
            strict: true);
         Assert.Equivalent(
            UnderEveryImplementation(
               ["C", "V", "Arr", "ArrInt", "CIn", "CInBad", "SBox", "RBox", "RMark", "G`1", "OutStrArr", "OutIntArr", "PArr", "PIntArr"],
               sites.Select(site => site.Method)),
            callers,
            strict: true);
         Assert.Equivalent(
            WithEveryType(
               ["C", "V", "Arr", "ArrInt", "CIn", "CInBad", "SBox", "RBox", "RMark", "G`1", "OutStrArr", "OutIntArr", "PArr", "PIntArr"],
               [.. sites.Select(site => site.Line)]),
            references,
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Each type parameter that X converts to takes, through another constraint, a type that X reaches only by a variant
   /// conversion. Cycle1 to Cycle6 hold every order of X's constraints, and ZFirst and YFirst two orders of another
   /// shape. CIB reaches IInB of Sub0 by contravariance, while no IIn0 is an IBox.
   /// find_callers and find_references list the using under every Dispose, see <see cref="UnderEveryImplementation"/>.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_TypeParameterBoundByAVariantConversion_ReachTheTypesOfAConstructionThatCompilesInAnyConstraintOrder()
   {
      var code = """
using System;

public interface IBox<A> { }
public interface IOut<out A> { }
public interface IVs<out A> : IBox<IVs<object>> { }
public interface ICo1<out A> : IBox<ICo2<object>> { }
public interface ICo2<out A> : IBox<ICo1<object>> { }
public interface IW : IBox<IOut<object>> { }
public interface IWBad : IBox<IOut<int>> { }
public sealed class E : IVs<string> { }
public sealed class K : IOut<E>, IDisposable { public void Dispose() { } }
public sealed class KBad : IOut<string>, IDisposable { public void Dispose() { } }
public sealed class CZ : IOut<string>, IW, IDisposable { public void Dispose() { } }
public sealed class CZBad : IOut<string>, IWBad, IDisposable { public void Dispose() { } }
public sealed class CC : ICo1<string>, ICo2<string>, IDisposable { public void Dispose() { } }
public sealed class CCBad : ICo1<string>, IDisposable { public void Dispose() { } }

public static class Uses
{
    public static void VariantSelf<X, Y>(X value) where X : IOut<Y>, IDisposable where Y : IBox<Y> { using (value) { } }
    public static void ZFirst<X, Z, Y, W>(X value) where X : Z, Y, IDisposable where Y : W where W : IBox<Z> { using (value) { } }
    public static void YFirst<X, Z, Y, W>(X value) where X : Y, Z, IDisposable where Y : W where W : IBox<Z> { using (value) { } }
    public static void Cycle1<X, Y, Z>(X value) where X : Y, Z, IDisposable where Y : IBox<Z> where Z : IBox<Y> { using (value) { } }
    public static void Cycle2<X, Y, Z>(X value) where X : Y, IDisposable, Z where Y : IBox<Z> where Z : IBox<Y> { using (value) { } }
    public static void Cycle3<X, Y, Z>(X value) where X : Z, Y, IDisposable where Y : IBox<Z> where Z : IBox<Y> { using (value) { } }
    public static void Cycle4<X, Y, Z>(X value) where X : Z, IDisposable, Y where Y : IBox<Z> where Z : IBox<Y> { using (value) { } }
    public static void Cycle5<X, Y, Z>(X value) where X : IDisposable, Y, Z where Y : IBox<Z> where Z : IBox<Y> { using (value) { } }
    public static void Cycle6<X, Y, Z>(X value) where X : IDisposable, Z, Y where Y : IBox<Z> where Z : IBox<Y> { using (value) { } }
}

public class Base0 { }
public sealed class Sub0 : Base0 { }
public interface IInB<in A> : IBox<IInB<Sub0>> { }
public interface IIn0<in A> { }
public sealed class CIB : IInB<Base0>, IDisposable { public void Dispose() { } }
public sealed class CNeg : IIn0<Base0>, IDisposable { public void Dispose() { } }

public static class InUses
{
    public static void SelfBox<X, Y>(X value) where X : Y, IDisposable where Y : IBox<Y> { using (value) { } }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var sites = new (string Type, string Method, int Line)[]
         {
            ("Uses", "VariantSelf", 20),
            ("Uses", "ZFirst", 21),
            ("Uses", "YFirst", 22),
            ("Uses", "Cycle1", 23),
            ("Uses", "Cycle2", 24),
            ("Uses", "Cycle3", 25),
            ("Uses", "Cycle4", 26),
            ("Uses", "Cycle5", 27),
            ("Uses", "Cycle6", 28),
            ("InUses", "SelfBox", 40),
         };
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. sites.Select(site => (site.Type, site.Method))]);
         string[] disposeTypes = ["K", "KBad", "CZ", "CZBad", "CC", "CCBad", "CIB", "CNeg"];
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, disposeTypes);

         Assert.Equivalent(sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)), listed, strict: true);
         Assert.Equivalent(UnderEveryImplementation(disposeTypes, sites.Select(site => site.Method)), callers, strict: true);
         Assert.Equivalent(WithEveryType(disposeTypes, [.. sites.Select(site => site.Line)]), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// A reference type array reaches W through IOut, and W's IList, ICollection or IReadOnlyList constraint takes the
   /// array by array covariance, as in ArrayCov&lt;KArr, S[], B&gt;. ArraySelf, StructArray and BoxOfList take an array
   /// of a type that the source's element converts to, and StructList an array as a struct.
   /// find_callers and find_references list the using under every Dispose, see <see cref="UnderEveryImplementation"/>.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ReferenceArrayAgainstACollectionConstraint_ReachTheTypesOfAConstructionThatCompiles()
   {
      var code = """
using System;
using System.Collections.Generic;

public interface IBox<A> { }
public interface IOut<out A> { }
public class B : IBox<B> { }
public sealed class S : B { }
public sealed class OutSelf : IOut<OutSelf> { }
public sealed class KArr : IOut<S[]>, IDisposable { public void Dispose() { } }
public sealed class KArrBad : IOut<string[]>, IDisposable { public void Dispose() { } }
public sealed class KSelfArr : IOut<KSelfArr[]>, IDisposable { public void Dispose() { } }
public class KBaseArr : IOut<KDerivedArr[]>, IDisposable { public void Dispose() { } }
public sealed class KDerivedArr : KBaseArr { }
public struct SArr : IOut<B[]>, IDisposable { public void Dispose() { } }
public struct SArrOk : IOut<OutSelf[]>, IDisposable { public void Dispose() { } }
public sealed class KBoxList : IOut<IBox<B[]>>, IDisposable { public void Dispose() { } }

public static class Uses
{
    public static void ArrayCov<X, W, Z>(X value) where X : IOut<W>, IDisposable where W : IList<Z> where Z : IBox<Z> { using (value) { } }
    public static void ArrayCovColl<X, W, Z>(X value) where X : IOut<W>, IDisposable where W : ICollection<Z> where Z : IBox<Z> { using (value) { } }
    public static void ArrayCovReadOnly<X, W, Z>(X value) where X : IOut<W>, IDisposable where W : IReadOnlyList<Z> where Z : IBox<Z> { using (value) { } }
    public static void ArraySelf<X>(X value) where X : IOut<X[]>, IDisposable { using (value) { } }
    public static void StructArray<X, Z>(X value) where X : struct, IOut<Z[]>, IDisposable where Z : IOut<Z> { using (value) { } }
    public static void StructList<X, Y>(X value) where X : IOut<Y>, IDisposable where Y : struct, IList<Y> { using (value) { } }
    public static void BoxOfList<X, Y>(X value) where X : IOut<IBox<Y>>, IDisposable where Y : class, IList<B> { using (value) { } }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var sites = new (string Method, int Line)[]
         {
            ("ArrayCov", 20),
            ("ArrayCovColl", 21),
            ("ArrayCovReadOnly", 22),
            ("ArraySelf", 23),
            ("StructArray", 24),
            ("StructList", 25),
            ("BoxOfList", 26),
         };
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. sites.Select(site => ("Uses", site.Method))]);
         string[] disposeTypes = ["KArr", "KArrBad", "KSelfArr", "KBaseArr", "SArr", "SArrOk", "KBoxList"];
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, disposeTypes);

         Assert.Equivalent(sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)), listed, strict: true);
         Assert.Equivalent(UnderEveryImplementation(disposeTypes, sites.Select(site => site.Method)), callers, strict: true);
         Assert.Equivalent(WithEveryType(disposeTypes, [.. sites.Select(site => site.Line)]), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Box1 to Box6 and List1 to List6 hold every order of X's constraints. CIBS, CInArr and KOrd reach a type
   /// parameter through IIn0 or an array before another constraint binds that parameter. No construction compiles for
   /// them.
   /// find_callers and find_references list the using under every Dispose, see <see cref="UnderEveryImplementation"/>.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ConversionThatTheSearchCannotList_ReachTheSameTypesInEveryConstraintOrder()
   {
      var code = """
using System;
using System.Collections.Generic;

public interface IBox<A> { }
public interface IOut<out A> { }
public interface IOut2<out A> { }
public interface IIn0<in A> { }
public class Base0 { }
public class B : IBox<B> { }
public sealed class S : B { }
public sealed class S2 : B { }
public class Lb { }
public sealed class CIBS : IBox<string>, IIn0<Base0>, IDisposable { public void Dispose() { } }
public sealed class CInArr : IIn0<Base0[]>, IBox<object[]>, IDisposable { public void Dispose() { } }
public sealed class CSelf : IBox<CSelf>, IDisposable { public void Dispose() { } }
public sealed class KOrd : IOut<S2[]>, IOut2<Lb>, IDisposable { public void Dispose() { } }
public sealed class KBoth : IOut<S[]>, IOut2<S[]>, IDisposable { public void Dispose() { } }

public static class Uses
{
    public static void Box1<X, Z, Y, W>(X value) where X : Z, Y, IDisposable where Y : W where W : IBox<Z> { using (value) { } }
    public static void Box2<X, Z, Y, W>(X value) where X : Z, IDisposable, Y where Y : W where W : IBox<Z> { using (value) { } }
    public static void Box3<X, Z, Y, W>(X value) where X : Y, Z, IDisposable where Y : W where W : IBox<Z> { using (value) { } }
    public static void Box4<X, Z, Y, W>(X value) where X : Y, IDisposable, Z where Y : W where W : IBox<Z> { using (value) { } }
    public static void Box5<X, Z, Y, W>(X value) where X : IDisposable, Z, Y where Y : W where W : IBox<Z> { using (value) { } }
    public static void Box6<X, Z, Y, W>(X value) where X : IDisposable, Y, Z where Y : W where W : IBox<Z> { using (value) { } }
    public static void List1<X, W, Z>(X value) where X : IOut<W>, IOut2<W>, IDisposable where W : IList<Z> where Z : IBox<Z> { using (value) { } }
    public static void List2<X, W, Z>(X value) where X : IOut<W>, IDisposable, IOut2<W> where W : IList<Z> where Z : IBox<Z> { using (value) { } }
    public static void List3<X, W, Z>(X value) where X : IOut2<W>, IOut<W>, IDisposable where W : IList<Z> where Z : IBox<Z> { using (value) { } }
    public static void List4<X, W, Z>(X value) where X : IOut2<W>, IDisposable, IOut<W> where W : IList<Z> where Z : IBox<Z> { using (value) { } }
    public static void List5<X, W, Z>(X value) where X : IDisposable, IOut<W>, IOut2<W> where W : IList<Z> where Z : IBox<Z> { using (value) { } }
    public static void List6<X, W, Z>(X value) where X : IDisposable, IOut2<W>, IOut<W> where W : IList<Z> where Z : IBox<Z> { using (value) { } }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var sites = Enumerable.Range(1, 6).Select(index => (Method: $"Box{index}", Line: 20 + index))
            .Concat(Enumerable.Range(1, 6).Select(index => (Method: $"List{index}", Line: 26 + index)))
            .ToList();
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. sites.Select(site => ("Uses", site.Method))]);
         string[] disposeTypes = ["CIBS", "CInArr", "CSelf", "KOrd", "KBoth"];
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, disposeTypes);

         Assert.Equivalent(sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)), listed, strict: true);
         Assert.Equivalent(UnderEveryImplementation(disposeTypes, sites.Select(site => site.Method)), callers, strict: true);
         Assert.Equivalent(WithEveryType(disposeTypes, [.. sites.Select(site => site.Line)]), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// D converts to 12 types, so each type argument IOut2&lt;D, D&gt; of K9 and K9N converts to 12 × 12 + 1 = 145 types,
   /// and their count of combinations, 145 to the ninth, is past the range of a long. IOut9 is an IBox of one of its
   /// constructions, which a construction of SelfBox over K9 takes, and IOut9N is no IBox. The time bound only guards
   /// against a hang.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ReceiverWithNineVariantTypeArguments_EndPromptlyAndReachTheTypesOfAConstructionThatCompiles()
   {
      var code = """
using System;

public interface IBox<A> { }
public interface IOut2<out A, out B> { }
public interface IOut9<out A1, out A2, out A3, out A4, out A5, out A6, out A7, out A8, out A9> : IBox<IOut9<object, object, object, object, object, object, object, object, object>> { }
public interface IOut9N<out A1, out A2, out A3, out A4, out A5, out A6, out A7, out A8, out A9> { }
public interface I0 { }
public interface I1 { }
public interface I2 { }
public interface I3 { }
public interface I4 { }
public interface I5 { }
public interface I6 { }
public interface I7 { }
public interface I8 { }
public interface I9 { }
public sealed class D : I0, I1, I2, I3, I4, I5, I6, I7, I8, I9 { }
public sealed class K9 : IOut9<IOut2<D, D>, IOut2<D, D>, IOut2<D, D>, IOut2<D, D>, IOut2<D, D>, IOut2<D, D>, IOut2<D, D>, IOut2<D, D>, IOut2<D, D>>, IDisposable { public void Dispose() { } }
public sealed class K9N : IOut9N<IOut2<D, D>, IOut2<D, D>, IOut2<D, D>, IOut2<D, D>, IOut2<D, D>, IOut2<D, D>, IOut2<D, D>, IOut2<D, D>, IOut2<D, D>>, IDisposable { public void Dispose() { } }

public static class Uses
{
    public static void SelfBox<X, Y>(X value) where X : Y, IDisposable where Y : IBox<Y> { using (value) { } }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var listed = await ListInsertedCallsAsync(solution, document.Project, [("Uses", "SelfBox")]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, ["K9", "K9N"]);
         var longest = await TimeSearchesAsync(solution, document.Project, "SelfBox", ["K9", "K9N"]);

         Assert.Equal([("SelfBox", "System.IDisposable.Dispose()", 23)], listed);
         Assert.Equivalent(UnderEveryImplementation(["K9", "K9N"], ["SelfBox"]), callers, strict: true);
         Assert.Equivalent(WithEveryType(["K9", "K9N"], [23]), references, strict: true);
         Assert.True(longest < TimeSpan.FromSeconds(30), $"The longest search took {longest}");
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Each of A, B and C takes one of 145 types from KK, see the test above for the count, and only IIn of IT3 over all
   /// three rules them out, so no construction of Slow over KK compiles. The time bound only guards against a hang.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ThreeTypeParametersWithManyTypesEach_EndPromptlyWithThePermissiveAnswer()
   {
      var code = """
using System;

public interface IOut2<out A, out B> { }
public interface IOutA<out A> { }
public interface IOutB<out A> { }
public interface IOutC<out A> { }
public interface IT3<A, B, C> { }
public interface IIn<in A> { }
public sealed class Foo { }
public interface I0 { }
public interface I1 { }
public interface I2 { }
public interface I3 { }
public interface I4 { }
public interface I5 { }
public interface I6 { }
public interface I7 { }
public interface I8 { }
public interface I9 { }
public sealed class D : I0, I1, I2, I3, I4, I5, I6, I7, I8, I9 { }
public sealed class KK : IOutA<IOut2<D, D>>, IOutB<IOut2<D, D>>, IOutC<IOut2<D, D>>, IIn<Foo>, IDisposable { public void Dispose() { } }

public static class Uses
{
    public static void Slow<X, A, B, C>(X value) where X : IOutA<A>, IOutB<B>, IOutC<C>, IIn<IT3<A, B, C>>, IDisposable { using (value) { } }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var listed = await ListInsertedCallsAsync(solution, document.Project, [("Uses", "Slow")]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, ["KK"]);
         var longest = await TimeSearchesAsync(solution, document.Project, "Slow", ["KK"]);

         Assert.Equal([("Slow", "System.IDisposable.Dispose()", 25)], listed);
         Assert.Equal([("KK", "Slow")], callers);
         Assert.Equal([("KK", 25, true)], references);
         Assert.True(longest < TimeSpan.FromSeconds(30), $"The longest search took {longest}");
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// P1 to P120 hold every order of X's five constraint types. KK gives A, B and C 145 types each, see the nine type
   /// argument test for the count, and IIn of IT1 rules out each type of A at once. No construction compiles for KK, and
   /// one with D for A, B and C compiles for KOk.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ConstraintsThatTheStepBudgetCouldCut_ReachTheSameTypesInEveryConstraintOrder()
   {
      var header = """
using System;

public interface IOut2<out A, out B> { }
public interface IOutA<out A> { }
public interface IOutB<out A> { }
public interface IOutC<out A> { }
public interface IT1<A> { }
public interface IT2<A, B> { }
public interface IIn<in A> { }
public interface IIn2<in A> { }
public sealed class Foo { }
public interface I0 { }
public interface I1 { }
public interface I2 { }
public interface I3 { }
public interface I4 { }
public interface I5 { }
public interface I6 { }
public interface I7 { }
public interface I8 { }
public interface I9 { }
public sealed class D : I0, I1, I2, I3, I4, I5, I6, I7, I8, I9 { }
public sealed class KK : IOutA<IOut2<D, D>>, IOutB<IOut2<D, D>>, IOutC<IOut2<D, D>>, IIn<Foo>, IIn2<Foo>, IDisposable { public void Dispose() { } }
public sealed class KOk : IOutA<D>, IOutB<D>, IOutC<D>, IIn<IT1<D>>, IIn2<IT2<D, D>>, IDisposable { public void Dispose() { } }

public static class Uses
{
""";
      string[] constraints = ["IOutA<A>", "IOutB<B>", "IOutC<C>", "IIn<IT1<A>>", "IIn2<IT2<B, C>>"];
      var orders = Permute(constraints).ToList();
      var code = header + "\n"
         + string.Concat(orders.Select((order, index) =>
            $"    public static void P{index + 1}<X, A, B, C>(X value) where X : {string.Join(", ", order)}, IDisposable {{ using (value) {{ }} }}\n"))
         + "}\n";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         var uses = compilation.GetTypeByMetadataName("Uses") ?? throw new InvalidOperationException("The code declares Uses");
         var methods = Enumerable.Range(1, orders.Count).Select(index => (Name: $"P{index}", Line: 27 + index)).ToList();
         var listed = new List<(string Method, string Callee, int Line)>();
         foreach (var (name, _) in methods)
         {
            var method = Assert.Single(uses.GetMembers(name).OfType<IMethodSymbol>());
            listed.AddRange((await OutgoingCalls.FindAsync(method, solution, CT))
               .Where(call => call.Kind != OutgoingCallKind.Explicit)
               .Select(call => (name, call.Callee.ToDisplayString(), Line(call.Location))));
         }

         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, ["KK", "KOk"]);

         Assert.Equal(120, orders.Count);
         Assert.Equivalent(
            methods.SelectMany(method => new[] { "System.IDisposable.Dispose()", "KK.Dispose()", "KOk.Dispose()" }.Select(callee => (method.Name, callee, method.Line))),
            listed,
            strict: true);
         Assert.Equivalent(UnderEveryImplementation(["KK", "KOk"], methods.Select(method => method.Name)), callers, strict: true);
         Assert.Equivalent(WithEveryType(["KK", "KOk"], [.. methods.Select(method => method.Line)]), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   private static IEnumerable<string[]> Permute(string[] items) =>
      items.Length <= 1
         ? [items]
         : items.SelectMany((item, index) => Permute([.. items[..index], .. items[(index + 1)..]]).Select(rest => (string[])[item, .. rest]));

   /// <summary>
   /// Returns the longest time that get_outgoing_calls on the method of Uses, or find_callers or find_references on the
   /// Dispose of one of the types, takes in a second round of these searches, after a first round that warms them up.
   /// </summary>
   private static async Task<TimeSpan> TimeSearchesAsync(Solution solution, Project project, string method, string[] types)
   {
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
      var caller = Assert.Single(compilation.GetTypeByMetadataName("Uses")?.GetMembers(method).OfType<IMethodSymbol>() ?? []);
      var disposes = types.Select(type => Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers("Dispose") ?? [])).ToList();
      List<Func<Task>> searches = [() => OutgoingCalls.FindAsync(caller, solution, CT)];
      foreach (var dispose in disposes)
      {
         searches.Add(() => ReferenceSearch.FindCallersAsync(dispose, solution, CT));
         searches.Add(() => ReferenceSearch.FindReferencesAsync(dispose, solution, CT));
      }

      foreach (var search in searches)
         await search();

      var longest = TimeSpan.Zero;
      foreach (var search in searches)
      {
         var watch = Stopwatch.StartNew();
         await search();
         if (watch.Elapsed > longest)
            longest = watch.Elapsed;
      }

      return longest;
   }

   /// <summary>
   /// The receivers hold a type argument Y whose bound Z is an IBox of Y, invariantly, covariantly and through the
   /// IEnumerator&lt;Y&gt; of a foreach. Only the types over BSelf and CSelf have a construction that compiles.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ReceiverOverAChainedTypeParameter_ReachOnlyTheTypesOfAConstructionThatCompiles()
   {
      var code = """
using System;
using System.Collections;
using System.Collections.Generic;

public interface IBox<A> { }
public interface IHold<A> : IDisposable { }
public interface IOut<out A> : IDisposable { }
public struct BInt : IBox<int> { }
public struct BSelf : IBox<BSelf> { }
public sealed class CInt : IBox<int> { }
public sealed class CSelf : IBox<CSelf> { }
public sealed class HoldInt : IHold<BInt> { public void Dispose() { } }
public sealed class HoldSelf : IHold<BSelf> { public void Dispose() { } }
public sealed class OutInt : IOut<CInt> { public void Dispose() { } }
public sealed class OutSelf : IOut<CSelf> { public void Dispose() { } }
public sealed class EnInt : IEnumerator<BInt> { public BInt Current => default; object IEnumerator.Current => Current; public bool MoveNext() => false; public void Reset() { } public void Dispose() { } }
public sealed class EnSelf : IEnumerator<BSelf> { public BSelf Current => default; object IEnumerator.Current => Current; public bool MoveNext() => false; public void Reset() { } public void Dispose() { } }

public static class Uses
{
    public static void Hold<Y, Z>(IHold<Y> value) where Y : Z where Z : IBox<Y> { using (value) { } }
    public static void Out<Y, Z>(IOut<Y> value) where Y : Z where Z : IBox<Y> { using (value) { } }
    public static void Loop<Y, Z>(IEnumerable<Y> items) where Y : Z where Z : IBox<Y> { foreach (var item in items) { } }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         string[] types = ["HoldInt", "HoldSelf", "OutInt", "OutSelf", "EnInt", "EnSelf"];
         var listed = await ListInsertedCallsAsync(solution, document.Project, [("Uses", "Hold"), ("Uses", "Out"), ("Uses", "Loop")]);
         var callers = new List<(string Member, string Caller)>();
         var references = new List<(string Member, int Line, bool IsImplicit)>();
         foreach (var (type, name) in types.Select(type => (type, "Dispose")).Concat([("EnInt", "MoveNext"), ("EnSelf", "MoveNext")]))
         {
            var member = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers(name) ?? []);
            foreach (var caller in await ReferenceSearch.FindCallersAsync(member, solution, CT))
               callers.Add(($"{type}.{name}", caller.CallingSymbol?.Name ?? ""));
            foreach (var reference in await ReferenceSearch.FindReferencesAsync(member, solution, CT))
               references.Add(($"{type}.{name}", Line(reference.Location), reference.IsImplicit));
         }

         Assert.Equivalent(
            new[]
            {
               ("Hold", "System.IDisposable.Dispose()", 21),
               ("Out", "System.IDisposable.Dispose()", 22),
               ("Loop", "System.Collections.Generic.IEnumerable<T>.GetEnumerator()", 23), ("Loop", "System.Collections.IEnumerator.MoveNext()", 23),
               ("Loop", "System.Collections.Generic.IEnumerator<T>.Current", 23), ("Loop", "System.IDisposable.Dispose()", 23),
            },
            listed,
            strict: true);
         Assert.Equivalent(
            UnderEveryImplementation(types.Select(type => $"{type}.Dispose"), ["Hold", "Out", "Loop"])
               .Concat([("EnInt.MoveNext", "Loop"), ("EnSelf.MoveNext", "Loop")]),
            callers,
            strict: true);
         Assert.Equivalent(
            WithEveryType(types.Select(type => $"{type}.Dispose"), [21, 22, 23])
               .Concat([("EnSelf.MoveNext", 23, true), ("EnInt.MoveNext", 23, true)]),
            references,
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Each using, await using and foreach disposes a resource or an enumerator of a class or struct, explicit
   /// implementations and a nullable struct included, or of an interface. See ImplicitCalls.BindDispose.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_UsingsAndLoops_BindDisposeToTheImplementationOfTheStaticType()
   {
      var code = """
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;

public class Res : IDisposable { public void Dispose() { } }
public sealed class Other : IDisposable { public void Dispose() { } }
public sealed class Hidden : IDisposable { void IDisposable.Dispose() { } }
public struct Value : IDisposable { public void Dispose() { } }
public sealed class AsyncHidden : IAsyncDisposable { ValueTask IAsyncDisposable.DisposeAsync() => default; }
public struct Cursor : IEnumerator<int> { public int Current => 0; object IEnumerator.Current => 0; public bool MoveNext() => false; public void Reset() { } public void Dispose() { } }
public sealed class Cursors { public Cursor GetEnumerator() => default; }

public static class Uses
{
    public static void Typed() { using (IDisposable d = new Res()) { } }
    public static void Concrete(Res r) { using (r) { } }
    public static void Declared() { using var h = new Hidden(); }
    public static void Explicit(Hidden h) { using (h) { } }
    public static void Nullable(Value? v) { using (v) { } }
    public static async Task AsyncExplicit(AsyncHidden a) { await using (a) { } }
    public static void LoopStruct(Cursors c) { foreach (var i in c) { } }
    public static void LoopInterface(IEnumerable<int> e) { foreach (var i in e) { } }
}
""";
      const string Dispose = "System.IDisposable.Dispose()";
      const string HiddenDispose = "Hidden.System.IDisposable.Dispose()";
      const string HiddenDisposeAsync = "AsyncHidden.System.IAsyncDisposable.DisposeAsync()";
      string[] implementations = ["Res.Dispose()", "Other.Dispose()", HiddenDispose, "Value.Dispose()", "Cursor.Dispose()"];
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         var uses = compilation.GetTypeByMetadataName("Uses") ?? throw new InvalidOperationException("The code declares Uses");

         var outgoing = new List<(string Member, string Caller, int Line, string? Through)>();
         foreach (var method in uses.GetMembers().OfType<IMethodSymbol>().Where(method => method.MethodKind == MethodKind.Ordinary))
         {
            outgoing.AddRange((await OutgoingCalls.FindAsync(method, solution, CT))
               .Where(call => call.Callee.Name.EndsWith("Dispose", StringComparison.Ordinal) || call.Callee.Name.EndsWith("DisposeAsync", StringComparison.Ordinal))
               .Select(call => (call.Callee.ToDisplayString(), method.Name, Line(call.Location), call.Through?.ToDisplayString())));
         }

         var callers = new List<(string Member, string Caller, int Line, string? Through)>();
         var references = new List<(string Member, int Line, string Definition)>();
         var members = new[] { "Res", "Other", "Hidden", "Value", "Cursor", "AsyncHidden" }
            .SelectMany(type => compilation.GetTypeByMetadataName(type)?.GetMembers().OfType<IMethodSymbol>() ?? [])
            .Where(method => method.Name.EndsWith("Dispose", StringComparison.Ordinal) || method.Name.EndsWith("DisposeAsync", StringComparison.Ordinal));
         foreach (var member in members)
         {
            foreach (var caller in await ReferenceSearch.FindCallersAsync(member, solution, CT))
               callers.AddRange(caller.Sites.Select(site => (member.ToDisplayString(), caller.CallingSymbol?.Name ?? "", Line(site.Location), site.Through?.ToDisplayString())));
            foreach (var reference in await ReferenceSearch.FindReferencesAsync(member, solution, CT))
               references.Add((member.ToDisplayString(), Line(reference.Location), reference.Definition.ToDisplayString()));
         }

         (string Member, string Caller, int Line, string? Through)[] throughInterface =
         [
            .. implementations.Select(member => (member, "Typed", 16, (string?)Dispose)),
            .. implementations.Select(member => (member, "LoopInterface", 23, (string?)Dispose)),
         ];
         (string Member, string Caller, int Line, string? Through)[] direct =
         [
            ("Res.Dispose()", "Concrete", 17, null),
            (HiddenDispose, "Declared", 18, null),
            (HiddenDispose, "Explicit", 19, null),
            ("Value.Dispose()", "Nullable", 20, null),
            (HiddenDisposeAsync, "AsyncExplicit", 21, null),
            ("Cursor.Dispose()", "LoopStruct", 22, null),
         ];
         Assert.Equivalent(
            direct.Concat(throughInterface).Concat([(Dispose, "Typed", 16, null), (Dispose, "LoopInterface", 23, null)]),
            outgoing,
            strict: true);
         Assert.Equivalent(direct.Concat(throughInterface), callers, strict: true);
         Assert.Equivalent(
            direct.Select(call => (call.Member, call.Line, call.Member)).Concat(throughInterface.Select(call => (call.Member, call.Line, Dispose))),
            references,
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Each ref struct implements IDisposable, IEnumerator or IWaitable. A ref struct converts to no interface, class,
   /// object or dynamic, so only a receiver of its own type or of a type parameter that allows ref structs holds one.
   /// get_outgoing_calls, find_callers and find_references also list the calls through the interface members, written
   /// or inserted, whatever their receivers can hold.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_RefStructsBehindAnInterface_ListEveryReceiver()
   {
      var code = """
using System;
using System.Collections;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

public sealed class Waiter : INotifyCompletion { public bool IsCompleted => true; public void GetResult() { } public void OnCompleted(Action next) { } }
public interface IWaitable { Waiter GetAwaiter(); }
public ref struct RefRes : IDisposable { public void Dispose() { } }
public ref struct RefCursor : IEnumerator, IDisposable { public object Current => null; public bool MoveNext() => false; public void Reset() { } public void Dispose() { } }
public ref struct RefWait : IWaitable { public Waiter GetAwaiter() => new(); }
public sealed class Res : IDisposable { public void Dispose() { } }
public sealed class Cursors<TE> where TE : IEnumerator, IDisposable, allows ref struct { public TE GetEnumerator() => default; }
public sealed class PlainCursors<TE> where TE : IEnumerator { public TE GetEnumerator() => default; }
public ref struct RefCursors { public RefCursor GetEnumerator() => default; }

public static class Uses
{
    public static void Interface(IDisposable value) { using (value) { } }
    public static void Dynamic(dynamic value) { using (value) { } }
    public static void Class(Res value) { using (value) { } }
    public static void AllowsRef<T>(T value) where T : IDisposable, allows ref struct { using (value) { } }
    public static void NoRef<T>(T value) where T : IDisposable { using (value) { } }
    public static void Itself(RefRes value) { using (value) { } }
    public static void Loop(IEnumerable values) { foreach (var value in values) { } }
    public static void LoopAllowsRef<TE>(Cursors<TE> values) where TE : IEnumerator, IDisposable, allows ref struct { foreach (var value in values) { } }
    public static void LoopNoRef<TE>(PlainCursors<TE> values) where TE : IEnumerator { foreach (var value in values) { } }
    public static void LoopItself(RefCursors values) { foreach (var value in values) { } }
    public static async Task Wait(IWaitable value) { await value; }
    public static async Task WaitItself() { await new RefWait(); }
    public static void ExplicitInterface(IDisposable value) { value.Dispose(); }
    public static void ExplicitItself(RefRes value) { value.Dispose(); }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         string[] methods = ["Interface", "Dynamic", "Class", "AllowsRef", "NoRef", "Itself", "Loop", "LoopAllowsRef", "LoopNoRef", "LoopItself", "Wait", "WaitItself"];
         string[] refStructs = ["RefRes", "RefCursor", "RefWait"];
         var bound = await ListInsertedCallsAsync(solution, document.Project, [.. methods.Select(method => ("Uses", method))]);
         var listed = new List<(string Member, string Caller)>();
         foreach (var method in methods)
         {
            var symbol = Assert.Single(compilation.GetTypeByMetadataName("Uses")?.GetMembers(method).OfType<IMethodSymbol>() ?? []);
            listed.AddRange((await OutgoingCalls.FindAsync(symbol, solution, CT))
               .Where(call => refStructs.Contains(call.Callee.ContainingType.Name))
               .Select(call => ($"{call.Callee.ContainingType.Name}.{call.Callee.Name}", method)));
         }

         var callers = new List<(string Member, string Caller)>();
         var references = new List<(string Member, int Line, bool IsImplicit)>();
         foreach (var (type, name) in new[] { ("RefRes", "Dispose"), ("RefCursor", "MoveNext"), ("RefCursor", "Dispose"), ("RefWait", "GetAwaiter") })
         {
            var member = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers(name) ?? []);
            foreach (var caller in await ReferenceSearch.FindCallersAsync(member, solution, CT))
               callers.Add(($"{type}.{name}", caller.CallingSymbol?.Name ?? ""));
            foreach (var reference in await ReferenceSearch.FindReferencesAsync(member, solution, CT))
               references.Add(($"{type}.{name}", Line(reference.Location), reference.IsImplicit));
         }

         Assert.Equivalent(
            new[]
            {
               ("Interface", "System.IDisposable.Dispose()", 18), ("Dynamic", "System.IDisposable.Dispose()", 19), ("Class", "Res.Dispose()", 20),
               ("AllowsRef", "System.IDisposable.Dispose()", 21),
               ("NoRef", "System.IDisposable.Dispose()", 22), ("Itself", "RefRes.Dispose()", 23),
               ("Loop", "System.Collections.IEnumerable.GetEnumerator()", 24), ("Loop", "System.Collections.IEnumerator.MoveNext()", 24),
               ("Loop", "System.Collections.IEnumerator.Current", 24), ("Loop", "System.IDisposable.Dispose()", 24),
               ("LoopAllowsRef", "Cursors<TE>.GetEnumerator()", 25), ("LoopAllowsRef", "System.Collections.IEnumerator.MoveNext()", 25),
               ("LoopAllowsRef", "System.Collections.IEnumerator.Current", 25), ("LoopAllowsRef", "System.IDisposable.Dispose()", 25),
               ("LoopNoRef", "PlainCursors<TE>.GetEnumerator()", 26), ("LoopNoRef", "System.Collections.IEnumerator.MoveNext()", 26),
               ("LoopNoRef", "System.Collections.IEnumerator.Current", 26), ("LoopNoRef", "System.IDisposable.Dispose()", 26),
               ("LoopItself", "RefCursors.GetEnumerator()", 27), ("LoopItself", "RefCursor.MoveNext()", 27), ("LoopItself", "RefCursor.Current", 27),
               ("LoopItself", "RefCursor.Dispose()", 27),
               ("Wait", "IWaitable.GetAwaiter()", 28), ("Wait", "Waiter.IsCompleted", 28), ("Wait", "Waiter.GetResult()", 28),
               ("Wait", "System.Runtime.CompilerServices.INotifyCompletion.OnCompleted(System.Action)", 28),
               ("WaitItself", "RefWait.GetAwaiter()", 29), ("WaitItself", "Waiter.IsCompleted", 29), ("WaitItself", "Waiter.GetResult()", 29),
               ("WaitItself", "System.Runtime.CompilerServices.INotifyCompletion.OnCompleted(System.Action)", 29),
            },
            bound,
            strict: true);
         (string Member, string Caller)[] reachingCallers =
         [
            ("RefRes.Dispose", "AllowsRef"), ("RefRes.Dispose", "Itself"), ("RefRes.Dispose", "ExplicitItself"),
            ("RefCursor.MoveNext", "LoopAllowsRef"), ("RefCursor.MoveNext", "LoopItself"),
            ("RefCursor.Dispose", "AllowsRef"), ("RefCursor.Dispose", "LoopAllowsRef"), ("RefCursor.Dispose", "LoopItself"),
            ("RefWait.GetAwaiter", "WaitItself"),
         ];
         (string Member, string Caller)[] throughInterfaceCallers =
         [
            ("RefRes.Dispose", "Interface"), ("RefRes.Dispose", "Dynamic"), ("RefRes.Dispose", "ExplicitInterface"), ("RefRes.Dispose", "NoRef"),
            ("RefRes.Dispose", "Loop"), ("RefRes.Dispose", "LoopAllowsRef"), ("RefRes.Dispose", "LoopNoRef"),
            ("RefCursor.MoveNext", "Loop"), ("RefCursor.MoveNext", "LoopNoRef"),
            ("RefCursor.Dispose", "Interface"), ("RefCursor.Dispose", "Dynamic"), ("RefCursor.Dispose", "ExplicitInterface"), ("RefCursor.Dispose", "NoRef"),
            ("RefCursor.Dispose", "Loop"), ("RefCursor.Dispose", "LoopNoRef"),
            ("RefWait.GetAwaiter", "Wait"),
         ];
         Assert.Equivalent(reachingCallers.Concat(throughInterfaceCallers), callers, strict: true);
         Assert.Equivalent(
            callers.Where(caller => !caller.Caller.StartsWith("Explicit", StringComparison.Ordinal)),
            listed.Where(call => callers.Any(caller => caller.Member == call.Member)).Distinct(),
            strict: true);
         Assert.Equivalent(
            new[]
            {
               ("RefRes.Dispose", 18), ("RefRes.Dispose", 19), ("RefRes.Dispose", 21), ("RefRes.Dispose", 22), ("RefRes.Dispose", 23),
               ("RefRes.Dispose", 24), ("RefRes.Dispose", 25), ("RefRes.Dispose", 26),
               ("RefCursor.MoveNext", 24), ("RefCursor.MoveNext", 25), ("RefCursor.MoveNext", 26), ("RefCursor.MoveNext", 27),
               ("RefCursor.Dispose", 18), ("RefCursor.Dispose", 19), ("RefCursor.Dispose", 21), ("RefCursor.Dispose", 22), ("RefCursor.Dispose", 24),
               ("RefCursor.Dispose", 25), ("RefCursor.Dispose", 26), ("RefCursor.Dispose", 27),
               ("RefWait.GetAwaiter", 28), ("RefWait.GetAwaiter", 29),
            },
            references.Where(reference => reference.IsImplicit).Select(reference => (reference.Member, reference.Line)),
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Each call names the member it calls on a receiver of an interface, object, class or type parameter type, or of
   /// the ref struct itself. get_outgoing_calls and find_callers list every call through a member that the ref struct's
   /// member overrides or implements, whatever its receiver can hold, and so does find_references.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ExplicitCallsOnARefStructsInterfaces_ListEveryReceiver()
   {
      var code = """
using System;
using System.Collections.Generic;

public ref struct RefRes : IDisposable { public void Dispose() { } public override string ToString() => ""; }
public ref struct RefList : IReadOnlyList<int>
{
    public int this[int index] => 0;
    public int Count => 0;
    public IEnumerator<int> GetEnumerator() => null;
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null;
}

public static class Uses
{
    public static void ViaInterface(IDisposable value) { value.Dispose(); }
    public static void ViaConditional(IDisposable value) { value?.Dispose(); }
    public static void ViaObject(object value) { value.ToString(); }
    public static void ViaValueType(ValueType value) { value.ToString(); }
    public static void ViaNoRef<T>(T value) where T : IDisposable { value.Dispose(); }
    public static void ViaAllowsRef<T>(T value) where T : IDisposable, allows ref struct { value.Dispose(); }
    public static void ViaItself(RefRes value) { value.Dispose(); value.ToString(); }
    public static int ViaList(IReadOnlyList<int> values) => values[0] + values.Count;
    public static int? ViaListBinding(IReadOnlyList<int> values) => values?[0];
    public static int ViaListAllowsRef<T>(T values) where T : IReadOnlyList<int>, allows ref struct => values[0] + values.Count;
    public static int ViaListItself(RefList values) => values[0] + values.Count;
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
         var uses = compilation.GetTypeByMetadataName("Uses") ?? throw new InvalidOperationException("The code declares Uses");
         var outgoing = new List<(string Method, string Callee, int Line)>();
         foreach (var method in uses.GetMembers().OfType<IMethodSymbol>().Where(method => method.MethodKind == MethodKind.Ordinary))
         {
            outgoing.AddRange((await OutgoingCalls.FindAsync(method, solution, CT))
               .Where(call => call.Callee.ContainingType.Name is "RefRes" or "RefList")
               .Select(call => (method.Name, call.Callee.ToDisplayString(), Line(call.Location))));
         }

         var callers = new List<(string Member, string Caller)>();
         var references = new List<(string Member, int Line, bool IsImplicit)>();
         foreach (var (type, name) in new[] { ("RefRes", "Dispose"), ("RefRes", "ToString"), ("RefList", "this[]"), ("RefList", "Count") })
         {
            var member = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers(name) ?? []);
            foreach (var caller in await ReferenceSearch.FindCallersAsync(member, solution, CT))
               callers.Add(($"{type}.{name}", caller.CallingSymbol?.Name ?? ""));
            foreach (var reference in await ReferenceSearch.FindReferencesAsync(member, solution, CT))
               references.Add(($"{type}.{name}", Line(reference.Location), reference.IsImplicit));
         }

         Assert.Equivalent(
            new[]
            {
               ("ViaInterface", "RefRes.Dispose()", 15), ("ViaConditional", "RefRes.Dispose()", 16), ("ViaObject", "RefRes.ToString()", 17),
               ("ViaValueType", "RefRes.ToString()", 18), ("ViaNoRef", "RefRes.Dispose()", 19),
               ("ViaAllowsRef", "RefRes.Dispose()", 20), ("ViaItself", "RefRes.Dispose()", 21), ("ViaItself", "RefRes.ToString()", 21),
               ("ViaList", "RefList.this[int]", 22), ("ViaList", "RefList.Count", 22), ("ViaListBinding", "RefList.this[int]", 23),
               ("ViaListAllowsRef", "RefList.this[int]", 24), ("ViaListAllowsRef", "RefList.Count", 24),
               ("ViaListItself", "RefList.this[int]", 25), ("ViaListItself", "RefList.Count", 25),
            },
            outgoing,
            strict: true);
         Assert.Equivalent(
            new[]
            {
               ("RefRes.Dispose", "ViaAllowsRef"), ("RefRes.Dispose", "ViaItself"),
               ("RefRes.Dispose", "ViaInterface"), ("RefRes.Dispose", "ViaConditional"), ("RefRes.Dispose", "ViaNoRef"),
               ("RefRes.ToString", "ViaItself"), ("RefRes.ToString", "ViaObject"), ("RefRes.ToString", "ViaValueType"),
               ("RefList.this[]", "ViaListAllowsRef"), ("RefList.this[]", "ViaListItself"), ("RefList.this[]", "ViaList"), ("RefList.this[]", "ViaListBinding"),
               ("RefList.Count", "ViaListAllowsRef"), ("RefList.Count", "ViaListItself"), ("RefList.Count", "ViaList"),
            },
            callers,
            strict: true);
         Assert.Equivalent(
            new[]
            {
               ("RefRes.Dispose", 15, false), ("RefRes.Dispose", 16, false), ("RefRes.Dispose", 19, false), ("RefRes.Dispose", 20, false), ("RefRes.Dispose", 21, false),
               ("RefRes.ToString", 17, false), ("RefRes.ToString", 18, false), ("RefRes.ToString", 21, false),
               ("RefList.this[]", 22, false), ("RefList.this[]", 23, false), ("RefList.this[]", 24, false), ("RefList.this[]", 25, false),
               ("RefList.Count", 22, false), ("RefList.Count", 24, false), ("RefList.Count", 25, false),
            },
            references,
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Each use reads, writes, initializes or subscribes to a member of a ref struct, on the ref struct itself, through a
   /// type parameter that allows ref structs, or through IFoo, which holds no ref struct. Each accessor is searched
   /// alone. find_callers and find_references list the uses through IFoo too, as Roslyn's searches do.
   /// </summary>
   [Fact]
   public async Task FindCallersAndFindReferences_AccessorsOfARefStruct_ListEveryReceiver()
   {
      var code = """
using System;

public interface IFoo { int Prop { get; set; } int this[int i] { get; set; } event Action E; }
public interface IInit { int Init { get; init; } }
public ref struct R : IFoo, IInit
{
    public int Prop { get => 0; set { } }
    public int Init { get => 0; init { } }
    public int this[int i] { get => 0; set { } }
    public event Action E { add { } remove { } }
}

public static class Uses
{
    public static int SelfGet(R r) => r.Prop;
    public static void SelfSet(R r) { r.Prop = 1; }
    public static void SelfCompound(R r) { r.Prop += 1; }
    public static void SelfInc(R r) { r.Prop++; }
    public static R SelfObjectInit() => new R { Prop = 3, Init = 4 };
    public static R SelfWith(R r) => r with { Prop = 5 };
    public static int SelfIdxGet(R r) => r[0];
    public static void SelfIdxSet(R r) { r[0] = 1; r[1] += 2; r[2]++; }
    public static void SelfEvent(R r, Action a) { r.E += a; r.E -= a; }
    public static int AllowsGet<T>(T t) where T : IFoo, allows ref struct => t.Prop;
    public static void AllowsSet<T>(T t) where T : IFoo, allows ref struct { t.Prop = 1; t.Prop += 2; t.Prop++; }
    public static void AllowsIdx<T>(T t) where T : IFoo, allows ref struct { t[0] = t[1]; t[2]++; }
    public static void AllowsEvent<T>(T t, Action a) where T : IFoo, allows ref struct { t.E += a; t.E -= a; }
    public static T AllowsInit<T>() where T : IInit, new(), allows ref struct => new T { Init = 1 };
    public static int IfGet(IFoo f) => f.Prop;
    public static void IfSet(IFoo f) { f.Prop = 1; f.Prop += 2; f.Prop++; }
    public static void IfIdx(IFoo f) { f[0] = f[1]; f[2]++; }
    public static void IfEvent(IFoo f, Action a) { f.E += a; f.E -= a; }
    public static IInit IfInit(IInit i) => i;
    public static int NoRefGet<T>(T t) where T : IFoo => t.Prop;
    public static void NoRefSet<T>(T t) where T : IFoo { t.Prop = 1; t[0] = 2; }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
         var callers = new List<(string Member, string Caller)>();
         var references = new List<(string Member, int Line, int Column)>();
         foreach (var (type, name) in new[]
         {
            ("R", "Prop"), ("R", "get_Prop"), ("R", "set_Prop"), ("R", "set_Init"), ("R", "this[]"), ("R", "get_Item"), ("R", "set_Item"),
            ("R", "E"), ("IFoo", "set_Prop"), ("IFoo", "E"),
         })
         {
            var member = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers(name) ?? []);
            foreach (var caller in await ReferenceSearch.FindCallersAsync(member, solution, CT))
               callers.Add(($"{type}.{name}", caller.CallingSymbol?.Name ?? ""));
            foreach (var reference in await ReferenceSearch.FindReferencesAsync(member, solution, CT))
               references.Add(($"{type}.{name}", Line(reference.Location), Column(reference.Location)));
         }

         string[] propertySetters = ["AllowsSet", "SelfCompound", "SelfInc", "SelfObjectInit", "SelfSet", "SelfWith"];
         (string Member, string[] Callers)[] expected =
         [
            ("R.Prop", ["AllowsGet", .. propertySetters, "SelfGet", "IfGet", "IfSet", "NoRefGet", "NoRefSet"]),
            ("R.get_Prop", ["AllowsGet", "AllowsSet", "SelfCompound", "SelfGet", "SelfInc", "IfGet", "IfSet", "NoRefGet"]),
            ("R.set_Prop", [.. propertySetters, "IfSet", "NoRefSet"]),
            ("R.set_Init", ["AllowsInit", "SelfObjectInit"]),
            ("R.this[]", ["AllowsIdx", "SelfIdxGet", "SelfIdxSet", "IfIdx", "NoRefSet"]),
            ("R.get_Item", ["AllowsIdx", "SelfIdxGet", "SelfIdxSet", "IfIdx"]),
            ("R.set_Item", ["AllowsIdx", "SelfIdxSet", "IfIdx", "NoRefSet"]),
            ("R.E", ["AllowsEvent", "SelfEvent", "IfEvent"]),
            ("IFoo.set_Prop", [.. propertySetters, "IfSet", "NoRefSet"]),
            ("IFoo.E", ["AllowsEvent", "IfEvent", "SelfEvent"]),
         ];
         (int Line, int Column)[] propertySites =
         [
            (15, 41), (16, 41), (17, 46), (18, 41), (19, 49), (20, 47), (24, 80), (25, 80), (25, 92), (25, 105),
            (29, 42), (30, 42), (30, 54), (30, 67), (34, 60), (35, 60),
         ];
         (int Line, int Column)[] eventSites = [(23, 53), (23, 63), (27, 92), (27, 102), (32, 54), (32, 64)];

         Assert.Equivalent(expected.SelectMany(member => member.Callers.Select(caller => (member.Member, caller))), callers.Distinct(), strict: true);
         Assert.Equivalent(
            propertySites.Select(site => ("R.set_Prop", site.Line, site.Column)).Concat(eventSites.Select(site => ("R.E", site.Line, site.Column))),
            references.Where(reference => reference.Member is "R.set_Prop" or "R.E"),
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// R implements P and the indexer for IG, which only gets them, IS, which only sets them, and IRW, which does both.
   /// Find-references cascades from each accessor to all of them, so find_references lists the uses of every interface's
   /// member on every receiver. find_callers keeps every receiver too, as Roslyn's caller search does. Because R's
   /// members implement all three interfaces, find_callers on an interface's member also lists the uses of the other
   /// two interfaces' members.
   /// </summary>
   [Fact]
   public async Task FindCallersAndFindReferences_RefStructMembersOfGetOnlySetOnlyAndReadWriteInterfaces_ListEveryReceiver()
   {
      var code = """
using System;

public interface IG { int P { get; } int this[int i] { get; } }
public interface IS { int P { set; } int this[int i] { set; } }
public interface IRW { int P { get; set; } int this[int i] { get; set; } }
public ref struct R : IG, IS, IRW
{
    public int P { get => 0; set { } }
    public int this[int i] { get => 0; set { } }
}

public static class Uses
{
    public static int SelfRead(R r) => r.P + r[0];
    public static void SelfWrite(R r) { r.P = 1; r[0] = 1; }
    public static int GAllows<T>(T t) where T : IG, allows ref struct => t.P + t[0];
    public static void SAllows<T>(T t) where T : IS, allows ref struct { t.P = 1; t[0] = 1; }
    public static void RwAllows<T>(T t) where T : IRW, allows ref struct { t.P = t.P; t[0] = t[1]; t.P++; t[2] += 1; }
    public static int GIface(IG g) => g.P + g[0];
    public static void SIface(IS s) { s.P = 1; s[0] = 1; }
    public static void RwIface(IRW rw) { rw.P = rw.P; rw[0] = rw[1]; }
    public static int GNoRef<T>(T t) where T : IG => t.P + t[0];
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
         var callers = new List<(string Member, string Caller)>();
         var references = new List<(string Member, int Line, int Column)>();
         foreach (var (type, name) in new[] { ("R", "get_P"), ("R", "set_P"), ("R", "get_Item"), ("R", "set_Item"), ("IG", "P"), ("IS", "P"), ("IG", "this[]") })
         {
            var member = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers(name) ?? []);
            foreach (var caller in await ReferenceSearch.FindCallersAsync(member, solution, CT))
               callers.Add(($"{type}.{name}", caller.CallingSymbol?.Name ?? ""));
            foreach (var reference in await ReferenceSearch.FindReferencesAsync(member, solution, CT))
               references.Add(($"{type}.{name}", Line(reference.Location), Column(reference.Location)));
         }

         (string Member, string[] Callers)[] expectedCallers =
         [
            ("R.get_P", ["GAllows", "RwAllows", "SelfRead", "GIface", "RwIface", "GNoRef"]),
            ("R.set_P", ["RwAllows", "SAllows", "SelfWrite", "SIface", "RwIface"]),
            ("R.get_Item", ["GAllows", "RwAllows", "SelfRead", "GIface", "RwIface", "GNoRef"]),
            ("R.set_Item", ["RwAllows", "SAllows", "SelfWrite", "SIface", "RwIface"]),
            ("IG.P", ["GAllows", "GIface", "GNoRef", "SelfRead", "SelfWrite", "SAllows", "SIface", "RwAllows", "RwIface"]),
            ("IS.P", ["SAllows", "SIface", "SelfRead", "SelfWrite", "GAllows", "GIface", "GNoRef", "RwAllows", "RwIface"]),
            ("IG.this[]", ["GAllows", "GIface", "GNoRef", "SelfRead", "SelfWrite", "SAllows", "SIface", "RwAllows", "RwIface"]),
         ];
         (int Line, int Column)[] propertySites =
            [(14, 42), (15, 43), (16, 76), (17, 76), (18, 78), (18, 84), (18, 102), (19, 41), (20, 41), (21, 45), (21, 52), (22, 56)];
         (int Line, int Column)[] indexerSites =
            [(14, 47), (15, 51), (16, 81), (17, 84), (18, 88), (18, 95), (18, 108), (19, 46), (20, 49), (21, 57), (21, 65), (22, 61)];
         (string Member, (int Line, int Column)[] Sites)[] expectedReferences =
         [
            ("R.get_P", propertySites),
            ("R.set_P", propertySites),
            ("R.get_Item", indexerSites),
            ("R.set_Item", indexerSites),
            ("IG.P", propertySites),
            ("IS.P", propertySites),
            ("IG.this[]", indexerSites),
         ];

         Assert.Equivalent(expectedCallers.SelectMany(member => member.Callers.Select(caller => (member.Member, caller))), callers.Distinct(), strict: true);
         Assert.Equivalent(expectedReferences.SelectMany(member => member.Sites.Select(site => (member.Member, site.Line, site.Column))), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Each receiver repeats a type parameter or uses it inside another type argument, so a construction compiles
   /// only when one type argument fits every place of the parameter. InSame's T is Base for IMarks, a type argument
   /// that converts to IMark without being it. The Impl types fit Same with int for U, except ImplBad, whose
   /// List&amp;lt;U&amp;gt; is no string. D4 and A4 differ four type arguments deep. In Same, OccL and OccR need U to hold
   /// itself and SV needs one type argument for a struct and a class, while in Listed only OccL needs U to hold itself.
   /// M3 needs U to be int and string in Same3. MixArr's U sits in a contravariant position, so object fits it.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ReceiverThatRepeatsATypeParameter_ReachOnlyTheTypesOfAConstructionThatCompiles()
   {
      var code = """
using System;
using System.Collections.Generic;

public interface IMark { }
public class Base : IMark { }
public sealed class Sub : Base { }
public struct Val : IMark { }
public interface IPair<A, B> : IDisposable { }
public interface IOutPair<out A, out B> : IDisposable { }
public sealed class PIntInt : IPair<int, int> { public void Dispose() { } }
public sealed class PIntStr : IPair<int, string> { public void Dispose() { } }
public sealed class PIntListInt : IPair<int, List<int>> { public void Dispose() { } }
public sealed class PIntListStr : IPair<int, List<string>> { public void Dispose() { } }
public sealed class OSubBase : IOutPair<Sub, Base> { public void Dispose() { } }
public sealed class OSubVal : IOutPair<Sub, Val> { public void Dispose() { } }
public interface IInPair<in A, in B> : IDisposable { }
public interface IMixPair<A, in B> : IDisposable { }
public sealed class IMarks : IInPair<IMark, IMark> { public void Dispose() { } }
public sealed class MSubBase : IMixPair<Sub, Base> { public void Dispose() { } }
public sealed class MBaseSub : IMixPair<Base, Sub> { public void Dispose() { } }
public class Outer<A> { public interface INested { } }
public sealed class ImplL<U> : IPair<List<U>, List<int>> { public void Dispose() { } }
public sealed class ImplA<U> : IPair<U[], int[]> { public void Dispose() { } }
public sealed class ImplN<U> : IPair<U, int> { public void Dispose() { } }
public sealed class ImplC<U> : IPair<Outer<U>.INested, Outer<int>.INested> { public void Dispose() { } }
public sealed class ImplBad<U> : IPair<List<U>, string> { public void Dispose() { } }
public interface IPair3<A, B, C> : IDisposable { }
public sealed class D4 : IPair<List<List<List<List<int>>>>, List<List<List<List<string>>>>> { public void Dispose() { } }
public sealed class A4 : IPair<int[][][][], string[][][][]> { public void Dispose() { } }
public sealed class OccL<U> : IPair<List<U>, U> { public void Dispose() { } }
public sealed class OccR<U> : IPair<U, List<U>> { public void Dispose() { } }
public sealed class SV<U, V> : IPair<List<U>, List<V>> where U : struct where V : class { public void Dispose() { } }
public sealed class SV2<U, V> : IPair<List<U>, List<V>> { public void Dispose() { } }
public sealed class M3<U> : IPair3<List<U>, List<int>, U> { public void Dispose() { } }
public sealed class MixArr<U> : IMixPair<List<U[]>, U> { public void Dispose() { } }
public interface IBox<A> { }

public static class Uses
{
    public static void Same<T>(IPair<T, T> value) { using (value) { } }
    public static void Listed<T>(IPair<T, List<T>> value) { using (value) { } }
    public static void Two<T, U>(IPair<T, U> value) { using (value) { } }
    public static void OutSame<T>(IOutPair<T, T> value) where T : IMark { using (value) { } }
    public static void InSame<T>(IInPair<T, T> value) where T : new() { using (value) { } }
    public static void MixSame<T>(IMixPair<T, T> value) { using (value) { } }
    public static void Same3<T>(IPair3<T, T, string> value) { using (value) { } }
    public static void Same3Int<T>(IPair3<T, T, int> value) { using (value) { } }
    public static void MixBox<T>(IMixPair<List<T>, IBox<T>> value) { using (value) { } }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
         var sites = new (string Method, int Line)[]
         {
            ("Same", 40),
            ("Listed", 41),
            ("Two", 42),
            ("OutSame", 43),
            ("InSame", 44),
            ("MixSame", 45),
            ("Same3", 46),
            ("Same3Int", 47),
            ("MixBox", 48),
         };
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. sites.Select(site => ("Uses", site.Method))]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(
            solution,
            document.Project,
            [
               "PIntInt", "PIntStr", "PIntListInt", "PIntListStr", "OSubBase", "OSubVal", "IMarks", "MSubBase", "MBaseSub", "ImplL`1", "ImplA`1",
               "ImplN`1", "ImplC`1", "ImplBad`1", "D4", "A4", "OccL`1", "OccR`1", "SV`2", "SV2`2", "M3`1", "MixArr`1",
            ]);

         Assert.Equivalent(
            sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)),
            listed,
            strict: true);
         Assert.Equivalent(
            UnderEveryImplementation(
               [
                  "PIntInt", "PIntStr", "PIntListInt", "PIntListStr", "OSubBase", "OSubVal", "IMarks", "MSubBase", "MBaseSub", "ImplL`1", "ImplA`1",
                  "ImplN`1", "ImplC`1", "ImplBad`1", "D4", "A4", "OccL`1", "OccR`1", "SV`2", "SV2`2", "M3`1", "MixArr`1",
               ],
               sites.Select(site => site.Method)),
            callers,
            strict: true);
         Assert.Equivalent(
            WithEveryType(
               [
                  "PIntInt", "PIntStr", "PIntListInt", "PIntListStr", "OSubBase", "OSubVal", "IMarks", "MSubBase", "MBaseSub", "ImplL`1", "ImplA`1",
                  "ImplN`1", "ImplC`1", "ImplBad`1", "D4", "A4", "OccL`1", "OccR`1", "SV`2", "SV2`2", "M3`1", "MixArr`1",
               ],
               [.. sites.Select(site => site.Line)]),
            references,
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Merge and Use take a receiver that names the T of their own type, the type parameter that Keyed and Wrap
   /// implement IPair over. PTup and PTupL differ only in tuple element names, and PNull only in a nullable
   /// annotation. Chain and ChainR need int and string for one T, as do ImplN and ImplNR for a class T, so each pair
   /// gets one answer whatever the order of its type arguments. GSame and GList repeat their own type parameter, which takes one
   /// type argument for all its places in either order. Witness holds a construction that compiles for each type that
   /// has one.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_TypeParametersSharedOrChainedAcrossTheMatch_ReachOnlyTheTypesOfAConstructionThatCompiles()
   {
      var code = """
#nullable enable
using System;
using System.Collections.Generic;

public interface IPair<A, B> : IDisposable { }
public interface IM3<A, B, out C> : IDisposable { }
public sealed class Keyed<T> : IPair<int, T>
{
    public void Dispose() { }
    public static void Merge(IPair<T, string> other) { using (other) { } }
}
public sealed class Wrap<T> : IPair<T, int>
{
    public void Dispose() { }
    public static void Use(IPair<List<T>, T> other) { using (other) { } }
}
public sealed class PTup : IPair<(int a, int b), (int, int)> { public void Dispose() { } }
public sealed class PTupL : IPair<List<(int a, int b)>, List<(int, int)>> { public void Dispose() { } }
public sealed class PNull : IPair<string?, string> { public void Dispose() { } }
public sealed class ImplN<U> : IPair<U, int> { public void Dispose() { } }
public sealed class ImplNR<U> : IPair<int, U> { public void Dispose() { } }
public sealed class GSame<V> : IPair<V, V> { public void Dispose() { } }
public sealed class GList<V> : IPair<V, List<V>> { public void Dispose() { } }
public sealed class Chain<U> : IM3<U, int, string> { public void Dispose() { } }
public sealed class ChainR<U> : IM3<int, U, string> { public void Dispose() { } }
public sealed class ChainOk<U> : IM3<U, U, string> { public void Dispose() { } }

public static class Uses
{
    public static void Same<T>(IPair<T, T> value) { using (value) { } }
    public static void SameClass<T>(IPair<T, T> value) where T : class { using (value) { } }
    public static void Listed<T>(IPair<T, List<T>> value) { using (value) { } }
    public static void Closed(IPair<int, string> value) { using (value) { } }
    public static void Ints(IPair<int, int> value) { using (value) { } }
    public static void Tup(IPair<(int a, int b), (int c, int d)> value) { using (value) { } }
    public static void Tri<T>(IM3<T, T, T> value) { using (value) { } }
}

public static class Witness
{
    public static void Merge()
    {
        Keyed<int>.Merge(new Keyed<string>());
        Keyed<string>.Merge(new PNull());
        Keyed<int>.Merge(new ImplNR<string>());
        Keyed<string>.Merge(new GSame<string>());
    }

    public static void Use()
    {
        Wrap<int>.Use(new Wrap<List<int>>());
        Wrap<int>.Use(new ImplN<List<int>>());
    }

    public static void Same()
    {
        Uses.Same<int>(new Keyed<int>());
        Uses.Same<int>(new Wrap<int>());
        Uses.Same<(int, int)>(new PTup());
        Uses.Same<List<(int, int)>>(new PTupL());
        Uses.Same<string>(new PNull());
        Uses.Same<int>(new ImplN<int>());
        Uses.Same<int>(new ImplNR<int>());
        Uses.Same<string>(new GSame<string>());
        Uses.SameClass<List<(int, int)>>(new PTupL());
        Uses.SameClass<string>(new PNull());
        Uses.SameClass<string>(new GSame<string>());
    }

    public static void Others()
    {
        Uses.Listed<int>(new Keyed<List<int>>());
        Uses.Listed<int>(new ImplNR<List<int>>());
        Uses.Listed<int>(new GList<int>());
        Uses.Closed(new Keyed<string>());
        Uses.Closed(new ImplNR<string>());
        Uses.Ints(new Keyed<int>());
        Uses.Ints(new Wrap<int>());
        Uses.Ints(new ImplN<int>());
        Uses.Ints(new ImplNR<int>());
        Uses.Ints(new GSame<int>());
        Uses.Tup(new PTup());
        Uses.Tup(new GSame<(int, int)>());
        Uses.Tri<string>(new ChainOk<string>());
    }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
         var sites = new (string Type, string Method, int Line)[]
         {
            ("Keyed`1", "Merge", 10),
            ("Wrap`1", "Use", 15),
            ("Uses", "Same", 30),
            ("Uses", "SameClass", 31),
            ("Uses", "Listed", 32),
            ("Uses", "Closed", 33),
            ("Uses", "Ints", 34),
            ("Uses", "Tup", 35),
            ("Uses", "Tri", 36),
         };
         string[] disposeTypes =
         [
            "Keyed`1",
            "Wrap`1",
            "PTup",
            "PTupL",
            "PNull",
            "ImplN`1",
            "ImplNR`1",
            "GSame`1",
            "GList`1",
            "Chain`1",
            "ChainR`1",
            "ChainOk`1",
         ];
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. sites.Select(site => (site.Type, site.Method))]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, disposeTypes);

         Assert.Equivalent(
            sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)),
            listed,
            strict: true);
         Assert.Equivalent(UnderEveryImplementation(disposeTypes, sites.Select(site => site.Method).Distinct()), callers, strict: true);
         Assert.Equivalent(WithEveryType(disposeTypes, [.. sites.Select(site => site.Line)]), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// The receivers hold dynamic where the implementing type holds object, and nint where it holds IntPtr, which the
   /// compiler's identity conversion takes as one type, also as a type argument. A type parameter that takes dynamic
   /// meets its new(), class and struct constraints as object would, in either order of the type arguments. No type
   /// argument fits both the class T of CJ and CJR and the struct V of GSV and GSVR. P1, P2 and P2R mirror one another
   /// against GS3 and GS3R, whose own type parameter repeats. The code declares DynamicAttribute, which the test
   /// references lack. Witness holds a construction that compiles for each type that has one.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_DynamicWhereTheImplementingTypeHoldsObject_ReachTheTypesOfAConstructionThatCompiles()
   {
      var code = """
using System;
using System.Collections.Generic;

namespace System.Runtime.CompilerServices
{
    public sealed class DynamicAttribute : Attribute
    {
        public DynamicAttribute() { }
        public DynamicAttribute(bool[] transformFlags) { }
    }
}

public interface IPair<A, B> : IDisposable { }
public interface IM3<A, B, out C> : IDisposable { }
public sealed class GSame<V> : IPair<V, V> { public void Dispose() { } }
public sealed class GList<V> : IPair<V, List<V>> { public void Dispose() { } }
public sealed class GListR<V> : IPair<List<V>, V> { public void Dispose() { } }
public sealed class PObj : IPair<object, object> { public void Dispose() { } }
public sealed class PInt : IPair<int, int> { public void Dispose() { } }
public sealed class GS3<V> : IM3<int, V, V> { public void Dispose() { } }
public sealed class GS3R<V> : IM3<V, int, V> { public void Dispose() { } }
public sealed class PNint : IPair<nint, IntPtr> { public void Dispose() { } }
public sealed class GNew<V> : IPair<V, V> where V : new() { public void Dispose() { } }
public sealed class GNewL<V> : IPair<List<V>, List<V>> where V : new() { public void Dispose() { } }
public sealed class GCls<V> : IPair<V, V> where V : class { public void Dispose() { } }
public sealed class GStr<V> : IPair<V, V> where V : struct { public void Dispose() { } }
public sealed class GSV<V, W> : IPair<List<W>, V> where V : struct { public void Dispose() { } }
public sealed class GSVR<V, W> : IPair<V, List<W>> where V : struct { public void Dispose() { } }

public static class Uses
{
    public static void Dyn(IPair<dynamic, object> value) { using (value) { } }
    public static void DynR(IPair<object, dynamic> value) { using (value) { } }
    public static void DynList(IPair<List<dynamic>, List<object>> value) { using (value) { } }
    public static void DynL(IPair<dynamic, List<object>> value) { using (value) { } }
    public static void DynLR(IPair<List<object>, dynamic> value) { using (value) { } }
    public static void DynT<T>(IPair<T, List<dynamic>> value) { using (value) { } }
    public static void P1<T>(IM3<T, T, string> value) { using (value) { } }
    public static void P2<T>(IM3<T, string, T> value) { using (value) { } }
    public static void P2R<T>(IM3<string, T, T> value) { using (value) { } }
    public static void Q<T>(IM3<T, T, T> value) { using (value) { } }
    public static void Nint(IPair<nint, IntPtr> value) { using (value) { } }
    public static void NintList(IPair<List<nint>, List<IntPtr>> value) { using (value) { } }
    public static void Same<T>(IPair<T, T> value) { using (value) { } }
    public static void DynListR(IPair<List<object>, List<dynamic>> value) { using (value) { } }
    public static void RN<T>(IPair<T, dynamic> value) where T : new() { using (value) { } }
    public static void RNR<T>(IPair<dynamic, T> value) where T : new() { using (value) { } }
    public static void RC<T>(IPair<T, dynamic> value) where T : class { using (value) { } }
    public static void RCR<T>(IPair<dynamic, T> value) where T : class { using (value) { } }
    public static void RS<T>(IPair<T, dynamic> value) where T : struct { using (value) { } }
    public static void RSR<T>(IPair<dynamic, T> value) where T : struct { using (value) { } }
    public static void CJ<T>(IPair<List<T>, T> value) where T : class { using (value) { } }
    public static void CJR<T>(IPair<T, List<T>> value) where T : class { using (value) { } }
}

public static class Witness
{
    public static void Calls()
    {
        Uses.Dyn(new GSame<object>());
        Uses.Dyn(new PObj());
        Uses.DynR(new GSame<object>());
        Uses.DynR(new PObj());
        Uses.DynList(new GSame<List<object>>());
        Uses.DynL(new GList<object>());
        Uses.DynLR(new GListR<object>());
        Uses.DynT<object>(new GList<object>());
        Uses.DynT<List<object>>(new GSame<List<object>>());
        Uses.DynT<List<List<object>>>(new GListR<List<object>>());
        Uses.Q<int>(new GS3<int>());
        Uses.Q<int>(new GS3R<int>());
        Uses.Nint(new GSame<nint>());
        Uses.Nint(new PNint());
        Uses.NintList(new GSame<List<nint>>());
        Uses.Same<object>(new GSame<object>());
        Uses.Same<object>(new PObj());
        Uses.Same<int>(new PInt());
        Uses.Same<nint>(new PNint());
        Uses.Dyn(new GNew<object>());
        Uses.Dyn(new GCls<object>());
        Uses.DynR(new GNew<object>());
        Uses.DynR(new GCls<object>());
        Uses.DynList(new GNewL<object>());
        Uses.DynList(new GNew<List<object>>());
        Uses.DynList(new GCls<List<object>>());
        Uses.DynListR(new GSame<List<object>>());
        Uses.DynListR(new GNewL<object>());
        Uses.DynListR(new GNew<List<object>>());
        Uses.DynListR(new GCls<List<object>>());
        Uses.DynT<List<object>>(new GNew<List<object>>());
        Uses.DynT<List<object>>(new GCls<List<object>>());
        Uses.DynT<List<object>>(new GNewL<object>());
        Uses.Nint(new GNew<nint>());
        Uses.Nint(new GStr<nint>());
        Uses.NintList(new GNew<List<nint>>());
        Uses.NintList(new GCls<List<nint>>());
        Uses.NintList(new GNewL<nint>());
        Uses.Same<object>(new GNew<object>());
        Uses.Same<object>(new GCls<object>());
        Uses.Same<int>(new GStr<int>());
        Uses.Same<List<int>>(new GNewL<int>());
        Uses.RN<object>(new GSame<object>());
        Uses.RN<object>(new PObj());
        Uses.RN<List<object>>(new GListR<object>());
        Uses.RN<object>(new GNew<object>());
        Uses.RN<object>(new GCls<object>());
        Uses.RNR<object>(new GSame<object>());
        Uses.RNR<object>(new PObj());
        Uses.RNR<List<object>>(new GList<object>());
        Uses.RNR<object>(new GNew<object>());
        Uses.RNR<object>(new GCls<object>());
        Uses.RC<object>(new GSame<object>());
        Uses.RC<object>(new PObj());
        Uses.RC<List<object>>(new GListR<object>());
        Uses.RC<object>(new GNew<object>());
        Uses.RC<object>(new GCls<object>());
        Uses.RCR<object>(new GSame<object>());
        Uses.RCR<object>(new PObj());
        Uses.RCR<List<object>>(new GList<object>());
        Uses.RCR<object>(new GNew<object>());
        Uses.RCR<object>(new GCls<object>());
        Uses.DynT<int>(new GSVR<int, object>());
        Uses.CJ<object>(new GListR<object>());
        Uses.CJR<object>(new GList<object>());
    }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
         var sites = new (string Method, int Line)[]
         {
            ("Dyn", 32),
            ("DynR", 33),
            ("DynList", 34),
            ("DynL", 35),
            ("DynLR", 36),
            ("DynT", 37),
            ("P1", 38),
            ("P2", 39),
            ("P2R", 40),
            ("Q", 41),
            ("Nint", 42),
            ("NintList", 43),
            ("Same", 44),
            ("DynListR", 45),
            ("RN", 46),
            ("RNR", 47),
            ("RC", 48),
            ("RCR", 49),
            ("RS", 50),
            ("RSR", 51),
            ("CJ", 52),
            ("CJR", 53),
         };
         string[] disposeTypes =
         [
            "GSame`1",
            "GList`1",
            "GListR`1",
            "PObj",
            "PInt",
            "GS3`1",
            "GS3R`1",
            "PNint",
            "GNew`1",
            "GNewL`1",
            "GCls`1",
            "GStr`1",
            "GSV`2",
            "GSVR`2",
         ];
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. sites.Select(site => ("Uses", site.Method))]);
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, disposeTypes);

         Assert.Equivalent(
            sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)),
            listed,
            strict: true);
         Assert.Equivalent(UnderEveryImplementation(disposeTypes, sites.Select(site => site.Method)), callers, strict: true);
         Assert.Equivalent(WithEveryType(disposeTypes, [.. sites.Select(site => site.Line)]), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// X is held through IIn of an array of a type parameter, so X's type argument needs the array type to convert to
   /// the type argument of its IIn.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_ContravariantConstraintOverAnArray_ReachOnlyTheTypesOfAConstructionThatCompiles()
   {
      var code = """
using System;
using System.Collections;
using System.Collections.Generic;

public interface IIn<in A> { }
public interface IBox<A> { }
public class Base { }
public sealed class Sub : Base { }
public class KSelf : Base, IIn<Base[]>, IDisposable { public void Dispose() { } }
public sealed class KOther : IIn<Base[]>, IDisposable { public void Dispose() { } }
public sealed class KObjects : IIn<object[]>, IDisposable { public void Dispose() { } }
public sealed class KArray : IIn<Array>, IDisposable { public void Dispose() { } }
public class KEnumSelf : Base, IIn<IEnumerable<Base>>, IDisposable { public void Dispose() { } }
public sealed class KEnumOther : IIn<IEnumerable<Base>>, IDisposable { public void Dispose() { } }
public sealed class KBox : IIn<IBox<Base>>, IDisposable { public void Dispose() { } }
public sealed class KJagged : IIn<object[][]>, IDisposable { public void Dispose() { } }
public class KRank2 : Base, IIn<Base[,]>, IDisposable { public void Dispose() { } }
public sealed class KSubs : IIn<Sub[]>, IDisposable { public void Dispose() { } }
public sealed class KInts : IIn<int[]>, IDisposable { public void Dispose() { } }
public sealed class KList : IIn<IList>, IDisposable { public void Dispose() { } }
public class KNested : Base, IIn<IEnumerable<Base[]>>, IDisposable { public void Dispose() { } }
public sealed class KNestedOther : IIn<IEnumerable<Base[]>>, IDisposable { public void Dispose() { } }

public static class Uses
{
    public static void Self<X>(X value) where X : IIn<X[]>, IDisposable { using (value) { } }
    public static void Jagged<X>(X value) where X : IIn<X[][]>, IDisposable { using (value) { } }
    public static void Rank2<X>(X value) where X : IIn<X[,]>, IDisposable { using (value) { } }
    public static void Other<X, Y>(X value) where X : IIn<Y[]>, IDisposable where Y : Base { using (value) { } }
    public static void Nested<X>(X value) where X : IIn<IEnumerable<X[]>>, IDisposable { using (value) { } }
}
""";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var sites = new (string Method, int Line)[]
         {
            ("Self", 26),
            ("Jagged", 27),
            ("Rank2", 28),
            ("Other", 29),
            ("Nested", 30),
         };
         var listed = await ListInsertedCallsAsync(solution, document.Project, [.. sites.Select(site => ("Uses", site.Method))]);
         string[] disposeTypes = ["KSelf", "KOther", "KObjects", "KArray", "KEnumSelf", "KEnumOther", "KBox", "KJagged", "KRank2", "KSubs", "KInts", "KList", "KNested", "KNestedOther"];
         var (callers, references) = await FindDisposeCallersAndReferencesAsync(solution, document.Project, disposeTypes);

         Assert.Equivalent(sites.Select(site => (site.Method, "System.IDisposable.Dispose()", site.Line)), listed, strict: true);
         Assert.Equivalent(UnderEveryImplementation(disposeTypes, sites.Select(site => site.Method)), callers, strict: true);
         Assert.Equivalent(WithEveryType(disposeTypes, [.. sites.Select(site => site.Line)]), references, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// The loops, usings and awaits have receivers of interface, class, sealed class and type parameter types. The method
   /// Explicit calls MoveNext in a foreach collection, a using resource and a collection initializer, at sites whose
   /// own inserted calls cannot run on an En. get_outgoing_calls, find_callers and find_references list the loops, usings
   /// and awaits through an interface or base member, whatever their receivers can hold.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_InsertedCallsOnEachKindOfReceiver_ListEveryReceiver()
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
         var namedThrough = new List<(string Callee, string Method, int Line, int Column, string? Through)>();
         foreach (var method in uses.GetMembers().OfType<IMethodSymbol>().Where(method => method.MethodKind == MethodKind.Ordinary))
         {
            var calls = await OutgoingCalls.FindAsync(method, solution, CT);
            inserted.AddRange(calls
               .Where(call => call.Kind != OutgoingCallKind.Explicit && members.Contains(call.Callee.ToDisplayString()))
               .Select(call => (call.Callee.ToDisplayString(), method.Name, Line(call.Location), Column(call.Location))));
            namedThrough.AddRange(calls
               .Where(call => call.Kind == OutgoingCallKind.Explicit && members.Contains(call.Callee.ToDisplayString()))
               .Select(call => (call.Callee.ToDisplayString(), method.Name, Line(call.Location), Column(call.Location), call.Through?.ToDisplayString())));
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

         (string Callee, string Method, int Line, int Column)[] insertedSites =
         [
            ("En.MoveNext()", "ItemLoop", 23, 60), ("En.MoveNext()", "OtherLoop", 24, 63), ("En.MoveNext()", "ObjectLoop", 25, 65),
            ("En.MoveNext()", "PlainLoop", 26, 56), ("En.MoveNext()", "SealedLoop", 27, 50), ("En.MoveNext()", "ItemParameterLoop", 28, 84),
            ("En.MoveNext()", "OtherParameterLoop", 29, 87), ("En.MoveNext()", "Explicit", 39, 9),
            ("DerivedRes.Dispose()", "ItemLoop", 23, 60), ("DerivedRes.Dispose()", "OtherLoop", 24, 63), ("DerivedRes.Dispose()", "ObjectLoop", 25, 65),
            ("DerivedRes.Dispose()", "PlainLoop", 26, 56), ("DerivedRes.Dispose()", "SealedLoop", 27, 50), ("DerivedRes.Dispose()", "ItemParameterLoop", 28, 84),
            ("DerivedRes.Dispose()", "OtherParameterLoop", 29, 87), ("DerivedRes.Dispose()", "AnyRelease", 30, 59), ("DerivedRes.Dispose()", "BaseRelease", 31, 52),
            ("DerivedRes.Dispose()", "SealedRelease", 32, 60), ("DerivedRes.Dispose()", "DerivedRelease", 33, 62),
            ("DerivedRes.Dispose()", "SealedParameterRelease", 34, 84), ("DerivedRes.Dispose()", "Explicit", 39, 9), ("DerivedRes.Dispose()", "Explicit", 40, 9),
            ("Waitable.GetAwaiter()", "Wait", 35, 54), ("Waitable.GetAwaiter()", "WaitSub", 36, 60),
         ];
         Assert.Equivalent(insertedSites, inserted, strict: true);
         (string Callee, string Method, int Line, int Column)[] named =
            [("En.MoveNext()", "Explicit", 39, 43), ("En.MoveNext()", "Explicit", 40, 28), ("En.MoveNext()", "Explicit", 41, 45)];
         Assert.Equivalent(named.Select(site => (site.Callee, site.Method, site.Line, site.Column, "System.Collections.IEnumerator.MoveNext()")), namedThrough, strict: true);
         Assert.Equivalent(insertedSites.Concat(named), reported, strict: true);
         Assert.Equivalent(insertedSites.Select(site => (site.Callee, site.Line, site.Column)), implicitReferences, strict: true);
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

   /// <summary>
   /// The sites that find_callers lists for each member of <see cref="ReachingSites"/> beyond those, all inserted calls
   /// through an interface or base member that find_callers and find_references list whatever their receivers can hold.
   /// </summary>
   private static readonly Dictionary<string, (string Caller, string File, int Line, int Column)[]> ThroughInterfaceSites = new()
   {
      ["ParityOneCursor.MoveNext"] =
      [
         ("Fill", "CompilerInsertedAnonymousCollections.cs", 137, 49),
         ("Loops", "CompilerInsertedBoundaries.cs", 61, 7),
         ("Convert", "CompilerInsertedCalls.cs", 301, 7),
         ("Loop", "DeconstructionCalls.cs", 82, 7),
         ("TypedLoop", "DeconstructionCalls.cs", 90, 7),
         ("Loop", "DeconstructionCalls.cs", 149, 7),
         ("TypedLoop", "DeconstructionCalls.cs", 157, 7),
         ("Loop", "DeconstructionCalls.cs", 230, 7),
         ("TypedLoop", "DeconstructionCalls.cs", 238, 7),
         ("Loop", "DeconstructionCalls.cs", 314, 7),
         ("TypedLoop", "DeconstructionCalls.cs", 322, 7),
         ("Loop", "GenericBlockDeconstruction.cs", 33, 7),
         ("Sum", "CompilerInsertedGenericReceivers.cs", 49, 7),
         ("Rows", "CompilerInsertedGenericReceivers.cs", 85, 7),
         ("Looped", "CompilerInsertedSpreadInitializers.cs", 37, 60),
         ("Items", "CompilerInsertedSpreadInitializers.cs", 39, 90),
         ("Property", "CompilerInsertedSpreadInitializers.cs", 41, 61),
         ("Split", "CompilerInsertedTuples.cs", 89, 7),
         ("Split", "CompilerInsertedTuples.cs", 93, 7),
         ("NoEnumerator", Fixture, 537, 7),
         ("TwoEnumerators", Fixture, 551, 7),
         ("IntFeed", Fixture, 878, 7),
         ("StringFeed", Fixture, 885, 7),
      ],
      ["ParityOneCursor.Current"] =
      [
         ("Fill", "CompilerInsertedAnonymousCollections.cs", 137, 49),
         ("Loops", "CompilerInsertedBoundaries.cs", 61, 7),
         ("Sum", "CompilerInsertedGenericReceivers.cs", 49, 7),
         ("Rows", "CompilerInsertedGenericReceivers.cs", 85, 7),
         ("NoEnumerator", Fixture, 537, 7),
         ("TwoEnumerators", Fixture, 551, 7),
         ("IntFeed", Fixture, 878, 7),
         ("StringFeed", Fixture, 885, 7),
      ],
      ["ParityDerivedResource.Dispose"] =
      [
         ("Fill", "CompilerInsertedAnonymousCollections.cs", 137, 49),
         ("Loops", "CompilerInsertedBoundaries.cs", 61, 7),
         ("Loops", "CompilerInsertedDispatch.cs", 199, 7),
         ("Count", "CompilerInsertedGenericReceivers.cs", 40, 7),
         ("Sum", "CompilerInsertedGenericReceivers.cs", 49, 7),
         ("Release", "CompilerInsertedGenericReceivers.cs", 57, 7),
         ("Rows", "CompilerInsertedGenericReceivers.cs", 85, 7),
         ("GenericRelease", Fixture, 328, 7),
         ("NoEnumerator", Fixture, 537, 7),
         ("OneEnumerator", Fixture, 544, 7),
         ("TwoEnumerators", Fixture, 551, 7),
         ("Sealed", Fixture, 572, 7),
         ("ClassAndInterface", Fixture, 848, 7),
         ("StructAndInterface", Fixture, 856, 7),
         ("InterfaceOnly", Fixture, 864, 7),
         ("IntFeed", Fixture, 878, 7),
         ("StringFeed", Fixture, 885, 7),
      ],
   };

   [Theory]
   [InlineData("ParityOneCursor.MoveNext")]
   [InlineData("ParityOneCursor.Current")]
   [InlineData("ParityDerivedResource.Dispose")]
   public async Task FindCallersAndFindReferences_InsertedCallThroughABaseOrInterfaceMember_ListTheSameInsertedSites(string member)
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var compilation = await solution.Projects.First().GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var symbol = FindMember(compilation, member);

      var callers = await ReferenceSearch.FindCallersAsync(symbol, solution, CT);
      var references = await ReferenceSearch.FindReferencesAsync(symbol, solution, CT);

      Assert.Equivalent(
         ReachingSites[member].Select(site => (site.Caller, site.File, site.Line, site.Column)).Concat(ThroughInterfaceSites[member]),
         callers.SelectMany(caller => caller.Locations.Select(location => (caller.CallingSymbol?.Name ?? "", FileName(location), Line(location), Column(location)))),
         strict: true);
      Assert.Equivalent(
         ReachingSites[member].Where(site => site.IsImplicit).Select(site => (site.File, site.Line, site.Column))
            .Concat(ThroughInterfaceSites[member].Select(site => (site.File, site.Line, site.Column))),
         references.Where(reference => reference.IsImplicit).Select(reference => (FileName(reference.Location), Line(reference.Location), Column(reference.Location))),
         strict: true);
   }

   /// <summary>
   /// The callees in source of the fixture methods, each with the sites inside those methods, and the member each goes
   /// through, where get_outgoing_calls lists it and where find_callers lists it.
   /// </summary>
   /// <remarks>
   /// A callee from metadata is left out, as find_callers on it also lists the calls through the other members from
   /// metadata of its hierarchy, and get_outgoing_calls lists only those in source.
   /// </remarks>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_FixtureMethods_ListEachOtherInBothDirections()
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var service = new SymbolLookupService(_fixture.Workspace);
      var callsByMethod = new List<(string Key, IMethodSymbol Method, List<OutgoingCall> Calls)>();
      foreach (var key in ExpectedCalls.Keys)
      {
         var method = (await service.FindSingleAsync<IMethodSymbol>(Lookup(key), LookupFilters.CallableMethod, CT)).Symbol;
         callsByMethod.Add((key, method.PartialImplementationPart ?? method, await OutgoingCalls.FindAsync(method, solution, CT)));
      }

      var callees = callsByMethod
         .SelectMany(entry => entry.Calls)
         .Select(call => call.Callee)
         .Where(callee => callee.Locations.Any(location => location.IsInSource))
         .Distinct(ReferenceSearch.DeclarationComparer.Instance)
         .ToList();
      Assert.NotEmpty(callees);
      var differences = new List<string>();
      foreach (var callee in callees)
      {
         var listed = callsByMethod
            .SelectMany(entry => entry.Calls
               .Where(call => ReferenceSearch.DeclarationComparer.Instance.Equals(call.Callee, callee))
               .Select(call => (entry.Key, Line(call.Location), Column(call.Location), call.Through?.ToDisplayString())))
            .Distinct()
            .Order()
            .ToList();
         var reported = new List<(string Key, int Line, int Column, string? Through)>();
         foreach (var caller in await ReferenceSearch.FindCallersAsync(callee, solution, CT))
         {
            foreach (var (key, _, _) in callsByMethod.Where(entry => IsDeclaredIn(caller.CallingSymbol, entry.Method)))
               reported.AddRange(caller.Sites.Select(site => (key, Line(site.Location), Column(site.Location), site.Through?.ToDisplayString())));
         }

         var found = reported.Distinct().Order().ToList();
         if (!listed.SequenceEqual(found))
            differences.Add($"{callee.ToDisplayString()}: get_outgoing_calls lists [{string.Join(", ", listed)}], find_callers lists [{string.Join(", ", found)}]");
      }

      Assert.True(differences.Count == 0, string.Join("\n", differences));
   }

   /// <summary>
   /// The fixture methods also name each delegate type without invoking it, and Func&lt;TResult&gt; comes from metadata.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_DelegateInvoke_ListEachOtherInBothDirections()
   {
      (string Method, string Callee, int Line, int Column, OutgoingCallKind Kind)[] expected =
      [
         ("Raise", "InvokedCallback.Invoke", 15, 44, OutgoingCallKind.Explicit),
         ("RaiseDirectly", "InvokedCallback.Invoke", 17, 72, OutgoingCallKind.DelegateInvoke),
         ("Calls", "InvokedCallback.Invoke", 32, 15, OutgoingCallKind.DelegateInvoke),
         ("Calls", "InvokedCallback.Invoke", 32, 30, OutgoingCallKind.Explicit),
         ("Calls", "InvokedCallback.Invoke", 32, 50, OutgoingCallKind.Explicit),
         ("Calls", "System.Func<TResult>.Invoke", 32, 72, OutgoingCallKind.DelegateInvoke),
         ("Calls", "System.Func<TResult>.Invoke", 32, 82, OutgoingCallKind.Explicit),
         ("Calls", "System.Func<TResult>.Invoke", 32, 105, OutgoingCallKind.Explicit),
         ("Field", "InvokedCallback.Invoke", 34, 75, OutgoingCallKind.Explicit),
         ("Generic", "InvokedFactory<T>.Invoke", 37, 12, OutgoingCallKind.DelegateInvoke),
         ("Generic", "InvokedFactory<T>.Invoke", 37, 35, OutgoingCallKind.Explicit),
      ];
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var compilation = await solution.Projects.First().GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var methods = new[] { "InvokedNotifier", "InvokedCallbackUses" }
         .SelectMany(type => (compilation.GetTypeByMetadataName($"ReferenceSearchTestProject.{type}") ?? throw new InvalidOperationException($"The fixture declares {type}")).GetMembers())
         .OfType<IMethodSymbol>()
         .Where(method => method.MethodKind == MethodKind.Ordinary)
         .ToList();
      var invokes = new[] { "ReferenceSearchTestProject.InvokedCallback", "ReferenceSearchTestProject.InvokedFactory`1", "System.Func`1" }
         .Select(type => compilation.GetTypeByMetadataName(type)?.DelegateInvokeMethod ?? throw new InvalidOperationException($"No delegate {type}"))
         .ToList();

      var listed = new List<(string Method, string Callee, int Line, int Column, OutgoingCallKind Kind, string? Through)>();
      foreach (var method in methods)
      {
         listed.AddRange((await OutgoingCalls.FindAsync(method, solution, CT))
            .Where(call => call.Callee is IMethodSymbol { MethodKind: MethodKind.DelegateInvoke })
            .Select(call => (method.Name, DescribeInvoke(call.Callee), Line(call.Location), Column(call.Location), call.Kind, call.Through?.ToDisplayString())));
      }

      var reported = new List<(string Method, string Callee, int Line, int Column, string? Through)>();
      foreach (var invoke in invokes)
      {
         foreach (var caller in await ReferenceSearch.FindCallersAsync(invoke, solution, CT))
         {
            foreach (var method in methods.Where(method => IsDeclaredIn(caller.CallingSymbol, method)))
               reported.AddRange(caller.Sites.Select(site => (method.Name, DescribeInvoke(invoke), Line(site.Location), Column(site.Location), site.Through?.ToDisplayString())));
         }
      }

      Assert.Equivalent(expected.Select(call => (call.Method, call.Callee, call.Line, call.Column, call.Kind, (string?)null)), listed, strict: true);
      Assert.Equivalent(expected.Select(call => (call.Method, call.Callee, call.Line, call.Column, (string?)null)), reported, strict: true);

      static string DescribeInvoke(ISymbol invoke) =>
         $"{invoke.ContainingType.OriginalDefinition.ToDisplayString().Replace("ReferenceSearchTestProject.", "")}.{invoke.Name}";
   }

   /// <summary>
   /// CreatedCallbackUses also converts a method group and a cast method group to the delegate, which create it without
   /// new. TypedCallbackUses creates its delegates with a target-typed new: as an argument, an expression body, the
   /// operand of <c>??</c> and a branch of a conditional, and with a method group, a lambda or another delegate.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_DelegateConstructor_ListEachOtherInBothDirections()
   {
      (string Method, string Callee, int Line, int Column, OutgoingCallKind Kind)[] expected =
      [
         ("Create", "CreatedCallback", 22, 25, OutgoingCallKind.Explicit),
         ("Create", "CreatedCallback", 24, 24, OutgoingCallKind.Explicit),
         ("Create", "CreatedCallback", 25, 31, OutgoingCallKind.Explicit),
         ("Create", "CreatedCallback", 26, 24, OutgoingCallKind.Explicit),
         ("Things", "CreatedThing", 34, 23, OutgoingCallKind.Explicit),
         ("Things", "CreatedThing", 35, 28, OutgoingCallKind.Explicit),
         ("Make", "TypedCallback", 21, 42, OutgoingCallKind.Explicit),
         ("Pass", "TypedCallback", 25, 23, OutgoingCallKind.Explicit),
         ("Pass", "TypedCallback", 26, 30, OutgoingCallKind.Explicit),
         ("Pass", "TypedCallback", 27, 39, OutgoingCallKind.Explicit),
         ("Pass", "TypedCallback", 28, 54, OutgoingCallKind.Explicit),
         ("Pass", "TypedFactory", 29, 35, OutgoingCallKind.Explicit),
      ];
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var compilation = await solution.Projects.First().GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var methods = new[] { "CreatedCallbackUses", "TypedCallbackUses" }
         .SelectMany(type => (compilation.GetTypeByMetadataName($"ReferenceSearchTestProject.{type}") ?? throw new InvalidOperationException($"The fixture declares {type}")).GetMembers())
         .OfType<IMethodSymbol>()
         .Where(method => method.MethodKind == MethodKind.Ordinary)
         .ToList();
      var constructors = new[] { "CreatedCallback", "CreatedThing", "TypedCallback", "TypedFactory`1" }
         .Select(type => Assert.Single((compilation.GetTypeByMetadataName($"ReferenceSearchTestProject.{type}") ?? throw new InvalidOperationException($"The fixture declares {type}")).InstanceConstructors))
         .ToList();

      var listed = new List<(string Method, string Callee, int Line, int Column, OutgoingCallKind Kind, string? Through)>();
      foreach (var method in methods)
      {
         listed.AddRange((await OutgoingCalls.FindAsync(method, solution, CT))
            .Where(call => call.Callee is IMethodSymbol { MethodKind: MethodKind.Constructor })
            .Select(call => (method.Name, call.Callee.ContainingType.Name, Line(call.Location), Column(call.Location), call.Kind, call.Through?.ToDisplayString())));
      }

      var reported = new List<(string Method, string Callee, int Line, int Column, string? Through)>();
      foreach (var constructor in constructors)
      {
         foreach (var caller in await ReferenceSearch.FindCallersAsync(constructor, solution, CT))
         {
            foreach (var method in methods.Where(method => IsDeclaredIn(caller.CallingSymbol, method)))
               reported.AddRange(caller.Sites.Select(site => (method.Name, constructor.ContainingType.Name, Line(site.Location), Column(site.Location), site.Through?.ToDisplayString())));
         }
      }

      Assert.Equivalent(expected.Select(call => (call.Method, call.Callee, call.Line, call.Column, call.Kind, (string?)null)), listed, strict: true);
      Assert.Equivalent(expected.Select(call => (call.Method, call.Callee, call.Line, call.Column, (string?)null)), reported, strict: true);
   }

   private const string DispatchFixture = "NamedCallDispatch.cs";

   private const string AbstractDispatchFixture = "NamedCallDispatchAbstract.cs";

   private const string HidingDispatchFixture = "NamedCallDispatchHiding.cs";

   /// <summary>
   /// The calls of each method of the named-call dispatch fixtures, as in <see cref="ExpectedCalls"/>, each with the
   /// member it binds to when that is another: the method's own calls first, then the entries under the overrides and
   /// implementations of the members they bind to.
   /// </summary>
   /// <remarks>
   /// Sources lists RoutedWords.Next, Constrained the Area of the two classes, and Spans the ref struct's Width, though
   /// their receivers cannot hold those types. Find-callers lists each, as it checks no receiver of a named call.
   /// </remarks>
   private static readonly Dictionary<string, (string Callee, int Line, int Column, OutgoingCallKind Kind, string? Through)[]> ExpectedDispatchCalls = new()
   {
      ["RoutedUses.Shapes"] =
      [
         ("IRoutedShape.Describe", 112, 13, OutgoingCallKind.Explicit, null),
         ("IRoutedShape.Area", 113, 20, OutgoingCallKind.Explicit, null),
         ("IRoutedShape.Label", 113, 35, OutgoingCallKind.Explicit, null),
         ("string.Length", 113, 41, OutgoingCallKind.Explicit, null),
         ("RoutedSquare.Area", 113, 57, OutgoingCallKind.Explicit, null),
         ("IRoutedShape.Area", 113, 57, OutgoingCallKind.Explicit, "RoutedSquare.Area"),
         ("RoutedPoint.Area", 113, 72, OutgoingCallKind.Explicit, null),
         ("IRoutedShape.Area", 113, 72, OutgoingCallKind.Explicit, "RoutedPoint.Area"),
         ("RoutedCircle.Describe", 112, 13, OutgoingCallKind.Explicit, "IRoutedShape.Describe"),
         ("RoutedCircle.IRoutedShape.Area", 113, 20, OutgoingCallKind.Explicit, "IRoutedShape.Area"),
         ("RoutedPoint.Area", 113, 20, OutgoingCallKind.Explicit, "IRoutedShape.Area"),
         ("RoutedSquare.Area", 113, 20, OutgoingCallKind.Explicit, "IRoutedShape.Area"),
         ("RoutedCircle.Label", 113, 35, OutgoingCallKind.Explicit, "IRoutedShape.Label"),
         ("RoutedPoint.Label", 113, 35, OutgoingCallKind.Explicit, "IRoutedShape.Label"),
         ("RoutedSquare.Label", 113, 35, OutgoingCallKind.Explicit, "IRoutedShape.Label"),
      ],
      ["RoutedUses.Animals"] =
      [
         ("RoutedAnimal.Sound", 117, 14, OutgoingCallKind.Explicit, null),
         ("RoutedAnimal.Move", 117, 31, OutgoingCallKind.Explicit, null),
         ("RoutedBird.Move", 117, 45, OutgoingCallKind.Explicit, null),
         ("RoutedAnimal.Move", 117, 45, OutgoingCallKind.Explicit, "RoutedBird.Move"),
         ("RoutedParrot.Sound", 117, 61, OutgoingCallKind.Explicit, null),
         ("RoutedBird.Sound", 117, 61, OutgoingCallKind.Explicit, "RoutedParrot.Sound"),
         ("RoutedAnimal.Sound", 117, 61, OutgoingCallKind.Explicit, "RoutedParrot.Sound"),
         ("RoutedBird.Sound", 117, 14, OutgoingCallKind.Explicit, "RoutedAnimal.Sound"),
         ("RoutedDog.Sound", 117, 14, OutgoingCallKind.Explicit, "RoutedAnimal.Sound"),
         ("RoutedParrot.Sound", 117, 14, OutgoingCallKind.Explicit, "RoutedAnimal.Sound"),
         ("RoutedPet.Sound", 117, 14, OutgoingCallKind.Explicit, "RoutedAnimal.Sound"),
         ("RoutedBird.Move", 117, 31, OutgoingCallKind.Explicit, "RoutedAnimal.Move"),
         ("RoutedPenguin.Move", 117, 31, OutgoingCallKind.Explicit, "RoutedAnimal.Move"),
         ("RoutedPenguin.Move", 117, 45, OutgoingCallKind.Explicit, "RoutedBird.Move"),
      ],
      ["RoutedUses.Sources"] =
      [
         ("IRoutedSource<T>.Next", 119, 69, OutgoingCallKind.Explicit, null),
         ("RoutedNumbers.Next", 119, 69, OutgoingCallKind.Explicit, "IRoutedSource<T>.Next"),
         ("RoutedWords.Next", 119, 69, OutgoingCallKind.Explicit, "IRoutedSource<T>.Next"),
      ],
      ["RoutedUses.Constrained"] =
      [
         ("IRoutedShape.Area", 123, 13, OutgoingCallKind.Explicit, null),
         ("RoutedCircle.IRoutedShape.Area", 123, 13, OutgoingCallKind.Explicit, "IRoutedShape.Area"),
         ("RoutedPoint.Area", 123, 13, OutgoingCallKind.Explicit, "IRoutedShape.Area"),
         ("RoutedSquare.Area", 123, 13, OutgoingCallKind.Explicit, "IRoutedShape.Area"),
      ],
      ["RoutedUses.Spans"] =
      [
         ("IRoutedSpan.Width", 127, 12, OutgoingCallKind.Explicit, null),
         ("IRoutedSpan.Width", 127, 28, OutgoingCallKind.Explicit, null),
         ("RoutedSpanShape.Width", 127, 12, OutgoingCallKind.Explicit, "IRoutedSpan.Width"),
         ("RoutedSpanShape.Width", 127, 28, OutgoingCallKind.Explicit, "IRoutedSpan.Width"),
      ],
      ["RoutedUses.Made"] =
      [
         ("IRoutedMaker.Make", 131, 9, OutgoingCallKind.Explicit, null),
         ("RoutedMaker.Make", 131, 9, OutgoingCallKind.Explicit, "IRoutedMaker.Make"),
      ],
      ["RoutedPenguin.Move"] =
      [
         ("RoutedBird.Move", 70, 42, OutgoingCallKind.Explicit, null),
      ],
      ["RoutedAbstractUses.Vehicles"] =
      [
         ("RoutedVehicle.Wheels", 37, 65, OutgoingCallKind.Explicit, null),
         ("RoutedBike.Wheels", 37, 65, OutgoingCallKind.Explicit, "RoutedVehicle.Wheels"),
         ("RoutedTruck.Wheels", 37, 65, OutgoingCallKind.Explicit, "RoutedVehicle.Wheels"),
      ],
      ["RoutedAbstractUses.Tools"] =
      [
         ("IRoutedTool.Use", 39, 55, OutgoingCallKind.Explicit, null),
         ("IRoutedSealedTool.IRoutedTool.Use", 39, 55, OutgoingCallKind.Explicit, "IRoutedTool.Use"),
         ("RoutedHammer.Use", 39, 55, OutgoingCallKind.Explicit, "IRoutedTool.Use"),
      ],
      ["RoutedHidingUses.Lamps"] =
      [
         ("RoutedLamp.Glow", 49, 79, OutgoingCallKind.Explicit, null),
         ("RoutedNewLamp.Glow", 49, 96, OutgoingCallKind.Explicit, null),
         ("RoutedNewLampChild.Glow", 49, 96, OutgoingCallKind.Explicit, "RoutedNewLamp.Glow"),
      ],
      ["RoutedHidingUses.Switches"] =
      [
         ("IRoutedSwitch.Flip", 53, 15, OutgoingCallKind.Explicit, null),
         ("RoutedSwitch.Flip", 54, 13, OutgoingCallKind.Explicit, null),
         ("IRoutedSwitch.Flip", 54, 13, OutgoingCallKind.Explicit, "RoutedSwitch.Flip"),
         ("RoutedResetSwitch.Flip", 53, 15, OutgoingCallKind.Explicit, "IRoutedSwitch.Flip"),
         ("RoutedSwitch.Flip", 53, 15, OutgoingCallKind.Explicit, "IRoutedSwitch.Flip"),
      ],
   };

   public static TheoryData<string> DispatchMethods => [.. ExpectedDispatchCalls.Keys];

   [Theory]
   [MemberData(nameof(DispatchMethods))]
   public async Task OutgoingCalls_NamedCallThroughAVirtualOrInterfaceMember_ListsEachMemberThatFindCallersListsTheCallUnder(string method)
   {
      var lookup = new LookupByName { Name = method };
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var symbol = (await new SymbolLookupService(_fixture.Workspace).FindSingleAsync<IMethodSymbol>(lookup, LookupFilters.CallableMethod, CT)).Symbol;

      var calls = await OutgoingCalls.FindAsync(symbol, solution, CT);
      var result = await new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .AnalyzeMethodAsync(lookup, IncludeCalls.Outgoing, maxOutgoingCalls: 100, cancellationToken: CT);

      Assert.Equal(
         ExpectedDispatchCalls[method],
         calls.Select(c => (Name(c.Callee), Line(c.Location), Column(c.Location), c.Kind, c.Through is { } through ? Name(through) : null)));
      var listed = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls");
      Assert.Equal(
         ExpectedDispatchCalls[method].Select(c => (c.Line, c.Column, c.Kind, c.Through)),
         listed.Select(c => (c.CallSite.Line, c.CallSite.Column, c.Kind, c.Through is { } through ? Describe(through) : null)));
      Assert.Equal(ExpectedDispatchCalls[method].Length, result.Data.OutgoingCallCount);
      Assert.All(listed, c => Assert.Contains(c.CallSite.FilePath, new[] { DispatchFixture, AbstractDispatchFixture, HidingDispatchFixture }));
   }

   [Fact]
   public async Task GetOutgoingCalls_NamedCallsThroughVirtualMembers_ListEachOverrideWithTheKindOfTheSiteThroughTheBoundMember()
   {
      var result = await GetOutgoingCallsAsync(new LookupByName { Name = "RoutedUses.Animals" });

      Assert.Equal(
         [
            ("RoutedAnimal.Sound", Kinds(OutgoingCallKind.Explicit), null),
            ("RoutedAnimal.Move", Kinds(OutgoingCallKind.Explicit), null),
            ("RoutedBird.Move", Kinds(OutgoingCallKind.Explicit), null),
            ("RoutedAnimal.Move", Kinds(OutgoingCallKind.Explicit), "RoutedBird.Move"),
            ("RoutedParrot.Sound", Kinds(OutgoingCallKind.Explicit), null),
            ("RoutedBird.Sound", Kinds(OutgoingCallKind.Explicit), "RoutedParrot.Sound"),
            ("RoutedAnimal.Sound", Kinds(OutgoingCallKind.Explicit), "RoutedParrot.Sound"),
            ("RoutedBird.Sound", Kinds(OutgoingCallKind.Explicit), "RoutedAnimal.Sound"),
            ("RoutedDog.Sound", Kinds(OutgoingCallKind.Explicit), "RoutedAnimal.Sound"),
            ("RoutedParrot.Sound", Kinds(OutgoingCallKind.Explicit), "RoutedAnimal.Sound"),
            ("RoutedPet.Sound", Kinds(OutgoingCallKind.Explicit), "RoutedAnimal.Sound"),
            ("RoutedBird.Move", Kinds(OutgoingCallKind.Explicit), "RoutedAnimal.Move"),
            ("RoutedPenguin.Move", Kinds(OutgoingCallKind.Explicit), "RoutedAnimal.Move"),
            ("RoutedPenguin.Move", Kinds(OutgoingCallKind.Explicit), "RoutedBird.Move"),
         ],
         CalleesWithThrough(result));
      Assert.Equal(14, result.Data.OutgoingCallCount);
   }

   /// <summary>
   /// The limit of 6 ends inside the site of parrot.Sound(), which also lists the two members RoutedParrot.Sound overrides.
   /// </summary>
   [Fact]
   public async Task AnalyzeMethod_LimitInsideASiteWithBaseMembers_KeepsTheBoundMemberOfTheSite()
   {
      var result = await new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .AnalyzeMethodAsync(new LookupByName { Name = "RoutedUses.Animals" }, IncludeCalls.Outgoing, maxOutgoingCalls: 6, cancellationToken: CT);

      var listed = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls");
      Assert.Equal(
         [
            ("RoutedAnimal.Sound", 117, 14, OutgoingCallKind.Explicit),
            ("RoutedAnimal.Move", 117, 31, OutgoingCallKind.Explicit),
            ("RoutedBird.Move", 117, 45, OutgoingCallKind.Explicit),
            ("RoutedAnimal.Move", 117, 45, OutgoingCallKind.Explicit),
            ("RoutedParrot.Sound", 117, 61, OutgoingCallKind.Explicit),
            ("RoutedBird.Sound", 117, 61, OutgoingCallKind.Explicit),
         ],
         listed.Select(c => (Describe(c.Symbol), c.CallSite.Line, c.CallSite.Column, c.Kind)));
      Assert.Equal(14, result.Data.OutgoingCallCount);
   }

   /// <summary>
   /// The limit of 6 callees ends inside the site of parrot.Sound(), whose bound member comes before the members it
   /// overrides.
   /// </summary>
   [Fact]
   public async Task GetOutgoingCalls_LimitInsideASiteWithBaseMembers_KeepsTheBoundMemberOfTheSite()
   {
      var result = await new GetOutgoingCallsTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .GetOutgoingCallsAsync(new LookupByName { Name = "RoutedUses.Animals" }, maxResults: 6, cancellationToken: CT);

      Assert.Equal(
         [
            ("RoutedAnimal.Sound", Kinds(OutgoingCallKind.Explicit), null),
            ("RoutedAnimal.Move", Kinds(OutgoingCallKind.Explicit), null),
            ("RoutedBird.Move", Kinds(OutgoingCallKind.Explicit), null),
            ("RoutedAnimal.Move", Kinds(OutgoingCallKind.Explicit), "RoutedBird.Move"),
            ("RoutedParrot.Sound", Kinds(OutgoingCallKind.Explicit), null),
            ("RoutedBird.Sound", Kinds(OutgoingCallKind.Explicit), "RoutedParrot.Sound"),
         ],
         CalleesWithThrough(result));
      Assert.Equal(14, result.Data.OutgoingCallCount);
   }

   /// <summary>
   /// The methods of the named-call dispatch fixture call an interface, an abstract and a virtual member, each with
   /// overrides or implementations, among them a sealed override, an explicit implementation, a default interface
   /// method, a struct, a ref struct, a generic interface, a static abstract member, an abstract override with no
   /// override below it, a re-abstracted interface member, members that hide a virtual member with new and their
   /// overrides, and a class that implements an interface again.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_NamedCallsThroughVirtualMembers_ListEachOtherInBothDirections()
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var compilation = await solution.Projects.First().GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var types = compilation.GlobalNamespace.GetNamespaceMembers().Single(ns => ns.Name == "ReferenceSearchTestProject").GetTypeMembers()
         .Where(type => type.Locations.Any(location => FileName(location) is DispatchFixture or AbstractDispatchFixture or HidingDispatchFixture))
         .ToList();
      var members = types
         .SelectMany(type => type.GetMembers())
         .Where(member => member is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation } or IPropertySymbol)
         .ToList();
      var callsByMethod = new List<(IMethodSymbol Method, List<OutgoingCall> Calls)>();
      foreach (var method in members.OfType<IMethodSymbol>())
         callsByMethod.Add((method, await OutgoingCalls.FindAsync(method, solution, CT)));

      Assert.Equal(34, types.Count);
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

   private const string EventFixture = "EventCallerUses.cs";

   /// <summary>
   /// The events of the fixture: a field-like event that its class subscribes to, unsubscribes from and raises with
   /// ?.Invoke and with a call, an event with custom accessors, a virtual event and its override, and an interface event
   /// and its implementation, each raised in its class when it is field-like.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_Events_ListEachSubscriptionUnsubscriptionAndRaiseInBothDirections()
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var compilation = await solution.Projects.First().GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var types = compilation.GlobalNamespace.GetNamespaceMembers().Single(ns => ns.Name == "ReferenceSearchTestProject").GetTypeMembers()
         .Where(type => type.Locations.Any(location => FileName(location) == EventFixture))
         .ToList();
      var methods = types.SelectMany(type => type.GetMembers()).OfType<IMethodSymbol>().Where(method => method.MethodKind == MethodKind.Ordinary).ToList();
      var callsByMethod = new List<(IMethodSymbol Method, List<OutgoingCall> Calls)>();
      foreach (var method in methods)
         callsByMethod.Add((method, await OutgoingCalls.FindAsync(method, solution, CT)));

      var listedByEvent = new Dictionary<string, List<(string Method, int Line, int Column, string? Through)>>();
      var reportedByEvent = new Dictionary<string, List<(string Method, int Line, int Column, string? Through)>>();
      foreach (var @event in types.SelectMany(type => type.GetMembers()).OfType<IEventSymbol>())
      {
         var name = $"{@event.ContainingType.Name}.{@event.Name}";
         listedByEvent[name] = callsByMethod
            .SelectMany(entry => entry.Calls
               .Where(call => ReferenceSearch.DeclarationComparer.Instance.Equals(call.Callee, @event))
               .Select(call => (entry.Method.Name, Line(call.Location), Column(call.Location), call.Through?.ToDisplayString())))
            .Distinct()
            .Order()
            .ToList();
         var reported = new List<(string Method, int Line, int Column, string? Through)>();
         foreach (var caller in await ReferenceSearch.FindCallersAsync(@event, solution, CT))
         {
            foreach (var (method, _) in callsByMethod.Where(entry => IsDeclaredIn(caller.CallingSymbol, entry.Method)))
               reported.AddRange(caller.Sites.Select(site => (method.Name, Line(site.Location), Column(site.Location), site.Through?.ToDisplayString())));
         }

         reportedByEvent[name] = [.. reported.Distinct().Order()];
      }

      const string Beacon = "ReferenceSearchTestProject.Beacon.Flashed";
      const string HarborBeacon = "ReferenceSearchTestProject.HarborBeacon.Flashed";
      const string Signal = "ReferenceSearchTestProject.ISignal.Signaled";
      const string Flare = "ReferenceSearchTestProject.Flare.Signaled";
      var expected = new Dictionary<string, List<(string Method, int Line, int Column, string? Through)>>
      {
         ["Lamp.Dimmed"] = [("Dim", 17, 7, null), ("Dim", 18, 7, null), ("Wire", 11, 7, null), ("Wire", 12, 7, null)],
         ["Switchboard.Flipped"] = [("Board", 65, 13, null), ("Board", 66, 13, null)],
         ["Beacon.Flashed"] = [("Beacons", 71, 14, null), ("Beacons", 72, 14, HarborBeacon), ("Flash", 39, 36, null), ("FlashHarbor", 46, 42, HarborBeacon)],
         ["HarborBeacon.Flashed"] = [("Beacons", 71, 14, Beacon), ("Beacons", 72, 14, null), ("Flash", 39, 36, Beacon), ("FlashHarbor", 46, 42, null)],
         ["ISignal.Signaled"] = [("Fire", 58, 35, Flare), ("Signals", 77, 14, null), ("Signals", 78, 13, Flare)],
         ["Flare.Signaled"] = [("Fire", 58, 35, null), ("Signals", 77, 14, Signal), ("Signals", 78, 13, null)],
      };
      Assert.Equivalent(expected, reportedByEvent, strict: true);
      Assert.Equivalent(expected, listedByEvent, strict: true);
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
   /// Returns the members in source of <paramref name="compilation"/> that a call binding to <paramref name="bound"/> is
   /// also listed under: those that it overrides or implements, directly or in turn, and those that override or
   /// implement it.
   /// </summary>
   /// <remarks>
   /// The compiler's overrides, explicit implementations and interface mappings of each type relate the members, so a
   /// member that implements an interface only through a derived type's mapping counts too. Hiding relates none.
   /// </remarks>
   private static List<ISymbol> SourceHierarchy(Compilation compilation, ISymbol bound)
   {
      var bases = new List<(ISymbol Member, ISymbol Base)>();
      foreach (var type in SourceTypes(compilation.Assembly.GlobalNamespace))
      {
         foreach (var member in type.GetMembers())
         {
            IEnumerable<ISymbol?> declared = member switch
            {
               IMethodSymbol method => [method.OverriddenMethod, .. method.ExplicitInterfaceImplementations],
               IPropertySymbol property => [property.OverriddenProperty, .. property.ExplicitInterfaceImplementations],
               IEventSymbol @event => [@event.OverriddenEvent, .. @event.ExplicitInterfaceImplementations],
               _ => [],
            };
            bases.AddRange(declared.OfType<ISymbol>().Select(baseMember => (member.OriginalDefinition, baseMember.OriginalDefinition)));
         }

         foreach (var interfaceMember in type.AllInterfaces.SelectMany(contract => contract.GetMembers()))
         {
            if (type.FindImplementationForInterfaceMember(interfaceMember) is { } implementation)
               bases.Add((implementation.OriginalDefinition, interfaceMember.OriginalDefinition));
         }
      }

      var related = Closure(bound.OriginalDefinition, member => bases.Where(link => SymbolEqualityComparer.Default.Equals(link.Member, member)).Select(link => link.Base))
         .Concat(Closure(bound.OriginalDefinition, member => bases.Where(link => SymbolEqualityComparer.Default.Equals(link.Base, member)).Select(link => link.Member)));
      return [.. related.Where(member => member.Locations.Any(location => location.IsInSource)).Distinct<ISymbol>(SymbolEqualityComparer.Default)];

      static List<ISymbol> Closure(ISymbol start, Func<ISymbol, IEnumerable<ISymbol>> next)
      {
         var found = new List<ISymbol>();
         var pending = new Stack<ISymbol>(next(start));
         while (pending.TryPop(out var current))
         {
            if (SymbolEqualityComparer.Default.Equals(current, start) || found.Contains(current, SymbolEqualityComparer.Default))
               continue;

            found.Add(current);
            foreach (var further in next(current))
               pending.Push(further);
         }

         return found;
      }
   }

   /// <summary>
   /// Returns each type paired with each method, as find_callers lists the methods' calls through an interface member,
   /// written or inserted: under every implementation of the member, whatever the receiver can hold.
   /// </summary>
   /// <remarks>
   /// get_outgoing_calls lists the calls under every implementation too, see <see cref="SourceHierarchy"/>, and so does
   /// find_references, see <see cref="WithEveryType"/>.
   /// </remarks>
   private static IEnumerable<(string Type, string Method)> UnderEveryImplementation(IEnumerable<string> types, IEnumerable<string> methods) =>
      types.SelectMany(type => methods.Select(method => (type, method)));

   /// <summary>
   /// Returns each type paired with each line of a using or loop, as find_references lists the calls through
   /// IDisposable.Dispose, written or inserted: the Dispose of each type implements it.
   /// </summary>
   private static IEnumerable<(string Type, int Line, bool IsImplicit)> WithEveryType(IEnumerable<string> types, int[] lines) =>
      types.SelectMany(type => lines.Select(line => (type, line, true)));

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

      Assert.Equal(
         [("System.IDisposable.Dispose", Kinds(OutgoingCallKind.Using), null), ("A.AppBase.Dispose", Kinds(OutgoingCallKind.Using), "System.IDisposable.Dispose")],
         (callees.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
            .Select(c => ($"{c.Symbol.ContainingType}.{c.Symbol.Name}", Kinds([.. c.CallKinds]), c.Through is { } through ? $"{through.ContainingType}.{through.Name}" : null)));
      Assert.Equal(2, callees.Data.OutgoingCallCount);
      Assert.Equal(
         [
            ("System.IDisposable.Dispose", 10, 69, OutgoingCallKind.Using),
            ("System.IDisposable.Dispose", 10, 90, OutgoingCallKind.Using),
            ("A.AppBase.Dispose", 10, 69, OutgoingCallKind.Using),
            ("A.AppBase.Dispose", 10, 90, OutgoingCallKind.Using),
         ],
         (analysis.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
            .Select(c => ($"{c.Symbol.ContainingType}.{c.Symbol.Name}", c.CallSite.Line, c.CallSite.Column, c.Kind)));
      Assert.Equal(4, analysis.Data.OutgoingCallCount);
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
         ["R.R(R original)", "R.R()", "bool R.Equals(R? other)", "bool R.Equals(object? obj)", "S.S()", "S.S(int x)", "bool D.Equals(R? other)", "bool D.Equals(object? obj)"],
         (callees.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls")).Select(c => Signature(c.Symbol)));
      Assert.Equal(8, callees.Data.OutgoingCallCount);
   }

   /// <summary>
   /// The compiler declares Key's Equals(Key?), which implements IEquatable&lt;Key&gt;.Equals. SymbolFinder's search for
   /// the implementations of IEquatable&lt;T&gt;.Equals misses it, see <c>ReferenceSearch.FindPlatformSubtypesAsync</c>.
   /// </summary>
   [Fact]
   public async Task GetOutgoingCallsAndFindCallers_CallThroughAPlatformInterfaceThatARecordImplements_ListTheGeneratedMember()
   {
      var code = @"
public record Key(int Value);

public sealed class Matcher<T> where T : System.IEquatable<T>
{
    public bool Same(T first, T second) => first.Equals(second);
}";
      using var workspace = new AdhocWorkspace();
      var (solution, projectId) = AddProject(workspace.CurrentSolution, "Records", "Records", [], [("Matcher.cs", code)]);
      var project = solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project");
      var document = project.Documents.Single();
      var view = FakeWorkspace(solution, document);
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
      var keyEquals = Assert.Single(
         (compilation.GetTypeByMetadataName("Key") ?? throw new InvalidOperationException("The project declares Key")).GetMembers("Equals"),
         member => member is IMethodSymbol { Parameters: [{ Type.Name: "Key" }] });

      var callees = await new GetOutgoingCallsTool(view, new SymbolLookupService(view))
         .GetOutgoingCallsAsync(new LookupByPosition { FilePath = document.FilePath ?? "", Line = 6, Column = 17 }, cancellationToken: CT);
      var callers = await ReferenceSearch.FindCallersAsync(keyEquals, solution, CT);

      Assert.Equal(
         [("bool IEquatable<T>.Equals(T? other)", null), ("bool Key.Equals(Key? other)", "System.IEquatable<T>.Equals")],
         (callees.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
            .Select(c => (Signature(c.Symbol), c.Through is { } through ? $"{through.ContainingType}.{through.Name}" : null)));
      Assert.Equal(2, callees.Data.OutgoingCallCount);
      Assert.Equal(
         [("Same", 6, 50, "M:System.IEquatable`1.Equals(`0)")],
         callers.SelectMany(caller => caller.Sites.Select(site => (
            caller.CallingSymbol?.Name,
            site.Location.GetLineSpan().StartLinePosition.Line + 1,
            site.Location.GetLineSpan().StartLinePosition.Character + 1,
            site.Through?.GetDocumentationCommentId()))));
   }

   /// <summary>
   /// Two projects compile one file whose #if puts the same code in namespace N1 in the first project and in N2 in the
   /// second, so the two Res types share a location but not a documentation ID.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task GetOutgoingCalls_SameCodeInAnotherNamespacePerProject_ListsTheResOfEachProject(bool sameAssemblyName)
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
         new[] { "System.IDisposable.Dispose", "N1.Res.Dispose", "N2.Res.Dispose" },
         (callees.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls")).Select(c => $"{c.Symbol.ContainingType}.{c.Symbol.Name}"),
         strict: true);
      Assert.Equal(3, callees.Data.OutgoingCallCount);
   }

   /// <summary>
   /// Primary constructors of each kind of type, with and without base arguments. Base arguments bind to an overload,
   /// fill an optional parameter, fill a params array or params collection, convert an argument, or name the base type
   /// through a type argument, a qualified name, an alias or a library type. A partial type declares its parameter list on
   /// one part, and only ChainPc has explicit constructors besides its primary one.
   /// </summary>
   private const string PrimaryConstructorShapes = """
using System;
using System.Collections;
using System.Collections.Generic;
using AliasBase = Shapes.Base;

namespace Shapes;

public class Base { public Base(int value) { } public Base(string text) { } }
public class BaseG<T> { public BaseG(T value) { } }
public class BaseOpt { public BaseOpt(int value, int extra = 5) { } }
public class BaseParams { public BaseParams(params int[] values) { } }
public sealed class Bag : IEnumerable<int> { public void Add(int item) { } public IEnumerator<int> GetEnumerator() => throw new InvalidOperationException(); IEnumerator IEnumerable.GetEnumerator() => GetEnumerator(); }
public class BaseBag { public BaseBag(params Bag items) { } }
public class BaseOv { public BaseOv(int value) { } public BaseOv(long value) { } }
public struct Conv { public static implicit operator Conv(int value) => default; }
public class BaseConv { public BaseConv(Conv value) { } }
public class BaseNone { }
public record RBase(int V);
public static class Helper { public static int Twice(int value) => value * 2; }
public class PlainPc(int y) { public int Y => Helper.Twice(y); }
public class ClassPc(int y) : Base(Helper.Twice(y)) { }
public struct StructPc(int y) { public int Y = Helper.Twice(y); }
public record RecordPc(int Y) : RBase(Helper.Twice(Y));
public record struct RecordStructPc(int Y) { public int Z = Helper.Twice(Y); }
public class GenericPc<T>(T y) : BaseG<T>(y) { }
public class GenericClosedPc<T>(T y) : BaseG<int>(1) { }
public struct GenericStructPc<T>(T y) { public T Value => y; }
public class Outer<T>
{
   public class Inner(T y) : BaseG<T>(y) { }
   public struct InnerStruct(T y) { public T Value => y; }
   public record InnerRecord(T Y) : RBase(1);
}
public class OptionalPc(int y) : BaseOpt(y) { }
public class ParamsPc(int y) : BaseParams(y, y) { }
public class BagPc(int y) : BaseBag(y, y) { }
public class OverloadPc(short y) : BaseOv(y) { }
public class ConvertedPc(int y) : BaseConv(y) { }
public class QualifiedPc(int y) : Shapes.Base(y) { }
public class AliasedPc(int y) : AliasBase(y) { }
public class ExceptionPc(string message) : Exception(message) { }
public partial class PartialPc(int y) : Base(y) { }
public partial class PartialPc { public int Z => 1; }
public partial class SplitPc { public int Z => 1; }
public partial class SplitPc(int y) : Base(y);
public partial class SplitImplicitPc : BaseNone { }
public partial class SplitImplicitPc(int y);
public class ChainPc(int y) : Base(y)
{
   public ChainPc() : this(0) { }
   public ChainPc(string text) : this(text.Length) { }
}
public static class Creations
{
   public static void Make()
   {
      _ = new StructPc(1); _ = new RecordStructPc(1); _ = new GenericStructPc<int>(1); _ = new Outer<int>.InnerStruct(1); _ = new GenericPc<int>(1);
   }
}
""";

   /// <summary>
   /// The calls of each primary constructor in <see cref="PrimaryConstructorShapes"/>, each as the caller's type, the
   /// callee, the site's line and column, and the kind. Field initializers count under their fields, and an implicit base
   /// call is listed under no constructor.
   /// </summary>
   private static readonly (string Caller, string Callee, int Line, int Column, OutgoingCallKind Kind)[] PrimaryConstructorCalls =
   [
      ("ClassPc", "Shapes.Base.Base(int)", 21, 31, OutgoingCallKind.Explicit),
      ("ClassPc", "Shapes.Helper.Twice(int)", 21, 43, OutgoingCallKind.Explicit),
      ("RecordPc", "Shapes.RBase.RBase(int)", 23, 33, OutgoingCallKind.Explicit),
      ("RecordPc", "Shapes.Helper.Twice(int)", 23, 46, OutgoingCallKind.Explicit),
      ("GenericPc<T>", "Shapes.BaseG<T>.BaseG(T)", 25, 34, OutgoingCallKind.Explicit),
      ("GenericClosedPc<T>", "Shapes.BaseG<T>.BaseG(T)", 26, 40, OutgoingCallKind.Explicit),
      ("Outer<T>.Inner", "Shapes.BaseG<T>.BaseG(T)", 30, 30, OutgoingCallKind.Explicit),
      ("Outer<T>.InnerRecord", "Shapes.RBase.RBase(int)", 32, 37, OutgoingCallKind.Explicit),
      ("OptionalPc", "Shapes.BaseOpt.BaseOpt(int, int)", 34, 34, OutgoingCallKind.Explicit),
      ("ParamsPc", "Shapes.BaseParams.BaseParams(params int[])", 35, 32, OutgoingCallKind.Explicit),
      ("BagPc", "Shapes.BaseBag.BaseBag(params Shapes.Bag)", 36, 29, OutgoingCallKind.Explicit),
      ("BagPc", "Shapes.Bag.Bag()", 36, 36, OutgoingCallKind.CollectionExpression),
      ("BagPc", "Shapes.Bag.Add(int)", 36, 37, OutgoingCallKind.CollectionExpression),
      ("BagPc", "Shapes.Bag.Add(int)", 36, 40, OutgoingCallKind.CollectionExpression),
      ("OverloadPc", "Shapes.BaseOv.BaseOv(int)", 37, 36, OutgoingCallKind.Explicit),
      ("ConvertedPc", "Shapes.BaseConv.BaseConv(Shapes.Conv)", 38, 35, OutgoingCallKind.Explicit),
      ("ConvertedPc", "Shapes.Conv.implicit operator Shapes.Conv(int)", 38, 44, OutgoingCallKind.Conversion),
      ("QualifiedPc", "Shapes.Base.Base(int)", 39, 42, OutgoingCallKind.Explicit),
      ("AliasedPc", "Shapes.Base.Base(int)", 40, 33, OutgoingCallKind.Explicit),
      ("ExceptionPc", "System.Exception.Exception(string?)", 41, 44, OutgoingCallKind.Explicit),
      ("PartialPc", "Shapes.Base.Base(int)", 42, 41, OutgoingCallKind.Explicit),
      ("SplitPc", "Shapes.Base.Base(int)", 45, 39, OutgoingCallKind.Explicit),
      ("ChainPc", "Shapes.Base.Base(int)", 48, 31, OutgoingCallKind.Explicit),
   ];

   [Fact]
   public async Task OutgoingCalls_PrimaryConstructors_ListExactlyTheCallsOfEachShape()
   {
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(PrimaryConstructorShapes);
      try
      {
         var solution = workspace.CurrentSolution;
         var listed = new List<(string Caller, string Callee, int Line, int Column, OutgoingCallKind Kind)>();
         var primaryConstructors = await GetPrimaryConstructorsAsync(document.Project);
         Assert.Equal(24, primaryConstructors.Count);
         foreach (var constructor in primaryConstructors)
         {
            listed.AddRange((await OutgoingCalls.FindAsync(constructor, solution, CT))
               .Select(call => (CallerName(constructor), call.Callee.ToDisplayString(), Line(call.Location), Column(call.Location), call.Kind)));
         }

         Assert.Equivalent(PrimaryConstructorCalls, listed, strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// Each searched member is a constructor that a primary constructor can call, or a member that its base arguments
   /// call. ChainPc's explicit constructors call its primary constructor through this(...).
   /// </summary>
   [Fact]
   public async Task FindCallers_PrimaryConstructors_ListEachCallOfEachShapeUnderItsPrimaryConstructor()
   {
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(PrimaryConstructorShapes);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         INamedTypeSymbol Type(string name) => compilation.GetTypeByMetadataName(name) ?? throw new InvalidOperationException($"The project declares {name}");
         var searched = new[] { "Base", "BaseG`1", "BaseOpt", "BaseParams", "BaseBag", "BaseOv", "BaseConv", "BaseNone", "RBase", "Bag" }
            .SelectMany(name => Type($"Shapes.{name}").InstanceConstructors.Where(constructor => !constructor.IsImplicitlyDeclared || constructor.Parameters.IsEmpty))
            .Concat<ISymbol>(Type("Shapes.Bag").GetMembers("Add"))
            .Concat(Type("Shapes.Helper").GetMembers("Twice"))
            .Concat(Type("Shapes.Conv").GetMembers().OfType<IMethodSymbol>().Where(method => method.MethodKind == MethodKind.Conversion))
            .Concat(Type("System.Exception").InstanceConstructors.Where(constructor => constructor.Parameters is [{ Type.SpecialType: SpecialType.System_String }]))
            .ToList();
         Assert.Equal(16, searched.Count);

         var reported = new List<(string Caller, string Callee, int Line, int Column)>();
         foreach (var callee in searched)
         {
            foreach (var caller in await ReferenceSearch.FindCallersAsync(callee, solution, CT))
            {
               if (caller.CallingSymbol is IMethodSymbol constructor && IsPrimaryConstructor(constructor))
                  reported.AddRange(caller.Locations.Select(location => (CallerName(constructor), callee.ToDisplayString(), Line(location), Column(location))));
            }
         }

         Assert.Equivalent(PrimaryConstructorCalls.Select(call => (call.Caller, call.Callee, call.Line, call.Column)), reported, strict: true);

         var chain = Assert.Single(Type("Shapes.ChainPc").InstanceConstructors, IsPrimaryConstructor);
         Assert.Equivalent(
            new[] { ("ChainPc.ChainPc()", 50, 23), ("ChainPc.ChainPc(string)", 51, 34) },
            (await ReferenceSearch.FindCallersAsync(chain, solution, CT))
               .SelectMany(caller => caller.Locations.Select(location => (caller.CallingSymbol?.ToDisplayString().Replace("Shapes.", "") ?? "", Line(location), Column(location)))),
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// The tools look up each struct's primary constructor and GenericPc's at the new of an object creation, and Base(int)
   /// at the parenthesis of ClassPc's base arguments.
   /// </summary>
   [Fact]
   public async Task AnalyzeMethodAndFindCallers_PrimaryConstructors_ListTheCallsThatOutgoingCallsAndFindCallersAgreeOn()
   {
      using var workspace = new AdhocWorkspace();
      var (solution, projectId) = AddProject(workspace.CurrentSolution, "Shapes", "Shapes", [], [("Shapes.cs", PrimaryConstructorShapes)]);
      var document = (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).Documents.Single();
      var view = FakeWorkspace(solution, document);

      var analyzed = new List<(string Method, string Callee, int Line, int Column, OutgoingCallKind Kind)>();
      var types = new List<string>();
      foreach (var column in new[] { 11, 32, 59, 92, 127 })
      {
         var analysis = await new AnalyzeMethodTool(view, new SymbolLookupService(view))
            .AnalyzeMethodAsync(new LookupByPosition { FilePath = document.FilePath ?? "", Line = 57, Column = column }, IncludeCalls.Outgoing, cancellationToken: CT);
         Assert.Equal(".ctor", analysis.Data.MethodName);
         types.Add(analysis.Data.TypeName);
         analyzed.AddRange((analysis.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
            .Select(call => (analysis.Data.TypeName, $"{call.Symbol.ContainingType}.{call.Symbol.Name}", call.CallSite.Line, call.CallSite.Column, call.Kind)));
      }

      Assert.Equal(["Shapes.StructPc", "Shapes.RecordStructPc", "Shapes.GenericStructPc<int>", "Shapes.Outer<int>.InnerStruct", "Shapes.GenericPc<int>"], types);
      Assert.Equivalent(new[] { ("Shapes.GenericPc<int>", "Shapes.BaseG<T>..ctor", 25, 34, OutgoingCallKind.Explicit) }, analyzed, strict: true);

      var callers = await new FindCallersTool(view, new SymbolLookupService(view))
         .FindCallersAsync(new LookupByPosition { FilePath = document.FilePath ?? "", Line = 21, Column = 35 }, cancellationToken: CT);
      Assert.Equivalent(
         new[] { ("Shapes.ClassPc", 21, 31), ("Shapes.QualifiedPc", 39, 42), ("Shapes.AliasedPc", 40, 33), ("Shapes.PartialPc", 42, 41), ("Shapes.SplitPc", 45, 39), ("Shapes.ChainPc", 48, 31) },
         (callers.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers"))
            .Select(caller => (caller.CallingSymbol?.ContainingType ?? "", caller.Location.Line, caller.Location.Column)),
         strict: true);
      Assert.Equal(6, callers.Data.TotalCallers);
   }

   /// <summary>
   /// App derives from a class of Lib, and Linked compiles App's file a second time, so the base call has one site that
   /// two projects compile.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_PrimaryConstructorBaseCallInAReferencingProject_ListTheSiteOnce()
   {
      var lib = """
         namespace L;

         public class LibBase { public LibBase(int value) { } }
         """;
      var app = """
         namespace A;

         public class Derived(int y) : L.LibBase(y) { }
         """;
      using var workspace = new AdhocWorkspace();
      var (solution, libId) = AddProject(workspace.CurrentSolution, "Lib", "Lib", [], [("Lib.cs", lib)]);
      (solution, var appId) = AddProject(solution, "App", "App", [], [("App.cs", app)], [libId]);
      (solution, _) = AddProject(solution, "Linked", "Linked", [], [("App.cs", app)], [libId]);

      var libCompilation = await (solution.GetProject(libId)?.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The solution holds Lib"))
         ?? throw new InvalidOperationException("Lib compiles");
      var baseConstructor = Assert.Single(libCompilation.GetTypeByMetadataName("L.LibBase")?.InstanceConstructors ?? []);
      var reported = (await ReferenceSearch.FindCallersAsync(baseConstructor, solution, CT))
         .SelectMany(caller => caller.Locations.Select(location => (caller.CallingSymbol?.ToDisplayString() ?? "", Line(location), Column(location))));

      var appCompilation = await (solution.GetProject(appId)?.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The solution holds App"))
         ?? throw new InvalidOperationException("App compiles");
      var derived = Assert.Single(appCompilation.GetTypeByMetadataName("A.Derived")?.InstanceConstructors ?? []);
      var listed = (await OutgoingCalls.FindAsync(derived, solution, CT))
         .Select(call => (call.Callee.ToDisplayString(), Line(call.Location), Column(call.Location), call.Kind));

      Assert.Equal([("A.Derived.Derived(int)", 3, 33)], reported);
      Assert.Equal([("L.LibBase.LibBase(int)", 3, 33, OutgoingCallKind.Explicit)], listed);
   }

   /// <summary>
   /// A local function in a lambda of the base arguments converts its return value and calls H.Twice, in a primary
   /// constructor's base call and in an explicit constructor's base(...).
   /// </summary>
   [Fact]
   public async Task FindCallers_LocalFunctionInPrimaryConstructorBaseArguments_ListsItsCallsUnderTheLocalFunction()
   {
      var code = """
         namespace P;

         public struct Conv { public static implicit operator Conv(int value) => default; }
         public static class H { public static int Twice(int value) => value * 2; }
         public class Base { public Base(System.Func<Conv> make) { } }
         public class Primary(int y) : Base(() => { Conv Local() { H.Twice(y); return y; } return Local(); }) { }
         public class Explicit : Base { public Explicit(int y) : base(() => { Conv Local() { H.Twice(y); return y; } return Local(); }) { } }
         """;
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var solution = workspace.CurrentSolution;
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
         var conversion = Assert.Single(compilation.GetTypeByMetadataName("P.Conv")?.GetMembers("op_Implicit") ?? []);
         var twice = Assert.Single(compilation.GetTypeByMetadataName("P.H")?.GetMembers("Twice") ?? []);

         var reported = new List<(string Callee, string Caller, MethodKind Kind, int Line, int Column)>();
         foreach (var callee in new[] { conversion, twice })
         {
            foreach (var caller in await ReferenceSearch.FindCallersAsync(callee, solution, CT))
            {
               var method = Assert.IsAssignableFrom<IMethodSymbol>(caller.CallingSymbol);
               reported.AddRange(caller.Locations.Select(location => (callee.Name, method.Name, method.MethodKind, Line(location), Column(location))));
            }
         }

         Assert.Equivalent(
            new[]
            {
               ("op_Implicit", "Local", MethodKind.LocalFunction, 6, 78),
               ("op_Implicit", "Local", MethodKind.LocalFunction, 7, 104),
               ("Twice", "Local", MethodKind.LocalFunction, 6, 61),
               ("Twice", "Local", MethodKind.LocalFunction, 7, 87),
            },
            reported,
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   private static async Task<List<IMethodSymbol>> GetPrimaryConstructorsAsync(Project project)
   {
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
      Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
      return [.. compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type, CT)
         .OfType<INamedTypeSymbol>()
         .SelectMany(type => type.InstanceConstructors)
         .Where(IsPrimaryConstructor)];
   }

   private static bool IsPrimaryConstructor(IMethodSymbol constructor) =>
      constructor.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax(CT) is TypeDeclarationSyntax);

   private static string CallerName(IMethodSymbol constructor) => constructor.ContainingType.ToDisplayString().Replace("Shapes.", "");

   /// <summary>
   /// A call of ToString on object is listed under the ToString of 50 classes, more than analyze_method lists by default.
   /// </summary>
   [Fact]
   public async Task OutgoingCalls_MoreOverridesThanTheLimit_ListEveryCallOfTheMethodBeforeAnyEntryUnderAnOverride()
   {
      var code = """
public static class Uses
{
    public static int Run(object value)
    {
        value.ToString();
        using var resource = new Res();
        return Later();
    }

    public static int Later() => 0;
}
public sealed class Res : System.IDisposable { public void Dispose() { } }

""" + string.Concat(Enumerable.Range(0, 50).Select(index => $"public class Shown{index} {{ public override string ToString() => \"\"; }}\n"));
      using var workspace = new AdhocWorkspace();
      var (solution, projectId) = AddProject(workspace.CurrentSolution, "Overrides", "Overrides", [], [("Overrides.cs", code)]);
      var document = (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).Documents.Single();
      var view = FakeWorkspace(solution, document);
      var lookup = new LookupByPosition { FilePath = document.FilePath ?? "", Line = 3, Column = 23 };

      var analysis = await new AnalyzeMethodTool(view, new SymbolLookupService(view))
         .AnalyzeMethodAsync(lookup, IncludeCalls.Outgoing, cancellationToken: CT);
      var callees = await new GetOutgoingCallsTool(view, new SymbolLookupService(view))
         .GetOutgoingCallsAsync(lookup, maxResults: 4, cancellationToken: CT);

      var calls = analysis.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls");
      Assert.Equal(
         [(5, 15, OutgoingCallKind.Explicit), (6, 9, OutgoingCallKind.Using), (6, 34, OutgoingCallKind.Explicit), (7, 16, OutgoingCallKind.Explicit)],
         calls.Take(4).Select(c => (c.CallSite.Line, c.CallSite.Column, c.Kind)));
      Assert.Equal(
         Enumerable.Repeat<(int, int, OutgoingCallKind, string?)>((5, 15, OutgoingCallKind.Explicit, "object.ToString"), 46),
         calls.Skip(4).Select(c => (c.CallSite.Line, c.CallSite.Column, c.Kind, c.Through is { } through ? $"{through.ContainingType}.{through.Name}" : null)));
      Assert.Equal(54, analysis.Data.OutgoingCallCount);
      Assert.Equal(
         ["object.ToString", "Res.Dispose", "Res..ctor", "Uses.Later"],
         (callees.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls")).Select(c => $"{c.Symbol.ContainingType}.{c.Symbol.Name}"));
      Assert.Equal(54, callees.Data.OutgoingCallCount);
   }

   /// <summary>
   /// Base is declared in a project that the hiding classes and the calls reference. Without Over, no class overrides
   /// Base.M, and Roslyn's FindOverridesAsync then also returns the members that hide Base.M with new, and their
   /// overrides.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task OutgoingCallsAndFindCallers_MembersThatHideAVirtualMemberInAnotherProject_ListNoCallOfTheHiddenMember(bool withOverride)
   {
      var code = """
public class Hide : Base { public new virtual void M() { } }
public class Hide2 : Hide { public override void M() { } }
public abstract class HideAbs : Base { public new abstract void M(); }
public class HideAbs2 : HideAbs { public override void M() { } }
public static class Uses
{
    public static void Run(Base b, Hide h) { b.M(); h.M(); }
}

""" + (withOverride ? "public class Over : Base { public override void M() { } }\n" : "");
      using var workspace = new AdhocWorkspace();
      var (solution, library) = AddProject(workspace.CurrentSolution, "HidingLib", "HidingLib", [], [("HidingLib.cs", "public class Base { public virtual void M() { } }")]);
      (solution, var app) = AddProject(solution, "HidingApp", "HidingApp", [], [("HidingApp.cs", code)], [library]);
      var compilation = await (solution.GetProject(app) ?? throw new InvalidOperationException("The solution holds the project")).GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The project compiles");
      var run = Assert.Single(compilation.GetTypeByMetadataName("Uses")?.GetMembers("Run").OfType<IMethodSymbol>() ?? []);

      var calls = await OutgoingCalls.FindAsync(run, solution, CT);
      var reported = new List<(string Callee, int Line, int Column)>();
      foreach (var type in withOverride ? ["Base", "Hide", "Hide2", "HideAbs", "HideAbs2", "Over"] : new[] { "Base", "Hide", "Hide2", "HideAbs", "HideAbs2" })
      {
         var member = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers("M") ?? []);
         foreach (var caller in await ReferenceSearch.FindCallersAsync(member, solution, CT))
            reported.AddRange(caller.Locations.Select(location => (member.ToDisplayString(), Line(location), Column(location))));
      }

      (string Callee, int Line, int Column, OutgoingCallKind Kind)[] expected =
      [
         ("Base.M()", 7, 48, OutgoingCallKind.Explicit),
         ("Hide.M()", 7, 55, OutgoingCallKind.Explicit),
         .. withOverride ? [("Over.M()", 7, 48, OutgoingCallKind.Explicit)] : Array.Empty<(string, int, int, OutgoingCallKind)>(),
         ("Hide2.M()", 7, 55, OutgoingCallKind.Explicit),
      ];
      Assert.Equal(expected, calls.Select(call => (call.Callee.ToDisplayString(), Line(call.Location), Column(call.Location), call.Kind)));
      Assert.Equivalent(expected.Select(call => (call.Callee, call.Line, call.Column)), reported, strict: true);
   }

   /// <summary>
   /// The sites in the base-access and hidden-interface fixtures where find_callers lists each member, each as the
   /// calling member, the line and the column. A use through base counts only for the member it binds to. A call on a
   /// member that hides an implementation counts for neither the hidden member nor its interface member, unless an
   /// override of the hiding member implements the interface member again. A call of the interface member then also
   /// counts for the hiding member, as HiddenRelayPlug.Plug implements IHiddenPlug.Plug and overrides
   /// HiddenRelaySocket.Plug. BaseCallSpot.ToString also has the call of
   /// object.ToString in SiblingThroughMetadataCalls.cs, as it overrides object.ToString through ValueType.ToString.
   /// </summary>
   private static readonly Dictionary<string, (string Caller, int Line, int Column)[]> BaseAndHidingSites = new()
   {
      ["BaseCallAnimal.Move"] = [("BaseCallBird.Move", 22, 42), ("BaseCallUses.Run", 65, 81)],
      ["BaseCallBird.Move"] = [("BaseCallPenguin.Move", 45, 42), ("BaseCallUses.Run", 65, 81)],
      ["BaseCallPenguin.Move"] = [("BaseCallUses.Run", 65, 81)],
      ["BaseCallAnimal.Legs"] = [("BaseCallBird.Legs", 26, 19), ("BaseCallBird.Legs", 27, 19), ("BaseCallUses.Run", 65, 97)],
      ["BaseCallBird.Legs"] = [("BaseCallUses.Run", 65, 97)],
      ["BaseCallAnimal.this[]"] = [("BaseCallBird.this[]", 32, 18), ("BaseCallBird.this[]", 33, 18), ("BaseCallUses.Run", 65, 110)],
      ["BaseCallBird.this[]"] = [("BaseCallUses.Run", 65, 110)],
      ["BaseCallAnimal.Moved"] = [("BaseCallAnimal.Raise", 17, 27), ("BaseCallBird.Moved", 38, 19), ("BaseCallBird.Moved", 39, 22)],
      ["BaseCallSpot.ToString"] = [("SiblingThroughMetadataUses.Describe", 41, 68)],
      ["BaseCallNote.Tag"] = [("BaseCallLoudNote.Tag", 60, 41), ("BaseCallUses.Run", 65, 121)],
      ["BaseCallLoudNote.Tag"] = [("BaseCallUses.Run", 65, 121)],
      ["IHiddenPlug.Plug"] = [("HiddenUses.Run", 37, 12), ("HiddenUses.Run", 39, 13), ("HiddenRelayUses.Run", 59, 61)],
      ["HiddenSocket.Plug"] = [("HiddenUses.Run", 37, 12)],
      ["HiddenNewSocket.Plug"] = [("HiddenUses.Run", 38, 14)],
      ["HiddenInheritedBase.Plug"] = [("HiddenUses.Run", 37, 12), ("HiddenUses.Run", 39, 13)],
      ["HiddenRelaySocket.Plug"] = [("HiddenUses.Run", 37, 12), ("HiddenRelayUses.Run", 59, 61)],
      ["HiddenRelayPlug.Plug"] = [("HiddenUses.Run", 37, 12), ("HiddenRelayUses.Run", 59, 61)],
   };

   /// <summary>
   /// The sites that find_references lists for each member of <see cref="BaseAndHidingSites"/>, as a rename of the
   /// member changes them: base calls in the hierarchy, and calls of the interface member and its other implementations
   /// included. HiddenNewSocket.Plug relates to the other members only by hiding, so its call at (38, 14) counts only
   /// for itself, see ReferenceSearch.FindHidingOnlyMembersAsync.
   /// </summary>
   private static readonly Dictionary<string, (int Line, int Column)[]> ReferenceSites = new()
   {
      ["BaseCallAnimal.Move"] = [(22, 42), (45, 42), (65, 81)],
      ["BaseCallBird.Move"] = [(22, 42), (45, 42), (65, 81)],
      ["BaseCallPenguin.Move"] = [(22, 42), (45, 42), (65, 81)],
      ["BaseCallAnimal.Legs"] = [(26, 19), (27, 19), (65, 97)],
      ["BaseCallBird.Legs"] = [(26, 19), (27, 19), (65, 97)],
      ["BaseCallAnimal.this[]"] = [(32, 18), (33, 18), (65, 110)],
      ["BaseCallBird.this[]"] = [(32, 18), (33, 18), (65, 110)],
      ["BaseCallAnimal.Moved"] = [(17, 27), (38, 19), (39, 22)],
      ["BaseCallSpot.ToString"] = [(50, 46), (41, 68)],
      ["BaseCallNote.Tag"] = [(60, 41), (65, 121)],
      ["BaseCallLoudNote.Tag"] = [(60, 41), (65, 121)],
      ["IHiddenPlug.Plug"] = [(37, 12), (39, 13), (59, 61)],
      ["HiddenSocket.Plug"] = [(37, 12), (39, 13), (59, 61)],
      ["HiddenNewSocket.Plug"] = [(38, 14)],
      ["HiddenInheritedBase.Plug"] = [(37, 12), (39, 13), (59, 61)],
      ["HiddenRelaySocket.Plug"] = [(37, 12), (39, 13), (59, 61)],
      ["HiddenRelayPlug.Plug"] = [(37, 12), (39, 13), (59, 61)],
   };

   public static TheoryData<string> BaseAndHidingMembers => [.. BaseAndHidingSites.Keys];

   [Theory]
   [MemberData(nameof(BaseAndHidingMembers))]
   public async Task FindCallersAndFindReferences_UseThroughBaseOrOfAHidingMember_FindCallersListsOnlyTheSitesThatCanRunTheMember(string member)
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var compilation = await solution.Projects.First().GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var symbol = FindMember(compilation, member);

      var callers = await ReferenceSearch.FindCallersAsync(symbol, solution, CT);
      var references = await ReferenceSearch.FindReferencesAsync(symbol, solution, CT);

      Assert.Equivalent(
         BaseAndHidingSites[member],
         callers.SelectMany(caller => caller.Locations.Select(location => ($"{caller.CallingSymbol?.ContainingType.Name}.{caller.CallingSymbol?.Name}", Line(location), Column(location)))),
         strict: true);
      Assert.Equivalent(
         ReferenceSites[member],
         references.Select(reference => (Line(reference.Location), Column(reference.Location))),
         strict: true);
   }

   /// <summary>
   /// BaseCallPenguin.Move's base.Move() binds to BaseCallBird.Move, which overrides BaseCallAnimal.Move, so a rename of
   /// BaseCallAnimal.Move changes it.
   /// </summary>
   [Fact]
   public async Task AnalyzeChangeImpact_BaseCallBoundToAnOverride_IsImpacted()
   {
      var result = await new AnalyzeChangeImpactTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .AnalyzeChangeImpactAsync(new LookupByName { Name = "BaseCallAnimal.Move" }, ChangeType.Rename, "Walk", cancellationToken: CT);

      Assert.Equal(3, result.Data.ReferenceCount);
      Assert.Equivalent(
         new[] { ("BaseAccessCalls.cs", 22, 42), ("BaseAccessCalls.cs", 45, 42), ("BaseAccessCalls.cs", 65, 81) },
         (result.Data.ImpactedLocations ?? throw new InvalidOperationException("Compact verbosity lists locations")).Select(location => (Path.GetFileName(location.FilePath), location.Line, location.Column)),
         strict: true);
      Assert.True(result.Data.IsSafe);
   }

   /// <summary>
   /// Handle.Dispose and Lease.Dispose implement IDisposable.Dispose, as MemoryStream's Dispose does in metadata.
   /// Pool.Dispose overrides PoolBase.Dispose and implements IDisposable.Dispose, so PoolBase.Dispose keeps the explicit
   /// call of IDisposable.Dispose whatever its receiver, and the using of an IDisposable, which can be a Pool. The calls
   /// sit in an adhoc project, as each implementation of IDisposable.Dispose in the fixture project would list them.
   /// </summary>
   [Fact]
   public async Task FindReferences_SiblingThroughMetadataMember_KeepsTheCallsOfTheInterfaceMember()
   {
      var code = """
using System;
using System.IO;
public sealed class Handle : IDisposable
{
    public void Dispose() { }
}
public sealed class Lease : IDisposable
{
    public void Dispose() { }
}
public class PoolBase
{
    public virtual void Dispose() { }
}
public sealed class Pool : PoolBase, IDisposable
{
    public override void Dispose() { }
}
public static class U
{
    public static void Release(Handle handle, Lease lease, Pool pool, IDisposable resource)
    {
        handle.Dispose();
        lease.Dispose();
        pool.Dispose();
        new MemoryStream().Dispose();
        ((IDisposable)handle).Dispose();
        using (resource) { }
    }
}
""";
      using var workspace = new AdhocWorkspace();
      var (solution, projectId) = AddProject(workspace.CurrentSolution, "Siblings", "Siblings", [], [("Siblings.cs", code)]);
      var compilation = await (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The project compiles");
      var uses = new List<(string Member, int Line, int Column)>();
      foreach (var type in new[] { "Handle", "PoolBase" })
      {
         var member = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers("Dispose") ?? []);
         uses.AddRange((await ReferenceSearch.FindReferencesAsync(member, solution, CT))
            .Select(reference => (type, Line(reference.Location), Column(reference.Location))));
      }

      Assert.Equivalent(
         new[] { ("Handle", 23, 16), ("Handle", 27, 31), ("Handle", 28, 9), ("PoolBase", 25, 14), ("PoolBase", 27, 31), ("PoolBase", 28, 9) },
         uses,
         strict: true);
   }

   /// <summary>
   /// Pool.Dispose overrides PoolBase.Dispose and implements IDisposable.Dispose. So find_callers on PoolBase.Dispose
   /// lists the using of an IDisposable and the explicit call of IDisposable.Dispose, through the member that Pool.Dispose
   /// shares. A rename of either Dispose changes both, so find_references lists them.
   /// </summary>
   [Theory]
   [InlineData("PoolBase")]
   [InlineData("Pool")]
   public async Task FindReferencesAndFindCallers_UsingThroughTheInterfaceThatAnOverrideImplements_ReachesEachMemberOfTheOverride(string type)
   {
      using var workspace = new AdhocWorkspace();
      var solution = AddInterfaceOfAnOverride(workspace.CurrentSolution, out _);
      await AssertNoErrorsAsync(solution);
      var member = await GetMemberAsync(solution, solution.Projects.Single().Id, type, "Dispose");

      var references = await FindReferenceSitesAsync(member, solution);
      var callers = await FindCallerSitesAsync(member, solution);

      Assert.Equivalent(new[] { "9:14", "10:9", "12:33" }, references.Select(site => $"{site.Line}:{site.Column}"), strict: true);
      Assert.Equivalent(new[] { "9:14", "10:9", "12:33" }, callers.Select(site => $"{site.Line}:{site.Column}"), strict: true);
   }

   /// <summary>
   /// The sites of <see cref="FindReferencesAndFindCallers_UsingThroughTheInterfaceThatAnOverrideImplements_ReachesEachMemberOfTheOverride"/>
   /// for PoolBase.Dispose, through the tools that list them.
   /// </summary>
   [Fact]
   public async Task Tools_UsingThroughTheInterfaceThatAnOverrideImplements_ListTheUsingUnderTheBaseMember()
   {
      using var workspace = new AdhocWorkspace();
      var solution = AddInterfaceOfAnOverride(workspace.CurrentSolution, out var document);
      var view = FakeWorkspace(solution, document);
      var lookup = new LookupByName { Name = "PoolBase.Dispose" };

      var references = await new FindReferencesTool(view, new SymbolLookupService(view)).FindReferencesAsync(lookup, cancellationToken: CT);
      var callers = await new FindCallersTool(view, new SymbolLookupService(view)).FindCallersAsync(lookup, cancellationToken: CT);
      var impact = await new AnalyzeChangeImpactTool(view, new SymbolLookupService(view)).AnalyzeChangeImpactAsync(lookup, ChangeType.Rename, "Release", cancellationToken: CT);
      var analysis = await new AnalyzeMethodTool(view, new SymbolLookupService(view)).AnalyzeMethodAsync(lookup, cancellationToken: CT);

      string[] referenceSites = ["9:14", "10:9", "12:33"];
      Assert.Equivalent(referenceSites, (references.Data.References ?? throw new InvalidOperationException("Compact verbosity lists references")).Select(site => $"{site.Line}:{site.Column}"), strict: true);
      Assert.Equal(3, references.Data.TotalReferences);
      Assert.Equal(
         ["Release@9:14 through Pool.Dispose", "Release@10:9 through System.IDisposable.Dispose", "Release@12:33 through System.IDisposable.Dispose"],
         (callers.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers"))
            .Select(caller => $"{caller.CallingSymbol?.Name}@{caller.Location.Line}:{caller.Location.Column}{(caller.Through is { } through ? $" through {through.ContainingType}.{through.Name}" : "")}"));
      Assert.Equal(3, callers.Data.TotalCallers);
      Assert.Equivalent(referenceSites, (impact.Data.ImpactedLocations ?? throw new InvalidOperationException("Compact verbosity lists locations")).Select(site => $"{site.Line}:{site.Column}"), strict: true);
      Assert.Equal(3, impact.Data.ReferenceCount);
      Assert.Equivalent(referenceSites, (analysis.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers")).Select(site => $"{site.Line}:{site.Column}"), strict: true);
      Assert.Equal(3, analysis.Data.CallerCount);
   }

   /// <summary>
   /// The using of an IDisposable and the explicit call of IDisposable.Dispose bind to IDisposable.Dispose, which
   /// Pool.Dispose implements beside overriding PoolBase.Dispose. So they are listed under PoolBase.Dispose too, as
   /// find_callers on PoolBase.Dispose lists them.
   /// </summary>
   [Fact]
   public async Task OutgoingCalls_UsingThroughTheInterfaceThatAnOverrideImplements_ListTheBaseMemberThroughTheInterface()
   {
      using var workspace = new AdhocWorkspace();
      var solution = AddInterfaceOfAnOverride(workspace.CurrentSolution, out var document);
      var view = FakeWorkspace(solution, document);
      var lookup = new LookupByName { Name = "U.Release" };
      var method = (await new SymbolLookupService(view).FindSingleAsync<IMethodSymbol>(lookup, LookupFilters.CallableMethod, CT)).Symbol;

      var calls = await OutgoingCalls.FindAsync(method, solution, CT);
      var callees = await new GetOutgoingCallsTool(view, new SymbolLookupService(view)).GetOutgoingCallsAsync(lookup, cancellationToken: CT);
      var analysis = await new AnalyzeMethodTool(view, new SymbolLookupService(view)).AnalyzeMethodAsync(lookup, IncludeCalls.Outgoing, cancellationToken: CT);

      const string Interface = "System.IDisposable.Dispose";
      (string Callee, int Line, int Column, OutgoingCallKind Kind, string? Through)[] expected =
      [
         ("Pool.Dispose", 9, 14, OutgoingCallKind.Explicit, null),
         ("PoolBase.Dispose", 9, 14, OutgoingCallKind.Explicit, "Pool.Dispose"),
         (Interface, 10, 9, OutgoingCallKind.Using, null),
         ("Handle.Dispose", 11, 9, OutgoingCallKind.Using, null),
         (Interface, 12, 33, OutgoingCallKind.Explicit, null),
         ("Handle.Dispose", 10, 9, OutgoingCallKind.Using, Interface),
         ("Pool.Dispose", 10, 9, OutgoingCallKind.Using, Interface),
         ("PoolBase.Dispose", 10, 9, OutgoingCallKind.Using, Interface),
         ("Handle.Dispose", 12, 33, OutgoingCallKind.Explicit, Interface),
         ("Pool.Dispose", 12, 33, OutgoingCallKind.Explicit, Interface),
         ("PoolBase.Dispose", 12, 33, OutgoingCallKind.Explicit, Interface),
      ];
      Assert.Equal(expected, calls.Select(call => (Name(call.Callee), Line(call.Location), Column(call.Location), call.Kind, call.Through is { } through ? Name(through) : null)));
      Assert.Equal(
         [
            ("Pool.Dispose", Kinds(OutgoingCallKind.Explicit), null),
            ("PoolBase.Dispose", Kinds(OutgoingCallKind.Explicit), "Pool.Dispose"),
            (Interface, Kinds(OutgoingCallKind.Explicit, OutgoingCallKind.Using), null),
            ("Handle.Dispose", Kinds(OutgoingCallKind.Using), null),
            ("Handle.Dispose", Kinds(OutgoingCallKind.Explicit, OutgoingCallKind.Using), Interface),
            ("Pool.Dispose", Kinds(OutgoingCallKind.Explicit, OutgoingCallKind.Using), Interface),
            ("PoolBase.Dispose", Kinds(OutgoingCallKind.Explicit, OutgoingCallKind.Using), Interface),
         ],
         CalleesWithThrough(callees));
      Assert.Equal(7, callees.Data.OutgoingCallCount);
      Assert.Equal(
         expected,
         (analysis.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
            .Select(call => (Describe(call.Symbol), call.CallSite.Line, call.CallSite.Column, call.Kind, call.Through is { } through ? Describe(through) : null)));
      Assert.Equal(11, analysis.Data.OutgoingCallCount);
      await AssertEachCallListedByFindCallersAsync(solution, method, calls);
   }

   /// <summary>
   /// Pool.Dispose overrides PoolBase.Dispose and implements IDisposable.Dispose, so a call of PoolBase.Dispose can run an
   /// implementation of IDisposable.Dispose.
   /// </summary>
   [Fact]
   public async Task FindCallersAndOutgoingCalls_OverrideImplementsTheInterface_InterfaceMemberListsTheCallOfTheBaseVirtual()
   {
      var code = """
using System;
public class PoolBase { public virtual void Dispose() { } }
public sealed class Pool : PoolBase, IDisposable { public override void Dispose() { } }
public static class U
{
    public static void Release(PoolBase poolBase) => poolBase.Dispose();
}
""";
      using var workspace = new AdhocWorkspace();
      var (solution, projectId) = AddProject(workspace.CurrentSolution, "Pools", "Pools", [], [("Pools.cs", code)]);
      await AssertNoErrorsAsync(solution);
      var document = (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).Documents.Single();
      var compilation = await (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The project compiles");
      var interfaceDispose = Assert.Single(compilation.GetSpecialType(SpecialType.System_IDisposable).GetMembers("Dispose"));
      var view = FakeWorkspace(solution, document);
      var releaseLookup = new LookupByName { Name = "U.Release" };
      var release = (await new SymbolLookupService(view).FindSingleAsync<IMethodSymbol>(releaseLookup, LookupFilters.CallableMethod, CT)).Symbol;

      var callerSites = (await ReferenceSearch.FindCallersAsync(interfaceDispose, solution, CT))
         .SelectMany(caller => caller.Sites.Select(site => (caller.CallingSymbol?.Name, Line(site.Location), Column(site.Location), site.Through is { } through ? Name(through) : null)));
      var callers = await new FindCallersTool(view, new SymbolLookupService(view))
         .FindCallersAsync(new LookupByName { Name = "System.IDisposable.Dispose" }, cancellationToken: CT);
      var calls = await OutgoingCalls.FindAsync(release, solution, CT);
      var callees = await new GetOutgoingCallsTool(view, new SymbolLookupService(view)).GetOutgoingCallsAsync(releaseLookup, cancellationToken: CT);

      Assert.Equivalent(new (string?, int, int, string?)[] { ("Release", 6, 63, "PoolBase.Dispose") }, callerSites, strict: true);
      Assert.Equal(
         ["Release@6:63 through PoolBase.Dispose"],
         (callers.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers"))
            .Select(caller => $"{caller.CallingSymbol?.Name}@{caller.Location.Line}:{caller.Location.Column}{(caller.Through is { } through ? $" through {through.ContainingType}.{through.Name}" : "")}"));
      Assert.Equal(1, callers.Data.TotalCallers);
      // Beyond the bound member, get_outgoing_calls lists only members declared in the solution.
      Assert.Equal(
         [
            ("PoolBase.Dispose", 6, 63, OutgoingCallKind.Explicit, null),
            ("Pool.Dispose", 6, 63, OutgoingCallKind.Explicit, "PoolBase.Dispose"),
         ],
         calls.Select(call => (Name(call.Callee), Line(call.Location), Column(call.Location), call.Kind, call.Through is { } through ? Name(through) : null)));
      Assert.Equal(
         [
            ("PoolBase.Dispose", Kinds(OutgoingCallKind.Explicit), null),
            ("Pool.Dispose", Kinds(OutgoingCallKind.Explicit), "PoolBase.Dispose"),
         ],
         CalleesWithThrough(callees));
      Assert.Equal(2, callees.Data.OutgoingCallCount);
      await AssertEachCallListedByFindCallersAsync(solution, release, calls);
   }

   /// <summary>
   /// Leaf's members override Root's and implement the interfaces, so find_callers on each of Root's members and accessors
   /// lists the uses through the interface members, and on IClose.Close the call through Root.Close. The call through
   /// base in Leaf.Close runs only Root.Close, so IClose.Close does not list it.
   /// </summary>
   [Fact]
   public async Task FindCallersAndOutgoingCalls_MembersThatAnOverrideShares_ListEachUseThroughTheSharedMember()
   {
      var code = """
using System;
public interface ICount { int Count { get; set; } }
public interface IChanged { event EventHandler Changed; }
public interface IGrid { int this[int i] { get; } }
public interface IClose { void Close(); }
public class Root
{
    public virtual int Count { get; set; }
    public virtual event EventHandler? Changed;
    public virtual int this[int i] => i;
    public virtual void Close() { }
}
public sealed class Leaf : Root, ICount, IChanged, IGrid, IClose
{
    public override int Count { get; set; }
    public override event EventHandler? Changed;
    public override int this[int i] => i;
    public override void Close() { base.Close(); }
}
public static class Uses
{
    public static void Run(ICount count, IChanged changed, IGrid? grid, IClose close, Root root, EventHandler handler)
    {
        var read = count.Count;
        count.Count = 2;
        changed.Changed += handler;
        changed.Changed -= handler;
        var item = grid?[0];
        close.Close();
        root.Close();
    }
}
""";
      using var workspace = new AdhocWorkspace();
      var (solution, projectId) = AddProject(workspace.CurrentSolution, "Shared", "Shared", [], [("Shared.cs", code)]);
      await AssertNoErrorsAsync(solution);
      var compilation = await (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The project compiles");
      var root = compilation.GetTypeByMetadataName("Root") ?? throw new InvalidOperationException("The project declares Root");
      var count = Assert.Single(root.GetMembers("Count").OfType<IPropertySymbol>());
      var changed = Assert.Single(root.GetMembers("Changed").OfType<IEventSymbol>());
      var indexer = Assert.Single(root.GetMembers().OfType<IPropertySymbol>(), property => property.IsIndexer);
      var close = Assert.Single(root.GetMembers("Close"));
      var interfaceClose = Assert.Single(compilation.GetTypeByMetadataName("IClose")?.GetMembers("Close") ?? []);
      var searched = new (string Name, ISymbol Member)[]
      {
         ("Root.Count", count),
         ("Root.Count.get", count.GetMethod ?? throw new InvalidOperationException("Count has a getter")),
         ("Root.Count.set", count.SetMethod ?? throw new InvalidOperationException("Count has a setter")),
         ("Root.Changed.add", changed.AddMethod ?? throw new InvalidOperationException("Changed has an add accessor")),
         ("Root.Changed.remove", changed.RemoveMethod ?? throw new InvalidOperationException("Changed has a remove accessor")),
         ("Root.this[].get", indexer.GetMethod ?? throw new InvalidOperationException("The indexer has a getter")),
         ("Root.Close", close),
         ("IClose.Close", interfaceClose),
      };
      var callers = new List<(string Searched, string? Caller, int Line, int Column, string? Through)>();
      foreach (var (name, member) in searched)
      {
         callers.AddRange((await ReferenceSearch.FindCallersAsync(member, solution, CT))
            .SelectMany(caller => caller.Sites.Select(site => (name, caller.CallingSymbol?.Name, Line(site.Location), Column(site.Location), site.Through is { } through ? Name(through) : null))));
      }

      var run = Assert.Single(compilation.GetTypeByMetadataName("Uses")?.GetMembers("Run").OfType<IMethodSymbol>() ?? []);
      var calls = await OutgoingCalls.FindAsync(run, solution, CT);

      Assert.Equivalent(
         new (string, string?, int, int, string?)[]
         {
            ("Root.Count", "Run", 24, 26, "ICount.Count"),
            ("Root.Count", "Run", 25, 15, "ICount.Count"),
            ("Root.Count.get", "Run", 24, 26, "ICount.Count.get"),
            ("Root.Count.set", "Run", 25, 15, "ICount.Count.set"),
            ("Root.Changed.add", "Run", 26, 17, "IChanged.Changed.add"),
            ("Root.Changed.remove", "Run", 27, 17, "IChanged.Changed.remove"),
            ("Root.this[].get", "Run", 28, 25, "IGrid.this[int].get"),
            ("Root.Close", "Close", 18, 41, null),
            ("Root.Close", "Run", 29, 15, "IClose.Close"),
            ("Root.Close", "Run", 30, 14, null),
            ("IClose.Close", "Run", 29, 15, null),
            ("IClose.Close", "Run", 30, 14, "Root.Close"),
         },
         callers,
         strict: true);
      Assert.Equal(
         [
            ("ICount.Count", 24, 26, OutgoingCallKind.Explicit, null),
            ("ICount.Count", 25, 15, OutgoingCallKind.Explicit, null),
            ("IChanged.Changed", 26, 17, OutgoingCallKind.Explicit, null),
            ("IChanged.Changed", 27, 17, OutgoingCallKind.Explicit, null),
            ("IGrid.this[int]", 28, 25, OutgoingCallKind.Explicit, null),
            ("IClose.Close", 29, 15, OutgoingCallKind.Explicit, null),
            ("Root.Close", 30, 14, OutgoingCallKind.Explicit, null),
            ("Leaf.Count", 24, 26, OutgoingCallKind.Explicit, "ICount.Count"),
            ("Root.Count", 24, 26, OutgoingCallKind.Explicit, "ICount.Count"),
            ("Leaf.Count", 25, 15, OutgoingCallKind.Explicit, "ICount.Count"),
            ("Root.Count", 25, 15, OutgoingCallKind.Explicit, "ICount.Count"),
            ("Leaf.Changed", 26, 17, OutgoingCallKind.Explicit, "IChanged.Changed"),
            ("Root.Changed", 26, 17, OutgoingCallKind.Explicit, "IChanged.Changed"),
            ("Leaf.Changed", 27, 17, OutgoingCallKind.Explicit, "IChanged.Changed"),
            ("Root.Changed", 27, 17, OutgoingCallKind.Explicit, "IChanged.Changed"),
            ("Leaf.this[int]", 28, 25, OutgoingCallKind.Explicit, "IGrid.this[int]"),
            ("Root.this[int]", 28, 25, OutgoingCallKind.Explicit, "IGrid.this[int]"),
            ("Leaf.Close", 29, 15, OutgoingCallKind.Explicit, "IClose.Close"),
            ("Root.Close", 29, 15, OutgoingCallKind.Explicit, "IClose.Close"),
            ("IClose.Close", 30, 14, OutgoingCallKind.Explicit, "Root.Close"),
            ("Leaf.Close", 30, 14, OutgoingCallKind.Explicit, "Root.Close"),
         ],
         calls.Select(call => (Name(call.Callee), Line(call.Location), Column(call.Location), call.Kind, call.Through is { } through ? Name(through) : null)));
      await AssertEachCallListedByFindCallersAsync(solution, run, calls);
   }

   /// <summary>
   /// Each loop, spread and using disposes a value of a class, so the compiler's Dispose or DisposeAsync call runs that
   /// class's implementation, and the Re types derived from it re-implement the interface member. AsyncCursor implements
   /// DisposeAsync explicitly, so await foreach calls it through IAsyncDisposable. The written call
   /// <c>res.Dispose()</c> runs Res.Dispose alone.
   /// </summary>
   [Fact]
   public async Task FindCallersAndOutgoingCalls_InsertedDisposeOnATypeThatADerivedTypeReimplements_ListTheReimplementation()
   {
      var code = """
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
public class Res : IDisposable { public void Dispose() { } }
public sealed class ReRes : Res, IDisposable { void IDisposable.Dispose() { } }
public class Cursor : IEnumerator<int>
{
    public int Current => 0;
    object IEnumerator.Current => Current;
    public bool MoveNext() => false;
    public void Reset() { }
    public void Dispose() { }
}
public sealed class ReCursor : Cursor, IDisposable { void IDisposable.Dispose() { } }
public sealed class Items { public Cursor GetEnumerator() => new ReCursor(); }
public class AsyncCursor : IAsyncEnumerator<int>
{
    public int Current => 0;
    public ValueTask<bool> MoveNextAsync() => default;
    ValueTask IAsyncDisposable.DisposeAsync() => default;
}
public sealed class ReAsyncCursor : AsyncCursor, IAsyncDisposable { ValueTask IAsyncDisposable.DisposeAsync() => default; }
public sealed class AsyncItems { public AsyncCursor GetAsyncEnumerator() => new ReAsyncCursor(); }
public static class Uses
{
    public static async Task Run(Res res, Items items, AsyncItems asyncItems)
    {
        using (res) { }
        foreach (var item in items) { }
        await foreach (var item in asyncItems) { }
        int[] all = [.. items];
        res.Dispose();
    }
}
""";
      using var workspace = new AdhocWorkspace();
      var (solution, projectId) = AddProject(workspace.CurrentSolution, "Reimplemented", "Reimplemented", [], [("Reimplemented.cs", code)]);
      await AssertNoErrorsAsync(solution);
      var compilation = await (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The project compiles");
      var searched = new (string Type, string Member)[]
      {
         ("Res", "Dispose"),
         ("ReRes", "System.IDisposable.Dispose"),
         ("Cursor", "Dispose"),
         ("ReCursor", "System.IDisposable.Dispose"),
         ("AsyncCursor", "System.IAsyncDisposable.DisposeAsync"),
         ("ReAsyncCursor", "System.IAsyncDisposable.DisposeAsync"),
      };
      var callers = new List<(string Searched, string? Caller, int Line, int Column, string? Through)>();
      foreach (var (type, name) in searched)
      {
         var member = await GetMemberAsync(solution, projectId, type, name);
         callers.AddRange((await ReferenceSearch.FindCallersAsync(member, solution, CT))
            .SelectMany(caller => caller.Sites.Select(site => (type, caller.CallingSymbol?.Name, Line(site.Location), Column(site.Location), site.Through is { } through ? Name(through) : null))));
      }

      var run = Assert.Single(compilation.GetTypeByMetadataName("Uses")?.GetMembers("Run").OfType<IMethodSymbol>() ?? []);
      var calls = await OutgoingCalls.FindAsync(run, solution, CT);

      const string Dispose = "System.IDisposable.Dispose";
      const string DisposeAsync = "System.IAsyncDisposable.DisposeAsync";
      Assert.Equivalent(
         new (string, string?, int, int, string?)[]
         {
            ("Res", "Run", 29, 9, null),
            ("Res", "Run", 33, 13, null),
            ("ReRes", "Run", 29, 9, Dispose),
            ("Cursor", "Run", 30, 9, null),
            ("Cursor", "Run", 32, 22, null),
            ("ReCursor", "Run", 30, 9, Dispose),
            ("ReCursor", "Run", 32, 22, Dispose),
            ("AsyncCursor", "Run", 31, 9, null),
            ("ReAsyncCursor", "Run", 31, 9, DisposeAsync),
         },
         callers,
         strict: true);
      Assert.Equal(
         [
            ("Res.Dispose", 29, 9, OutgoingCallKind.Using, null),
            ("Cursor.Dispose", 30, 9, OutgoingCallKind.ForEach, null),
            ("AsyncCursor.System.IAsyncDisposable.DisposeAsync", 31, 9, OutgoingCallKind.ForEach, null),
            ("Cursor.Dispose", 32, 22, OutgoingCallKind.Spread, null),
            ("Res.Dispose", 33, 13, OutgoingCallKind.Explicit, null),
            ("ReRes.System.IDisposable.Dispose", 29, 9, OutgoingCallKind.Using, Dispose),
            ("ReCursor.System.IDisposable.Dispose", 30, 9, OutgoingCallKind.ForEach, Dispose),
            ("ReAsyncCursor.System.IAsyncDisposable.DisposeAsync", 31, 9, OutgoingCallKind.ForEach, DisposeAsync),
            ("ReCursor.System.IDisposable.Dispose", 32, 22, OutgoingCallKind.Spread, Dispose),
         ],
         calls
            .Where(call => call.Callee.Name.Contains("Dispose", StringComparison.Ordinal))
            .Select(call => (Name(call.Callee), Line(call.Location), Column(call.Location), call.Kind, call.Through is { } through ? Name(through) : null)));
      await AssertEachCallListedByFindCallersAsync(solution, run, calls);
   }

   /// <summary>
   /// The using disposes an R3, so the compiler's Dispose call runs R3.Dispose, and R3Re re-implements IDisposable.Dispose
   /// with a virtual Dispose. Disposing an R3ReSub or an R3ReSubSub through IDisposable runs the override. The call binds
   /// to R3.Dispose, so find_references lists it there alone.
   /// </summary>
   [Fact]
   public async Task FindCallersAndOutgoingCalls_OverrideOfAReimplementation_ListTheInsertedDisposeThroughTheInterface()
   {
      using var workspace = new AdhocWorkspace();
      var solution = AddOverrideOfAReimplementation(workspace.CurrentSolution, out var document);
      await AssertNoErrorsAsync(solution);
      var callers = new List<(string Searched, string? Caller, int Line, int Column, string? Through)>();
      var references = new List<(string Searched, int Line, int Column)>();
      foreach (var type in new[] { "R3", "R3Re", "R3ReSub", "R3ReSubSub" })
      {
         var member = await GetMemberAsync(solution, document.Project.Id, type, "Dispose");
         references.AddRange((await FindReferenceSitesAsync(member, solution)).Select(site => (type, site.Line, site.Column)));
         callers.AddRange((await ReferenceSearch.FindCallersAsync(member, solution, CT))
            .SelectMany(caller => caller.Sites.Select(site => (type, caller.CallingSymbol?.Name, Line(site.Location), Column(site.Location), site.Through is { } through ? Name(through) : null))));
      }

      var use = (IMethodSymbol)await GetMemberAsync(solution, document.Project.Id, "U", "Use");
      var calls = await OutgoingCalls.FindAsync(use, solution, CT);

      const string Dispose = "System.IDisposable.Dispose";
      Assert.Equivalent(
         new (string, string?, int, int, string?)[]
         {
            ("R3", "Use", 10, 9, null),
            ("R3Re", "Use", 10, 9, Dispose),
            ("R3ReSub", "Use", 10, 9, Dispose),
            ("R3ReSubSub", "Use", 10, 9, Dispose),
         },
         callers,
         strict: true);
      Assert.Equivalent(new[] { ("R3", 10, 9) }, references, strict: true);
      Assert.Equal(
         [
            ("R3.Dispose", 10, 9, OutgoingCallKind.Using, null),
            ("R3Re.Dispose", 10, 9, OutgoingCallKind.Using, Dispose),
            ("R3ReSub.Dispose", 10, 9, OutgoingCallKind.Using, Dispose),
            ("R3ReSubSub.Dispose", 10, 9, OutgoingCallKind.Using, Dispose),
         ],
         calls.Select(call => (Name(call.Callee), Line(call.Location), Column(call.Location), call.Kind, call.Through is { } through ? Name(through) : null)));
      await AssertEachCallListedByFindCallersAsync(solution, use, calls);
   }

   /// <summary>
   /// The sites of <see cref="FindCallersAndOutgoingCalls_OverrideOfAReimplementation_ListTheInsertedDisposeThroughTheInterface"/>
   /// through the tools that list them. analyze_method's callers come from find_references, which lists the using under
   /// R3.Dispose alone. R3ReSub.Dispose and R3ReSubSub.Dispose are overrides, which find_unused_code never reports.
   /// </summary>
   [Fact]
   public async Task Tools_OverrideOfAReimplementation_ListTheInsertedDisposeThroughTheInterface()
   {
      using var workspace = new AdhocWorkspace();
      var solution = AddOverrideOfAReimplementation(workspace.CurrentSolution, out var document);
      var view = FakeWorkspace(solution, document);
      var subLookup = new LookupByName { Name = "R3ReSub.Dispose" };
      var useLookup = new LookupByName { Name = "U.Use" };

      var callers = await new FindCallersTool(view, new SymbolLookupService(view)).FindCallersAsync(subLookup, cancellationToken: CT);
      var incoming = await new AnalyzeMethodTool(view, new SymbolLookupService(view)).AnalyzeMethodAsync(subLookup, IncludeCalls.Incoming, cancellationToken: CT);
      var callees = await new GetOutgoingCallsTool(view, new SymbolLookupService(view)).GetOutgoingCallsAsync(useLookup, cancellationToken: CT);
      var outgoing = await new AnalyzeMethodTool(view, new SymbolLookupService(view)).AnalyzeMethodAsync(useLookup, IncludeCalls.Outgoing, cancellationToken: CT);
      var unused = await new FindUnusedCodeTool(view).FindUnusedCodeAsync(includeInternal: true, symbolKindFilter: SymbolKindFilter.Method, cancellationToken: CT);

      const string Dispose = "System.IDisposable.Dispose";
      Assert.Equal(
         ["Use@10:9 through System.IDisposable.Dispose"],
         (callers.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers"))
            .Select(caller => $"{caller.CallingSymbol?.Name}@{caller.Location.Line}:{caller.Location.Column}{(caller.Through is { } through ? $" through {through.ContainingType}.{through.Name}" : "")}"));
      Assert.Equal(1, callers.Data.TotalCallers);
      Assert.Empty(incoming.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers"));
      Assert.Equal(0, incoming.Data.CallerCount);
      Assert.Equal(
         [
            ("R3.Dispose", Kinds(OutgoingCallKind.Using), null),
            ("R3Re.Dispose", Kinds(OutgoingCallKind.Using), Dispose),
            ("R3ReSub.Dispose", Kinds(OutgoingCallKind.Using), Dispose),
            ("R3ReSubSub.Dispose", Kinds(OutgoingCallKind.Using), Dispose),
         ],
         CalleesWithThrough(callees));
      Assert.Equal(4, callees.Data.OutgoingCallCount);
      Assert.Equal(
         [
            ("R3.Dispose", 10, 9, OutgoingCallKind.Using, null),
            ("R3Re.Dispose", 10, 9, OutgoingCallKind.Using, Dispose),
            ("R3ReSub.Dispose", 10, 9, OutgoingCallKind.Using, Dispose),
            ("R3ReSubSub.Dispose", 10, 9, OutgoingCallKind.Using, Dispose),
         ],
         (outgoing.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
            .Select(call => (Describe(call.Symbol), call.CallSite.Line, call.CallSite.Column, call.Kind, call.Through is { } through ? Describe(through) : null)));
      Assert.Equal(4, outgoing.Data.OutgoingCallCount);
      Assert.Equal(["U.Use"], unused.Data.UnusedSymbols.Select(symbol => $"{symbol.ContainingType}.{symbol.Name}"));
   }

   /// <summary>
   /// Asserts that find_callers on each callee of <paramref name="calls"/> lists the call's site under
   /// <paramref name="method"/> with the same through.
   /// </summary>
   private static async Task AssertEachCallListedByFindCallersAsync(Solution solution, IMethodSymbol method, IEnumerable<OutgoingCall> calls)
   {
      foreach (var call in calls)
      {
         var callers = await ReferenceSearch.FindCallersAsync(call.Callee, solution, CT);
         Assert.True(
            callers.Any(caller => IsDeclaredIn(caller.CallingSymbol, method)
               && caller.Sites.Any(site => IsAt(site.Location, call.Location) && site.Through?.ToDisplayString() == call.Through?.ToDisplayString())),
            $"find_callers on {call.Callee.ToDisplayString()} does not list {method.Name} at {Line(call.Location)}:{Column(call.Location)} through {call.Through?.ToDisplayString()}");
      }
   }

   /// <summary>
   /// Returns the solution with one project in which R3Re re-implements IDisposable.Dispose with a virtual Dispose that
   /// R3ReSub and R3ReSubSub override, and U.Use disposes an R3 with a using.
   /// </summary>
   private static Solution AddOverrideOfAReimplementation(Solution solution, out Document document)
   {
      var code = """
using System;
public class R3 : IDisposable { public void Dispose() { } }
public class R3Re : R3, IDisposable { public new virtual void Dispose() { } }
public class R3ReSub : R3Re { public override void Dispose() { } }
public class R3ReSubSub : R3ReSub { public override void Dispose() { } }
public static class U
{
    public static void Use(R3 r)
    {
        using (r) { }
    }
}
""";
      (solution, var projectId) = AddProject(solution, "Reimplemented", "Reimplemented", [], [("Reimplemented.cs", code)]);
      document = (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).Documents.Single();
      return solution;
   }

   /// <summary>
   /// Returns the solution with one project in which Pool.Dispose overrides PoolBase.Dispose and implements
   /// IDisposable.Dispose, and U.Release calls Dispose directly, through a using of an IDisposable and of a Handle, and
   /// through IDisposable.
   /// </summary>
   private static Solution AddInterfaceOfAnOverride(Solution solution, out Document document)
   {
      var code = """
using System;
public sealed class Handle : IDisposable { public void Dispose() { } }
public class PoolBase { public virtual void Dispose() { } }
public sealed class Pool : PoolBase, IDisposable { public override void Dispose() { } }
public static class U
{
    public static void Release(Pool pool, IDisposable resource, Handle handle)
    {
        pool.Dispose();
        using (resource) { }
        using (handle) { }
        ((IDisposable)resource).Dispose();
    }
}
""";
      (solution, var projectId) = AddProject(solution, "Pools", "Pools", [], [("Pools.cs", code)]);
      document = (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).Documents.Single();
      return solution;
   }

   /// <summary>
   /// Each source interface member is implemented by a member from metadata through a source class that derives from
   /// the metadata class: List&lt;T&gt;.Clear, Queue&lt;T&gt;.Clear for a generic interface, Dictionary&lt;TKey, TValue&gt;.Count and
   /// Progress&lt;T&gt;.ProgressChanged. HashSet&lt;T&gt;.Clear and Queue&lt;T&gt;.Count link only through members from
   /// metadata that List&lt;T&gt;.Clear and Dictionary&lt;TKey, TValue&gt;.Count implement.
   /// </summary>
   [Fact]
   public async Task FindReferencesAndFindCallers_SiblingThroughMetadataMember_KeepTheUsesOfAMetadataImplementationOfASourceInterface()
   {
      var code = """
using System;
using System.Collections.Generic;
public interface IClear { void Clear(); }
public interface IBag<T> { void Clear(); }
public interface IMyCount { int Count { get; } }
public interface IReport { event EventHandler<int>? ProgressChanged; }
public sealed class C : List<int>, IClear { }
public sealed class S : IClear { public void Clear() { } }
public sealed class E : IClear { void IClear.Clear() { } }
public sealed class Q : Queue<int>, IBag<int> { }
public sealed class K : Dictionary<int, int>, IMyCount { }
public sealed class P : Progress<int>, IReport { }
public static class U
{
    public static int Run(C c, List<int> l, IClear m, S s, ICollection<int> coll, HashSet<int> h, IBag<int> b, Q q, K k, IMyCount n, Queue<int> other, P p, IReport r, EventHandler<int> e)
    {
        c.Clear();
        l.Clear();
        m.Clear();
        s.Clear();
        coll.Clear();
        h.Clear();
        q.Clear();
        b.Clear();
        p.ProgressChanged += e;
        r.ProgressChanged += e;
        return k.Count + n.Count + other.Count;
    }
}
""";
      (int Line, int Column)[] clears = [(17, 11), (18, 11), (19, 11), (20, 11), (21, 14)];
      var expected = new Dictionary<string, (int Line, int Column)[]>
      {
         ["IClear.Clear"] = clears,
         ["S.Clear"] = clears,
         ["E.IClear.Clear"] = clears,
         ["IBag`1.Clear"] = [(23, 11), (24, 11)],
         ["IMyCount.Count"] = [(27, 18), (27, 28)],
         ["IReport.ProgressChanged"] = [(25, 11), (26, 11)],
      };
      // The sites that find_references lists and find_callers does not. find_callers follows the hierarchy one way from
      // the searched member, so it skips a call of another implementation of its interface member, such as l.Clear() for
      // S.Clear, and coll.Clear(), as it does not follow from IClear.Clear to the ICollection<T>.Clear that List<T>.Clear
      // also implements.
      var referencesOnly = new Dictionary<string, (int Line, int Column)[]>
      {
         ["IClear.Clear"] = [(21, 14)],
         ["S.Clear"] = [(17, 11), (18, 11), (21, 14)],
         ["E.IClear.Clear"] = [(17, 11), (18, 11), (20, 11), (21, 14)],
      };
      using var workspace = new AdhocWorkspace();
      var (solution, projectId) = AddProject(workspace.CurrentSolution, "Siblings", "Siblings", [], [("Siblings.cs", code)]);
      var compilation = await (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The project compiles");
      Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
      var references = new List<(string Member, int Line, int Column)>();
      var callers = new List<(string Member, int Line, int Column)>();
      foreach (var name in expected.Keys)
      {
         var separator = name.IndexOf('.');
         var member = Assert.Single(compilation.GetTypeByMetadataName(name[..separator])?.GetMembers(name[(separator + 1)..]) ?? []);
         references.AddRange((await ReferenceSearch.FindReferencesAsync(member, solution, CT))
            .Select(reference => (name, Line(reference.Location), Column(reference.Location))));
         callers.AddRange((await ReferenceSearch.FindCallersAsync(member, solution, CT))
            .SelectMany(caller => caller.Locations.Select(location => (name, Line(location), Column(location)))));
      }

      var expectedSites = expected.SelectMany(entry => entry.Value.Select(site => (entry.Key, site.Line, site.Column))).ToList();
      var differences = referencesOnly.SelectMany(entry => entry.Value.Select(site => (entry.Key, site.Line, site.Column))).ToList();
      Assert.Equivalent(expectedSites, references, strict: true);
      Assert.Equivalent(expectedSites.Except(differences), callers, strict: true);
   }

   /// <summary>
   /// List&lt;T&gt;.Clear implements ICollection&lt;T&gt;.Clear, and through C and L2 also the source IClear.Clear and
   /// IMyList.Clear. Mid.Dispose implements IDisposable.Dispose and overrides the source Root.Dispose. So the source
   /// members link to MyColl.Clear and Lease.Dispose only through members from metadata.
   /// </summary>
   [Fact]
   public async Task FindReferencesAndFindCallers_SiblingThroughMetadataMember_DropTheSourceMembersThatAMetadataMemberLinks()
   {
      var code = """
using System;
using System.Collections.Generic;
public interface IClear { void Clear(); }
public interface IMyList : ICollection<int> { new void Clear(); }
public sealed class C : List<int>, IClear { }
public sealed class L2 : List<int>, IMyList { }
public sealed class S : IClear { public void Clear() { } }
public sealed class MyColl : ICollection<int>
{
    public int Count => 0;
    public bool IsReadOnly => false;
    public void Add(int item) { }
    public void Clear() { }
    public bool Contains(int item) => false;
    public void CopyTo(int[] array, int index) { }
    public bool Remove(int item) => false;
    public IEnumerator<int> GetEnumerator() => throw new NotSupportedException();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
public class Root { public virtual void Dispose() { } }
public sealed class Mid : Root, IDisposable { public override void Dispose() { } }
public sealed class Lease : IDisposable { public void Dispose() { } }
public static class U
{
    public static void Run(C c, IClear m, S s, ICollection<int> coll, MyColl mc, IMyList my, L2 l2, Root root, Mid mid, Lease lease, IDisposable d)
    {
        c.Clear();
        m.Clear();
        s.Clear();
        coll.Clear();
        mc.Clear();
        my.Clear();
        l2.Clear();
        root.Dispose();
        mid.Dispose();
        lease.Dispose();
        d.Dispose();
    }
}
""";
      var expected = new Dictionary<string, (int Line, int Column)[]>
      {
         ["MyColl.Clear"] = [(30, 14), (31, 12)],
         ["Lease.Dispose"] = [(36, 15), (37, 11)],
      };
      using var workspace = new AdhocWorkspace();
      var (solution, projectId) = AddProject(workspace.CurrentSolution, "Siblings", "Siblings", [], [("Siblings.cs", code)]);
      var compilation = await (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The project compiles");
      Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
      var references = new List<(string Member, int Line, int Column)>();
      var callers = new List<(string Member, int Line, int Column)>();
      foreach (var name in expected.Keys)
      {
         var separator = name.IndexOf('.');
         var member = Assert.Single(compilation.GetTypeByMetadataName(name[..separator])?.GetMembers(name[(separator + 1)..]) ?? []);
         references.AddRange((await ReferenceSearch.FindReferencesAsync(member, solution, CT))
            .Select(reference => (name, Line(reference.Location), Column(reference.Location))));
         callers.AddRange((await ReferenceSearch.FindCallersAsync(member, solution, CT))
            .SelectMany(caller => caller.Locations.Select(location => (name, Line(location), Column(location)))));
      }

      var expectedSites = expected.SelectMany(entry => entry.Value.Select(site => (entry.Key, site.Line, site.Column))).ToList();
      Assert.Equivalent(expectedSites, references, strict: true);
      Assert.Equivalent(expectedSites, callers, strict: true);
   }

   /// <summary>
   /// First and Second each compile Shared.cs, and Third refers to First alone. So C adds First's copy of IClear to
   /// List&lt;int&gt;, and Over overrides First's copy of Base.Dispose, whichever copy the search starts from.
   /// </summary>
   [Theory]
   [InlineData(false, false)]
   [InlineData(false, true)]
   [InlineData(true, false)]
   [InlineData(true, true)]
   public async Task FindReferencesAndFindCallers_SiblingThroughMetadataMember_FollowEachCopyOfALinkedDeclaration(bool sameAssemblyName, bool searchSecondCopy)
   {
      var shared = """
using System;
public interface IClear { void Clear(); }
public class Base : IDisposable { public virtual void Dispose() { } }
""";
      var own = """
using System.Collections.Generic;
public sealed class D : Queue<int>, IClear { }
public static class FirstUses
{
    public static void Run(D d) => d.Clear();
}
""";
      var third = """
using System.Collections.Generic;
public sealed class C : List<int>, IClear { }
public sealed class S : IClear { public void Clear() { } }
public sealed class Over : Base { public override void Dispose() { } }
public static class U
{
    public static void Run(C c, List<int> l, IClear m, S s, Over over)
    {
        c.Clear();
        l.Clear();
        m.Clear();
        s.Clear();
        over.Dispose();
    }
}
""";
      var expected = new Dictionary<string, (string File, int Line, int Column)[]>
      {
         ["IClear.Clear"] = [("Own.cs", 5, 38), ("Third.cs", 9, 11), ("Third.cs", 10, 11), ("Third.cs", 11, 11), ("Third.cs", 12, 11)],
         ["Base.Dispose"] = [("Third.cs", 13, 14)],
      };
      using var workspace = new AdhocWorkspace();
      var (solution, first) = AddProject(workspace.CurrentSolution, "First", sameAssemblyName ? "Linked" : "First", [], [("Shared.cs", shared), ("Own.cs", own)]);
      (solution, var second) = AddProject(solution, "Second", sameAssemblyName ? "Linked" : "Second", [], [("Shared.cs", shared)]);
      (solution, var thirdId) = AddProject(solution, "Third", "Third", [], [("Third.cs", third)], [first]);
      foreach (var project in solution.Projects)
      {
         var projectCompilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         Assert.Empty(projectCompilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
      }

      var compilation = await (solution.GetProject(searchSecondCopy ? second : first) ?? throw new InvalidOperationException("The solution holds the project")).GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The project compiles");
      var references = new List<(string Member, string? File, int Line, int Column)>();
      var callers = new List<(string Member, string? File, int Line, int Column)>();
      foreach (var name in expected.Keys)
      {
         var separator = name.IndexOf('.');
         var member = Assert.Single(compilation.GetTypeByMetadataName(name[..separator])?.GetMembers(name[(separator + 1)..]) ?? []);
         references.AddRange((await ReferenceSearch.FindReferencesAsync(member, solution, CT))
            .Select(reference => (name, Path.GetFileName(reference.Location.SourceTree?.FilePath), Line(reference.Location), Column(reference.Location))));
         callers.AddRange((await ReferenceSearch.FindCallersAsync(member, solution, CT))
            .SelectMany(caller => caller.Locations.Select(location => (name, Path.GetFileName(location.SourceTree?.FilePath), Line(location), Column(location)))));
      }

      var expectedSites = expected.SelectMany(entry => entry.Value.Select(site => (entry.Key, (string?)site.File, site.Line, site.Column))).ToList();
      Assert.Equivalent(expectedSites, references, strict: true);
      Assert.Equivalent(expectedSites, callers, strict: true);
   }

   /// <summary>
   /// First and Second each declare their own IClear in their own file, and Third refers to both. List&lt;int&gt;.Clear
   /// implements both interfaces' Clear, through First's C and Second's C, so a search of First's IClear.Clear links to
   /// Second's, and on to Queue&lt;int&gt;.Clear, which implements only Second's, through D. find_callers lists only the
   /// calls that can run the searched member, so q.Clear() is no caller of First's IClear.Clear. find_references also
   /// lists the other project's uses, as its search covers the projects of each linked member.
   /// </summary>
   [Theory]
   [InlineData("First", new[] { 6 })]
   [InlineData("Second", new[] { 6, 7 })]
   public async Task FindReferencesAndFindCallers_SiblingThroughMetadataMember_FollowTheOtherSameNamedInterfaceToItsOwnImplementers(string project, int[] callerLines)
   {
      var first = """
using System.Collections.Generic;
public interface IClear { void Clear(); }
public sealed class C : List<int>, IClear { }
public static class Uses
{
    public static void Run(C c, IClear m, List<int> l)
    {
        c.Clear();
        m.Clear();
        l.Clear();
    }
}
""";
      var second = first + """

public sealed class D : Queue<int>, IClear { }
""";
      var third = """
using System.Collections.Generic;
public static class ThirdUses
{
    public static void Run(List<int> l, Queue<int> q)
    {
        l.Clear();
        q.Clear();
    }
}
""";
      using var workspace = new AdhocWorkspace();
      var (solution, firstId) = AddProject(workspace.CurrentSolution, "First", "First", [], [("First.cs", first)]);
      (solution, var secondId) = AddProject(solution, "Second", "Second", [], [("Second.cs", second)]);
      (solution, _) = AddProject(solution, "Third", "Third", [], [("Third.cs", third)], [firstId, secondId]);
      await AssertNoErrorsAsync(solution);
      var member = await GetMemberAsync(solution, project == "First" ? firstId : secondId, "IClear", "Clear");

      var references = await FindReferenceSitesAsync(member, solution);
      var callers = await FindCallerSitesAsync(member, solution);

      var file = $"{project}.cs";
      (string?, int, int)[] own = [(file, 8, 11), (file, 9, 11), (file, 10, 11)];
      var otherFile = project == "First" ? "Second.cs" : "First.cs";
      (string?, int, int)[] other = [(otherFile, 8, 11), (otherFile, 9, 11), (otherFile, 10, 11)];
      Assert.Equivalent(own.Concat(other).Concat([("Third.cs", 6, 11), ("Third.cs", 7, 11)]), references, strict: true);
      Assert.Equivalent(own.Concat(callerLines.Select(line => ((string?)"Third.cs", line, 11))), callers, strict: true);
   }

   /// <summary>
   /// The solution of <see cref="AddSameNamedInterfacesAsync"/>. find_callers lists only the calls that can run the
   /// searched member. Both.Clear implements both IClear.Clear, so each interface's Clear also lists the call of the
   /// other's.
   /// </summary>
   [Theory]
   [InlineData("First", "IClear", new[] { "9:11", "11:14", "12:11", "14:12", "15:12" })]
   [InlineData("Second", "IClear", new[] { "10:11", "11:14", "13:11", "14:12", "15:12" })]
   [InlineData("Third", "Both", new[] { "11:14", "14:12", "15:12" })]
   public async Task FindReferences_SiblingThroughMetadataMember_FollowsEachOfTwoSameNamedInterfacesThatOneClassImplements(
      string project, string type, string[] callerSites)
   {
      using var workspace = new AdhocWorkspace();
      var solution = await AddSameNamedInterfacesAsync(workspace.CurrentSolution);
      var member = await GetMemberAsync(solution, solution.Projects.Single(candidate => candidate.Name == project).Id, type, "Clear");

      var references = await FindReferenceSitesAsync(member, solution);
      var callers = await FindCallerSitesAsync(member, solution);

      Assert.Equivalent(SameNamedInterfaceSites, references.Select(site => $"{site.File}:{site.Line}:{site.Column}"), strict: true);
      Assert.Equivalent(callerSites.Select(site => $"Third.cs:{site}"), callers.Select(site => $"{site.File}:{site.Line}:{site.Column}"), strict: true);
   }

   /// <summary>
   /// The solution of <see cref="AddSameNamedInterfacesAsync"/>, through the tools that list the sites of find_references.
   /// </summary>
   [Theory]
   [InlineData("First", "IClear.Clear")]
   [InlineData("Second", "IClear.Clear")]
   [InlineData("Third", "Both.Clear")]
   public async Task FindReferencesAnalyzeChangeImpactAndAnalyzeMethod_SiblingThroughMetadataMember_ListEachOfTwoSameNamedInterfaces(string project, string name)
   {
      using var workspace = new AdhocWorkspace();
      var solution = await AddSameNamedInterfacesAsync(workspace.CurrentSolution);
      var document = solution.Projects.Single(candidate => candidate.Name == "Third").Documents.Single();
      var view = FakeWorkspace(solution, document);
      var lookup = new LookupByName { Name = name, Project = project };

      var references = await new FindReferencesTool(view, new SymbolLookupService(view)).FindReferencesAsync(lookup, cancellationToken: CT);
      var impact = await new AnalyzeChangeImpactTool(view, new SymbolLookupService(view)).AnalyzeChangeImpactAsync(lookup, ChangeType.Rename, "Renamed", cancellationToken: CT);
      var analysis = await new AnalyzeMethodTool(view, new SymbolLookupService(view)).AnalyzeMethodAsync(lookup, cancellationToken: CT);

      Assert.Equivalent(
         SameNamedInterfaceSites,
         (references.Data.References ?? throw new InvalidOperationException("Compact verbosity lists references")).Select(site => $"{Path.GetFileName(site.FilePath)}:{site.Line}:{site.Column}"),
         strict: true);
      Assert.Equal(7, references.Data.TotalReferences);
      Assert.Equivalent(
         SameNamedInterfaceSites,
         (impact.Data.ImpactedLocations ?? throw new InvalidOperationException("Compact verbosity lists locations")).Select(site => $"{Path.GetFileName(site.FilePath)}:{site.Line}:{site.Column}"),
         strict: true);
      Assert.Equal(7, impact.Data.ReferenceCount);
      Assert.Equivalent(
         SameNamedInterfaceSites,
         (analysis.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers")).Select(site => $"{Path.GetFileName(site.FilePath)}:{site.Line}:{site.Column}"),
         strict: true);
      Assert.Equal(7, analysis.Data.CallerCount);
   }

   /// <summary>
   /// The calls in Third.cs of <see cref="AddSameNamedInterfacesAsync"/>, each as file, line and column. find_references
   /// lists all of them for each IClear.Clear and for Both.Clear.
   /// </summary>
   private static readonly string[] SameNamedInterfaceSites =
      ["Third.cs:9:11", "Third.cs:10:11", "Third.cs:11:14", "Third.cs:12:11", "Third.cs:13:11", "Third.cs:14:12", "Third.cs:15:12"];

   /// <summary>
   /// Returns the solution with the projects First and Second, which each declare their own IClear, and Third, which
   /// implements both in Both through extern aliases. So each interface's Clear links through Both.Clear to the other's,
   /// and on to the member from metadata that implements it: List&lt;int&gt;.Clear through C, and Queue&lt;int&gt;.Clear
   /// through D.
   /// </summary>
   private static async Task<Solution> AddSameNamedInterfacesAsync(Solution solution)
   {
      var first = """
using System.Collections.Generic;
public interface IClear { void Clear(); }
public sealed class C : List<int>, IClear { }
""";
      var second = """
using System.Collections.Generic;
public interface IClear { void Clear(); }
public sealed class D : Queue<int>, IClear { }
""";
      var third = """
extern alias AA;
extern alias BB;
using System.Collections.Generic;
public sealed class Both : AA::IClear, BB::IClear { public void Clear() { } }
public static class Uses
{
    public static void Run(AA::C c, BB::D d, Both both, List<int> l, Queue<int> q, AA::IClear am, BB::IClear bm)
    {
        c.Clear();
        d.Clear();
        both.Clear();
        l.Clear();
        q.Clear();
        am.Clear();
        bm.Clear();
    }
}
""";
      (solution, var firstId) = AddProject(solution, "First", "First", [], [("First.cs", first)]);
      (solution, var secondId) = AddProject(solution, "Second", "Second", [], [("Second.cs", second)]);
      (solution, var thirdId) = AddProject(solution, "Third", "Third", [], [("Third.cs", third)]);
      solution = solution
         .AddProjectReference(thirdId, new ProjectReference(firstId, aliases: ["AA"]))
         .AddProjectReference(thirdId, new ProjectReference(secondId, aliases: ["BB"]));
      await AssertNoErrorsAsync(solution);
      return solution;
   }

   /// <summary>
   /// First takes IClear from version 1 of the Contracts assembly, and Second from version 2. So List&lt;int&gt;.Clear
   /// implements IClear.Clear through C1, and Queue&lt;int&gt;.Clear through C2, whichever version the search starts from.
   /// </summary>
   [Theory]
   [InlineData("First")]
   [InlineData("Second")]
   public async Task FindReferencesAndFindCallers_SiblingThroughMetadataMember_FollowTheImplementersOfEachVersionOfAnInterface(string project)
   {
      var first = """
using System.Collections.Generic;
public sealed class C1 : List<int>, IClear { }
public static class FirstUses
{
    public static void Run(C1 c, List<int> l, IClear m)
    {
        c.Clear();
        l.Clear();
        m.Clear();
    }
}
""";
      var second = """
using System.Collections.Generic;
public sealed class C2 : Queue<int>, IClear { }
public static class SecondUses
{
    public static void Run(C2 c, Queue<int> q, IClear m)
    {
        c.Clear();
        q.Clear();
        m.Clear();
    }
}
""";
      using var workspace = new AdhocWorkspace();
      var (solution, firstId) = AddProject(workspace.CurrentSolution, "First", "First", [], [("First.cs", first)]);
      (solution, var secondId) = AddProject(solution, "Second", "Second", [], [("Second.cs", second)]);
      solution = solution.AddMetadataReference(firstId, EmitContracts("1.0.0.0")).AddMetadataReference(secondId, EmitContracts("2.0.0.0"));
      await AssertNoErrorsAsync(solution);
      var member = await GetMemberAsync(solution, project == "First" ? firstId : secondId, "IClear", "Clear");

      var references = await FindReferenceSitesAsync(member, solution);
      var callers = await FindCallerSitesAsync(member, solution);

      (string?, int, int)[] expected = [("First.cs", 7, 11), ("First.cs", 8, 11), ("First.cs", 9, 11), ("Second.cs", 7, 11), ("Second.cs", 8, 11), ("Second.cs", 9, 11)];
      Assert.Equivalent(expected, references, strict: true);
      Assert.Equivalent(expected, callers, strict: true);

      static MetadataReference EmitContracts(string version)
      {
         var code = $$"""
            [assembly: System.Reflection.AssemblyVersion("{{version}}")]
            public interface IClear { void Clear(); }
            """;
         var compilation = CSharpCompilation.Create("Contracts", [CSharpSyntaxTree.ParseText(code, cancellationToken: CT)], TestHelpers.CoreReferences, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
         using var stream = new MemoryStream();
         var result = compilation.Emit(stream, cancellationToken: CT);
         Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
         return MetadataReference.CreateFromImage(stream.ToArray());
      }
   }

   /// <summary>
   /// A library, referenced as metadata, maps the searched member's implementation or override to IDisposable.Dispose
   /// only through X. X derives from B and implements IClose, or derives from O, which overrides V.Dispose. So the using
   /// of an IDisposable reaches the searched member only through a class in metadata. find_callers follows the hierarchy
   /// one way from the searched member, so it lists only the using of an X, as Roslyn's caller search does.
   /// </summary>
   [Theory]
   [InlineData("""
      using System;
      public interface IClose { void Dispose(); }
      public class B { public void Dispose() { } }
      public class X : B, IDisposable, IClose { }
      public static class F { public static IDisposable Make() => new X(); }
      """, "IClose")]
   [InlineData("""
      using System;
      public class V { public virtual void Dispose() { } }
      public class O : V { public override void Dispose() { } }
      public class X : O, IDisposable { }
      public static class F { public static IDisposable Make() => new X(); }
      """, "V")]
   public async Task FindReferencesAndFindCallers_SiblingThroughMetadataMember_FollowAClassInMetadataThatMapsAnInterfaceToAMemberBelow(string library, string type)
   {
      var code = """
using System;
public static class Uses
{
    public static void Run()
    {
        using (var x = new X()) { }
        using (IDisposable y = F.Make()) { }
    }
}
""";
      var compilation = CSharpCompilation.Create("Library", [CSharpSyntaxTree.ParseText(library, cancellationToken: CT)], TestHelpers.CoreReferences, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
      using var stream = new MemoryStream();
      var result = compilation.Emit(stream, cancellationToken: CT);
      Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
      using var workspace = new AdhocWorkspace();
      var (solution, projectId) = AddProject(workspace.CurrentSolution, "Uses", "Uses", [], [("Uses.cs", code)]);
      solution = solution.AddMetadataReference(projectId, MetadataReference.CreateFromImage(stream.ToArray()));
      await AssertNoErrorsAsync(solution);
      var member = await GetMemberAsync(solution, projectId, type, "Dispose");

      var references = await FindReferenceSitesAsync(member, solution);
      var callers = await FindCallerSitesAsync(member, solution);

      Assert.Equivalent(new (string?, int, int)[] { ("Uses.cs", 6, 9), ("Uses.cs", 7, 9) }, references, strict: true);
      Assert.Equivalent(new (string?, int, int)[] { ("Uses.cs", 6, 9) }, callers, strict: true);
   }

   private static async Task AssertNoErrorsAsync(Solution solution)
   {
      foreach (var project in solution.Projects)
      {
         var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
      }
   }

   private static async Task<ISymbol> GetMemberAsync(Solution solution, ProjectId projectId, string typeName, string memberName)
   {
      var compilation = await (solution.GetProject(projectId) ?? throw new InvalidOperationException("The solution holds the project")).GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The project compiles");
      return Assert.Single(compilation.GetTypeByMetadataName(typeName)?.GetMembers(memberName) ?? []);
   }

   private static async Task<List<(string? File, int Line, int Column)>> FindReferenceSitesAsync(ISymbol member, Solution solution) =>
      [.. (await ReferenceSearch.FindReferencesAsync(member, solution, CT))
         .Select(reference => (Path.GetFileName(reference.Location.SourceTree?.FilePath), Line(reference.Location), Column(reference.Location)))];

   private static async Task<List<(string? File, int Line, int Column)>> FindCallerSitesAsync(ISymbol member, Solution solution) =>
      [.. (await ReferenceSearch.FindCallersAsync(member, solution, CT))
         .SelectMany(caller => caller.Locations.Select(location => (Path.GetFileName(location.SourceTree?.FilePath), Line(location), Column(location))))];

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
   /// Returns the calls that the compiler inserts in each method under the members they bind to, each as the method, the
   /// callee and the line, after asserting that each is also listed under exactly the members of
   /// <see cref="SourceHierarchy"/>, and that find_callers lists each entry.
   /// </summary>
   private static async Task<List<(string Method, string Callee, int Line)>> ListInsertedCallsAsync(
      Solution solution, Project project, (string Type, string Method)[] methods)
   {
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
      var listed = new List<(string Method, string Callee, int Line)>();
      foreach (var (type, name) in methods)
      {
         var method = Assert.Single(compilation.GetTypeByMetadataName(type)?.GetMembers(name).OfType<IMethodSymbol>() ?? []);
         var calls = (await OutgoingCalls.FindAsync(method, solution, CT)).Where(call => call.Kind != OutgoingCallKind.Explicit).ToList();
         var bound = calls.Where(call => call.Through is null).ToList();
         Assert.Equivalent(
            bound.SelectMany(call => SourceHierarchy(compilation, call.Callee).Select(member => (member.ToDisplayString(), Line(call.Location), Column(call.Location), call.Callee.ToDisplayString()))),
            calls.Where(call => call.Through is not null).Select(call => (call.Callee.ToDisplayString(), Line(call.Location), Column(call.Location), call.Through?.ToDisplayString())),
            strict: true);
         listed.AddRange(bound.Select(call => (name, call.Callee.ToDisplayString(), Line(call.Location))));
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
   /// The type implements IEnumerable&lt;T&gt; for two type arguments.
   /// </summary>
   [Fact]
   public async Task OutgoingCalls_InsertedCallOnAGenericInterface_ListsTheImplementationOfEveryConstruction()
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
}";
      var (workspace, document) = TestHelpers.CreateWorkspaceWithCode(code);
      try
      {
         var compilation = await document.Project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
         var uses = compilation.GetTypeByMetadataName("Uses") ?? throw new InvalidOperationException("The code declares Uses");
         var listed = new List<(string Method, string Callee, int Line, OutgoingCallKind Kind, string? Through)>();
         foreach (var name in new[] { "Ints", "Strings", "Objects" })
         {
            var method = Assert.Single(uses.GetMembers(name).OfType<IMethodSymbol>());
            listed.AddRange((await OutgoingCalls.FindAsync(method, workspace.CurrentSolution, CT))
               .Select(c => (name, c.Callee.ToDisplayString(), Line(c.Location), c.Kind, c.Through?.ToDisplayString())));
         }

         (string Callee, string? Through)[] calls =
         [
            ("System.Collections.Generic.IEnumerable<T>.GetEnumerator()", null),
            ("System.Collections.IEnumerator.MoveNext()", null),
            ("System.Collections.Generic.IEnumerator<T>.Current", null),
            ("System.IDisposable.Dispose()", null),
            ("Multi.System.Collections.Generic.IEnumerable<int>.GetEnumerator()", "System.Collections.Generic.IEnumerable<T>.GetEnumerator()"),
            ("Multi.System.Collections.Generic.IEnumerable<string>.GetEnumerator()", "System.Collections.Generic.IEnumerable<T>.GetEnumerator()"),
            ("Res.Dispose()", "System.IDisposable.Dispose()"),
         ];
         Assert.Equivalent(
            new[] { ("Ints", 20), ("Strings", 21), ("Objects", 22) }.SelectMany(site => calls.Select(call => (site.Item1, call.Callee, site.Item2, OutgoingCallKind.ForEach, call.Through))),
            listed,
            strict: true);
      }
      finally
      {
         workspace.Dispose();
      }
   }

   /// <summary>
   /// The enumerators and the resource have interface types, as in a loop over an IEnumerable&lt;int&gt;, a loop over a
   /// collection whose GetEnumerator returns IEnumerator&lt;int&gt;, and a using on an IDisposable. Both loops dispose
   /// through IDisposable.Dispose, so they are listed under Res.Dispose too.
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

         var listed = calls.Select(c => (c.Callee.ToDisplayString(), Line(c.Location), Column(c.Location), c.Kind, c.Through?.ToDisplayString())).ToList();
         const string GetEnumerator = "System.Collections.Generic.IEnumerable<T>.GetEnumerator()";
         const string MoveNext = "System.Collections.IEnumerator.MoveNext()";
         const string Current = "System.Collections.Generic.IEnumerator<T>.Current";
         const string Dispose = "System.IDisposable.Dispose()";
         (string Callee, string? Through)[] enumeratorCalls =
         [
            (MoveNext, null), (Current, null), (Dispose, null),
            ("En.MoveNext()", MoveNext), ("En.Current", Current), ("En.Dispose()", Dispose), ("Res.Dispose()", Dispose),
         ];
         Assert.Equivalent(
            new (string Callee, string? Through)[] { (GetEnumerator, null), ("Coll.GetEnumerator()", GetEnumerator) }.Concat(enumeratorCalls)
               .Select(call => (call.Callee, 30, 9, OutgoingCallKind.ForEach, call.Through))
               .Concat(new (string Callee, string? Through)[] { ("Coll.GetEnumerator()", null) }.Concat(enumeratorCalls)
                  .Select(call => (call.Callee, 31, 9, OutgoingCallKind.ForEach, call.Through)))
               .Concat(new (string Callee, string? Through)[] { (Dispose, null), ("En.Dispose()", Dispose), ("Res.Dispose()", Dispose) }
                  .Select(call => (call.Callee, 32, 9, OutgoingCallKind.Using, call.Through))),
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

         Assert.Equivalent(listed.Where(call => !call.Item1.StartsWith("System.", StringComparison.Ordinal)).Select(call => (call.Item1, call.Item2, call.Item3)), reported, strict: true);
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

   private static List<(string Callee, string Kinds, string? Through)> CalleesWithThrough(ToolResult<OutgoingCallsResponse> result) =>
      [.. (result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls"))
         .Select(c => (Describe(c.Symbol), Kinds([.. c.CallKinds]), c.Through is { } through ? Describe(through) : null))];

   private static string Kinds(params OutgoingCallKind[] kinds) => string.Join(", ", kinds);

   /// <summary>
   /// Asserts that find_callers on each callee of the method lists the call's site under the method, or under a local
   /// function that the method declares.
   /// </summary>
   private async Task AssertFindCallersListsEachCallAsync(SymbolLookup lookup)
   {
      var method = (await new SymbolLookupService(_fixture.Workspace).FindSingleAsync<IMethodSymbol>(lookup, LookupFilters.CallableMethod, CT)).Symbol;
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

   private static string Name(ISymbol symbol) => symbol.ToDisplayString().Replace("ReferenceSearchTestProject.", "").Replace("()", "");
}
