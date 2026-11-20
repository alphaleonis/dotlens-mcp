using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Navigation;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers the kinds and callers that find_references and find_callers report for calls without an invocation
/// expression, such as Deconstruct calls, operators, constructor initializers and the calls that the compiler inserts,
/// on a project with two targets.
/// </summary>
public class ImplicitCallTests : IClassFixture<ReferenceSearchFixtureWorkspace>
{
   private const string DeconstructionCalls = "DeconstructionCalls.cs";
   private const string ImplicitCalls = "ImplicitCalls.cs";
   private const string CompilerInsertedCalls = "CompilerInsertedCalls.cs";
   private const string GenericBlockDeconstruction = "GenericBlockDeconstruction.cs";
   private const string CompilerInsertedBoundaries = "CompilerInsertedBoundaries.cs";
   private const string CompilerInsertedDispatch = "CompilerInsertedDispatch.cs";
   private const string CompilerInsertedGenericReceivers = "CompilerInsertedGenericReceivers.cs";

   private readonly ReferenceSearchFixtureWorkspace _fixture;

   public ImplicitCallTests(ReferenceSearchFixtureWorkspace fixture)
   {
      _fixture = fixture;
   }

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   public static TheoryData<string> DeconstructedTypes => ["CallPair", "CallRecord", "CallExtended", "CallBlock"];

   [Theory]
   [MemberData(nameof(DeconstructedTypes))]
   public async Task FindCallers_Deconstruct_ListsEveryDeconstructionShape(string type)
   {
      await AssertCallersAsync(DeconstructLookup(type), ExpectedDeconstructions(type));
   }

   [Theory]
   [MemberData(nameof(DeconstructedTypes))]
   public async Task FindReferences_Deconstruct_ReportsEveryDeconstructionShapeAsCall(string type)
   {
      await AssertReferencesAsync(
         DeconstructLookup(type),
         [.. ExpectedDeconstructions(type).Select(call => (DeconstructionCalls, call.Line, call.Column, ReferenceKind.Call))]);
   }

   /// <summary>
   /// Find-callers follows the hierarchy from the searched method to the members it overrides or implements and to the
   /// members that override or implement it, as it does for the Deconstruct call of a deconstruction assignment.
   /// </summary>
   [Theory]
   [InlineData("ICallSource", new[] { "ViaInterface", "ViaImplementation" })]
   [InlineData("CallSource", new[] { "ViaInterface", "ViaImplementation" })]
   [InlineData("CallBase", new[] { "ViaBase", "ViaDerived", "ViaSibling", "ViaSiblingAssignment" })]
   [InlineData("CallDerived", new[] { "ViaBase", "ViaDerived" })]
   public async Task FindCallers_DeconstructInHierarchy_ListsThePatternsThatCallItOrItsBaseOrOverride(string type, string[] callers)
   {
      await AssertCallersAsync(DeconstructLookup(type), [.. callers.Select(HierarchyUse)]);
   }

   /// <summary>
   /// Find-references lists the implicit calls of the searched method's own hierarchy, as find-callers does, so a
   /// sibling override's pattern and deconstruction assignment do not count. See ReferenceSearch.ImplicitCallFilter.
   /// </summary>
   [Theory]
   [InlineData("ICallSource", new[] { "ViaInterface", "ViaImplementation" })]
   [InlineData("CallSource", new[] { "ViaInterface", "ViaImplementation" })]
   [InlineData("CallBase", new[] { "ViaBase", "ViaDerived", "ViaSibling", "ViaSiblingAssignment" })]
   [InlineData("CallDerived", new[] { "ViaBase", "ViaDerived" })]
   public async Task FindReferences_DeconstructInHierarchy_ReportsThePatternsOfTheHierarchyAsCall(string type, string[] users)
   {
      await AssertReferencesAsync(
         DeconstructLookup(type),
         [.. users.Select(HierarchyUse).Select(use => (DeconstructionCalls, use.Line, use.Column, ReferenceKind.Call))]);
   }

   [Theory]
   [InlineData(10, 30, 77, 7)]
   [InlineData(17, 16, 77, 7)]
   [InlineData(22, 27, 82, 72)]
   [InlineData(62, 32, 95, 43)]
   [InlineData(67, 11, 97, 46)]
   public async Task FindReferences_MethodThatTheCompilerCalls_ReportsTheCallAsCall(
      int declarationLine, int declarationColumn, int referenceLine, int referenceColumn)
   {
      await AssertReferencesAsync(
         new LookupByPosition { FilePath = _fixture.GetPath(ImplicitCalls), Line = declarationLine, Column = declarationColumn },
         (ImplicitCalls, referenceLine, referenceColumn, ReferenceKind.Call));
   }

   [Fact]
   public async Task FindReferences_DisposeOfUsingStatementAndDeclaration_ReportsBothAsCall()
   {
      await AssertReferencesAsync(
         new LookupByPosition { FilePath = _fixture.GetPath(ImplicitCalls), Line = 36, Column = 16 },
         (ImplicitCalls, 86, 7, ReferenceKind.Call),
         (ImplicitCalls, 90, 7, ReferenceKind.Call));
   }

   [Fact]
   public async Task FindReferences_AddOfCollectionInitializer_ReportsEachElementAsCall()
   {
      await AssertReferencesAsync(
         new LookupByPosition { FilePath = _fixture.GetPath(ImplicitCalls), Line = 43, Column = 16 },
         (ImplicitCalls, 93, 58, ReferenceKind.Call),
         (ImplicitCalls, 93, 61, ReferenceKind.Call));
   }

   /// <summary>
   /// The compiler gets Current through its getter, so the use stays a read.
   /// </summary>
   [Fact]
   public async Task FindReferences_CurrentOfForeach_ReportsRead()
   {
      await AssertReferencesAsync(
         new LookupByPosition { FilePath = _fixture.GetPath(ImplicitCalls), Line = 15, Column = 15 },
         (ImplicitCalls, 77, 7, ReferenceKind.Read));
   }

   /// <summary>
   /// An operator, a conversion or a constructor can only be invoked, so each reference to one is a call, except in a
   /// documentation cref. A method keeps its kind by syntax, so a method group and nameof stay reads.
   /// </summary>
   [Theory]
   [InlineData("operator +")]
   [InlineData("operator &")]
   [InlineData("operator ++")]
   [InlineData("explicit operator int")]
   [InlineData("ImplicitOperand(int)")]
   [InlineData("ImplicitBase(int)")]
   [InlineData("ImplicitChained()")]
   [InlineData("ImplicitTagAttribute()")]
   [InlineData("ImplicitTagAttribute(int)")]
   [InlineData("ImplicitTarget.Next()")]
   [InlineData("ImplicitQualified()")]
   [InlineData("ImplicitGeneric()")]
   public async Task FindReferences_InvokedMember_ReportsEachInvocationAsCall(string member)
   {
      (SymbolLookup Lookup, (int Line, int Column, ReferenceKind Kind)[] Expected) invoked = member switch
      {
         "operator +" => (AtImplicitCalls(110, 34), [(101, 35, ReferenceKind.Read), (180, 23, ReferenceKind.Call), (183, 11, ReferenceKind.Call)]),
         "operator &" => (AtImplicitCalls(112, 34), [(181, 24, ReferenceKind.Call)]),
         "operator ++" => (AtImplicitCalls(118, 34), [(182, 10, ReferenceKind.Call)]),
         "explicit operator int" => (AtImplicitCalls(120, 27), [(184, 14, ReferenceKind.Call)]),
         "ImplicitOperand(int)" => (AtImplicitCalls(106, 11), [(101, 86, ReferenceKind.Read), (187, 50, ReferenceKind.Call)]),
         "ImplicitBase(int)" => (AtImplicitCalls(125, 11), [(130, 48, ReferenceKind.Call), (135, 9, ReferenceKind.Call)]),
         "ImplicitChained()" => (AtImplicitCalls(134, 11), [(140, 9, ReferenceKind.Call)]),
         "ImplicitTagAttribute()" => (AtImplicitCalls(148, 11), [(189, 5, ReferenceKind.Call), (194, 5, ReferenceKind.Call)]),
         "ImplicitTagAttribute(int)" => (AtImplicitCalls(152, 11), [(199, 5, ReferenceKind.Call)]),
         "ImplicitTarget.Next()" => (AtImplicitCalls(159, 15), [(102, 31, ReferenceKind.Read), (204, 70, ReferenceKind.Call), (206, 67, ReferenceKind.Read), (208, 57, ReferenceKind.Read)]),
         "ImplicitQualified()" => (AtImplicitCalls(164, 11), [(210, 82, ReferenceKind.Call)]),
         "ImplicitGeneric()" => (AtImplicitCalls(171, 11), [(212, 56, ReferenceKind.Call)]),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };

      await AssertReferencesAsync(invoked.Lookup, [.. invoked.Expected.Select(e => (ImplicitCalls, e.Line, e.Column, e.Kind))]);
   }

   private LookupByPosition AtImplicitCalls(int line, int column) =>
      new() { FilePath = _fixture.GetPath(ImplicitCalls), Line = line, Column = column };

   /// <summary>
   /// A documentation ID in a SuppressMessage target names the member without a call, so it stays a read. Roslyn
   /// reports the target in the verbatim string one column before the name.
   /// </summary>
   [Theory]
   [InlineData(217, 11, 3, 125, 223, 54)]
   [InlineData(221, 37, 4, 125, 223, 49)]
   public async Task FindReferencesAndCallers_InvokedMemberNamedInSuppressionTarget_ReportsTheTargetAsRead(
      int declarationLine, int declarationColumn, int targetLine, int targetColumn, int callLine, int callColumn)
   {
      var lookup = AtImplicitCalls(declarationLine, declarationColumn);

      await AssertReferencesAsync(
         lookup,
         ("GlobalSuppressions.cs", targetLine, targetColumn, ReferenceKind.Read),
         (ImplicitCalls, callLine, callColumn, ReferenceKind.Call));

      var result = await new FindCallersTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .FindCallersAsync(lookup, cancellationToken: CT);
      var callers = result.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers");
      Assert.Equal(
         [("Create", ImplicitCalls, callLine, callColumn)],
         callers.Select(c => (c.CallingSymbol?.Name, c.Location.FilePath, c.Location.Line, c.Location.Column)));
      Assert.Equal(1, result.Data.TotalCallers);
   }

   /// <summary>
   /// The static method that the compiler emits for an extension block member has the calls of the member.
   /// </summary>
   [Fact]
   public async Task FindCallersAndReferences_ExtensionBlockImplementationMethod_ListTheCallsOfTheMember()
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var compilation = await solution.Projects.First().GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var extensions = compilation.GetTypeByMetadataName("ReferenceSearchTestProject.CallBlockExtensions")
         ?? throw new InvalidOperationException("The fixture declares CallBlockExtensions");
      var implementation = Assert.Single(extensions.GetMembers("Deconstruct").OfType<IMethodSymbol>());
      Assert.Equal(3, implementation.Parameters.Length);

      var callers = await ReferenceSearch.FindCallersAsync(implementation, solution, CT);
      var references = await ReferenceSearch.FindReferencesAsync(implementation, solution, CT);

      var expected = ExpectedDeconstructions("CallBlock").Select(call => (call.Line, call.Column)).ToList();
      Assert.Equal(expected, callers.SelectMany(caller => caller.Locations).Select(Position).Order());
      Assert.Equal(expected, references.Select(reference => Position(reference.Location)).Order());
   }

   /// <summary>
   /// Each member is one that the compiler calls without code that names it, and that SymbolFinder misses. A method's
   /// inserted use is a call and a property's is a read, as for Current in a foreach.
   /// </summary>
   [Theory]
   [InlineData("InsertedAwaiter.IsCompleted")]
   [InlineData("InsertedAwaiter.GetResult")]
   [InlineData("InsertedCriticalAwaiter.GetResult")]
   [InlineData("InsertedAsyncSequence.GetAsyncEnumerator")]
   [InlineData("InsertedExtendedSequenceExtensions.GetAsyncEnumerator")]
   [InlineData("InsertedBlockSequenceExtensions.GetAsyncEnumerator")]
   [InlineData("InsertedAsyncEnumerator.MoveNextAsync")]
   [InlineData("InsertedAsyncEnumerator.DisposeAsync")]
   [InlineData("InsertedStepAwaitable.GetAwaiter")]
   [InlineData("InsertedStepAwaiter.IsCompleted")]
   [InlineData("InsertedStepAwaiter.GetResult")]
   [InlineData("InsertedSpanEnumerator.Dispose")]
   [InlineData("InsertedAsyncResource.DisposeAsync")]
   [InlineData("InsertedHiddenAsyncResource.DisposeAsync")]
   [InlineData("implicit operator InsertedConvertible")]
   [InlineData("explicit operator InsertedConvertible")]
   [InlineData("InsertedCondition.operator true")]
   [InlineData("InsertedCondition.operator false")]
   [InlineData("InsertedBlockConditionExtensions.operator false")]
   [InlineData("InsertedQuery.Select")]
   [InlineData("InsertedQuery.SelectMany")]
   [InlineData("InsertedQuery.Where")]
   [InlineData("InsertedQuery.OrderBy")]
   [InlineData("InsertedQuery.ThenByDescending")]
   [InlineData("InsertedQuery.GroupBy")]
   [InlineData("InsertedQuery.Join")]
   [InlineData("InsertedQuery.GroupJoin")]
   [InlineData("InsertedQuery.Cast")]
   [InlineData("InsertedExtendedQueryExtensions.Where")]
   [InlineData("InsertedGenericQueryExtensions.Where")]
   [InlineData("InsertedHandler(int, int)")]
   [InlineData("InsertedHandler.AppendLiteral")]
   [InlineData("InsertedHandler.AppendFormatted")]
   [InlineData("InsertedPinned.GetPinnableReference")]
   [InlineData("InsertedExtendedPinnedExtensions.GetPinnableReference")]
   [InlineData("InsertedSliced.Length")]
   [InlineData("InsertedSliced.this[int]")]
   [InlineData("InsertedSliced.Slice")]
   [InlineData("InsertedCounted.Count")]
   [InlineData("InsertedCounted.this[int]")]
   public async Task FindReferencesAndCallers_MemberThatTheCompilerCalls_ListEachInsertedCall(string member)
   {
      (int Line, int Column, (string Caller, int Line, int Column, ReferenceKind Kind)[] Uses) inserted = member switch
      {
         "InsertedAwaiter.IsCompleted" => (14, 16, [("Method Await", 261, 19, ReferenceKind.Read), ("Method Await", 263, 22, ReferenceKind.Read)]),
         "InsertedAwaiter.GetResult" => (16, 15, [("Method Await", 261, 19, ReferenceKind.Call), ("Method Await", 263, 22, ReferenceKind.Call)]),
         "InsertedCriticalAwaiter.GetResult" => (30, 16, [("Method Await", 262, 7, ReferenceKind.Call)]),
         "InsertedAsyncSequence.GetAsyncEnumerator" => (53, 35, [("Method Loop", 268, 7, ReferenceKind.Call)]),
         "InsertedExtendedSequenceExtensions.GetAsyncEnumerator" => (85, 42, [("Method Loop", 272, 7, ReferenceKind.Call)]),
         "InsertedBlockSequenceExtensions.GetAsyncEnumerator" => (96, 38, [("Method Loop", 276, 7, ReferenceKind.Call)]),
         "InsertedAsyncEnumerator.MoveNextAsync" => (60, 33, [("Method Loop", 268, 7, ReferenceKind.Call), ("Method Loop", 272, 7, ReferenceKind.Call), ("Method Loop", 276, 7, ReferenceKind.Call)]),
         "InsertedAsyncEnumerator.DisposeAsync" => (62, 33, [("Method Loop", 268, 7, ReferenceKind.Call), ("Method Loop", 272, 7, ReferenceKind.Call), ("Method Loop", 276, 7, ReferenceKind.Call)]),
         "InsertedStepAwaitable.GetAwaiter" => (67, 31, [("Method Loop", 268, 7, ReferenceKind.Call), ("Method Loop", 272, 7, ReferenceKind.Call), ("Method Loop", 276, 7, ReferenceKind.Call)]),
         "InsertedStepAwaiter.IsCompleted" => (72, 16, [("Method Loop", 268, 7, ReferenceKind.Read), ("Method Loop", 272, 7, ReferenceKind.Read), ("Method Loop", 276, 7, ReferenceKind.Read)]),
         "InsertedStepAwaiter.GetResult" => (74, 16, [("Method Loop", 268, 7, ReferenceKind.Call), ("Method Loop", 272, 7, ReferenceKind.Call), ("Method Loop", 276, 7, ReferenceKind.Call)]),
         "InsertedSpanEnumerator.Dispose" => (111, 16, [("Method SpanLoop", 283, 7, ReferenceKind.Call)]),
         "InsertedAsyncResource.DisposeAsync" => (118, 21, [("Method Release", 290, 7, ReferenceKind.Call)]),
         "InsertedHiddenAsyncResource.DisposeAsync" => (123, 31, [("Method Release", 294, 7, ReferenceKind.Call)]),
         "implicit operator InsertedConvertible" => (128, 27, [("Method Convert", 299, 35, ReferenceKind.Call), ("Method Convert", 300, 25, ReferenceKind.Call), ("Method Convert", 303, 28, ReferenceKind.Call), ("Method Convert", 304, 14, ReferenceKind.Call), ("Method Returned", 307, 52, ReferenceKind.Call)]),
         "explicit operator InsertedConvertible" => (130, 27, [("Method Convert", 301, 36, ReferenceKind.Call)]),
         "InsertedCondition.operator true" => (137, 32, [("Method Test", 311, 11, ReferenceKind.Call), ("Method Test", 314, 30, ReferenceKind.Call), ("Method Test", 316, 14, ReferenceKind.Call)]),
         "InsertedCondition.operator false" => (139, 32, [("Method Test", 313, 28, ReferenceKind.Call)]),
         "InsertedBlockConditionExtensions.operator false" => (156, 35, [("Method Test", 315, 26, ReferenceKind.Call)]),
         "InsertedQuery.Select" => (164, 34, [("Method Query", 328, 20, ReferenceKind.Call)]),
         "InsertedQuery.SelectMany" => (166, 34, [("Method Query", 324, 20, ReferenceKind.Call)]),
         "InsertedQuery.Where" => (168, 28, [("Method Query", 329, 34, ReferenceKind.Call)]),
         "InsertedQuery.OrderBy" => (170, 28, [("Method Query", 327, 28, ReferenceKind.Call)]),
         "InsertedQuery.ThenByDescending" => (172, 28, [("Method Query", 327, 34, ReferenceKind.Call)]),
         "InsertedQuery.GroupBy" => (174, 31, [("Method Query", 329, 49, ReferenceKind.Call)]),
         "InsertedQuery.Join" => (176, 34, [("Method Query", 325, 20, ReferenceKind.Call)]),
         "InsertedQuery.GroupJoin" => (179, 34, [("Method Query", 326, 20, ReferenceKind.Call)]),
         "InsertedQuery.Cast" => (182, 34, [("Method Query", 323, 25, ReferenceKind.Call)]),
         "InsertedExtendedQueryExtensions.Where" => (191, 40, [("Method Query", 321, 50, ReferenceKind.Call)]),
         "InsertedGenericQueryExtensions.Where" => (202, 38, [("Method Query", 322, 48, ReferenceKind.Call)]),
         "InsertedHandler(int, int)" => (209, 11, [("Method Format", 334, 33, ReferenceKind.Call)]),
         "InsertedHandler.AppendLiteral" => (213, 16, [("Method Format", 334, 35, ReferenceKind.Call), ("Method Format", 334, 43, ReferenceKind.Call)]),
         "InsertedHandler.AppendFormatted" => (217, 16, [("Method Format", 334, 36, ReferenceKind.Call)]),
         "InsertedPinned.GetPinnableReference" => (226, 19, [("Method Pin", 339, 27, ReferenceKind.Call)]),
         "InsertedExtendedPinnedExtensions.GetPinnableReference" => (236, 26, [("Method Pin", 339, 44, ReferenceKind.Call)]),
         "InsertedSliced.Length" => (241, 15, [("Method Ranges", 347, 25, ReferenceKind.Read), ("Method Ranges", 349, 31, ReferenceKind.Read), ("Method Ranges", 350, 27, ReferenceKind.Read)]),
         "InsertedSliced.this[int]" => (243, 15, [("Method Ranges", 349, 31, ReferenceKind.Read)]),
         "InsertedSliced.Slice" => (245, 26, [("Method Ranges", 347, 25, ReferenceKind.Call), ("Method Ranges", 349, 35, ReferenceKind.Call)]),
         "InsertedCounted.Count" => (250, 15, [("Method Ranges", 348, 25, ReferenceKind.Read), ("Method Ranges", 349, 62, ReferenceKind.Read)]),
         "InsertedCounted.this[int]" => (252, 15, [("Method Ranges", 348, 25, ReferenceKind.Read), ("Method Ranges", 349, 62, ReferenceKind.Read)]),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = AtCompilerInsertedCalls(inserted.Line, inserted.Column);

      await AssertReferencesAsync(lookup, [.. inserted.Uses.Select(use => (CompilerInsertedCalls, use.Line, use.Column, use.Kind))]);
      await AssertCallersInAsync(lookup, [.. inserted.Uses.Select(use => (use.Caller, CompilerInsertedCalls, use.Line, use.Column))]);
   }

   /// <summary>
   /// Find-references cascades through INotifyCompletion to the OnCompleted of every awaiter, but the awaits of other
   /// awaiters do not count. The critical awaiter's awaits call UnsafeOnCompleted, so its OnCompleted has no use.
   /// </summary>
   [Theory]
   [InlineData("InsertedAwaiter")]
   [InlineData("InsertedCriticalAwaiter")]
   public async Task FindReferencesAndCallers_OnCompletedOfAwaiter_ListOnlyTheAwaitsOfThatAwaiter(string awaiter)
   {
      (SymbolLookup Lookup, (string Caller, int Line, int Column)[] Uses) onCompleted = awaiter switch
      {
         "InsertedAwaiter" => (AtCompilerInsertedCalls(18, 16), [("Method Await", 261, 19), ("Method Await", 263, 22)]),
         "InsertedCriticalAwaiter" => (AtCompilerInsertedCalls(34, 16), []),
         _ => throw new InvalidOperationException($"Unexpected awaiter: {awaiter}"),
      };

      await AssertReferencesAsync(
         onCompleted.Lookup,
         [.. onCompleted.Uses.Select(use => (CompilerInsertedCalls, use.Line, use.Column, ReferenceKind.Call))]);
      await AssertCallersInAsync(
         onCompleted.Lookup,
         [.. onCompleted.Uses.Select(use => (use.Caller, CompilerInsertedCalls, use.Line, use.Column))]);
   }

   /// <summary>
   /// The await usings await a ValueTask, which binds to the UnsafeOnCompleted of a framework awaiter that
   /// find-references cascades to through ICriticalNotifyCompletion, outside this awaiter's hierarchy.
   /// </summary>
   [Fact]
   public async Task FindReferencesAndCallers_UnsafeOnCompletedOfCriticalAwaiter_ListOnlyItsOwnAwait()
   {
      var lookup = AtCompilerInsertedCalls(36, 16);

      await AssertReferencesAsync(lookup, (CompilerInsertedCalls, 262, 7, ReferenceKind.Call));
      await AssertCallersInAsync(lookup, [("Method Await", CompilerInsertedCalls, 262, 7)]);
   }

   /// <summary>
   /// The loop over a List&lt;int&gt; disposes the list's own enumerator. The loop over an IEnumerable&lt;int&gt; disposes an
   /// IEnumerator&lt;int&gt;, which BoundaryEnumerator implements and BoundaryResource does not. The using statements of
   /// ImplicitCalls.cs, which find-references cascades to through IDisposable, dispose an ImplicitResource.
   /// </summary>
   [Theory]
   [InlineData("BoundaryResource")]
   [InlineData("BoundaryEnumerator")]
   [InlineData("BoundaryDerivedEnumerator")]
   public async Task FindReferencesAndCallers_DisposeOfForeach_ListOnlyTheLoopsThatCanCallIt(string type)
   {
      (int Line, int Column, (string Caller, string File, int Line, int Column)[] Loops) dispose = type switch
      {
         "BoundaryResource" => (9, 16, []),
         "BoundaryEnumerator" => (31, 24, [.. EnumeratorLoops]),
         "BoundaryDerivedEnumerator" => (38, 25, [.. EnumeratorLoops]),
         _ => throw new InvalidOperationException($"Unexpected type: {type}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedBoundaries), Line = dispose.Line, Column = dispose.Column };

      await AssertReferencesAsync(lookup, [.. dispose.Loops.Select(loop => (loop.File, loop.Line, loop.Column, ReferenceKind.Call))]);
      await AssertCallersInAsync(lookup, [.. dispose.Loops.Select(loop => (loop.Caller, loop.File, loop.Line, loop.Column))]);
   }

   /// <summary>
   /// The loops that can dispose a BoundaryEnumerator: its sequence's, the one over an IEnumerable&lt;int&gt;, and those of
   /// generic code over an IEnumerable&lt;T&gt; and over a collection type parameter.
   /// </summary>
   private static readonly (string Caller, string File, int Line, int Column)[] EnumeratorLoops =
   [
      ("Method Loops", CompilerInsertedBoundaries, 59, 7),
      ("Method Loops", CompilerInsertedBoundaries, 61, 7),
      ("Method Count", CompilerInsertedGenericReceivers, 40, 7),
      ("Method Sum", CompilerInsertedGenericReceivers, 49, 7),
   ];

   /// <summary>
   /// The accesses to a List&lt;int&gt; read List&lt;int&gt;.Count, another implementation of IReadOnlyCollection&lt;int&gt;.Count.
   /// </summary>
   [Fact]
   public async Task FindReferencesAndCallers_CountOfCollection_ListOnlyItsOwnAccesses()
   {
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedBoundaries), Line = 45, Column = 15 };

      await AssertReferencesAsync(
         lookup,
         (CompilerInsertedBoundaries, 69, 17, ReferenceKind.Read),
         (CompilerInsertedBoundaries, 69, 50, ReferenceKind.Read));
      await AssertCallersInAsync(
         lookup,
         [("Method Counts", CompilerInsertedBoundaries, 69, 17), ("Method Counts", CompilerInsertedBoundaries, 69, 50)]);
   }

   /// <summary>
   /// Each member is reached through an interface member, a pattern member on a struct, or an extension form. A loop
   /// counts when a value of its enumerator's static type can be an instance whose implementation is the member: an
   /// open generic or a variant enumerator, a class that re-implements the interface, a boxed struct, or a class that
   /// takes a default interface method. Other implementations of the interface do not count. See
   /// ReferenceSearch.ImplicitCallFilter.
   /// </summary>
   [Theory]
   [InlineData("DispatchGenericEnumerator.Dispose")]
   [InlineData("DispatchAsyncEnumerator.MoveNextAsync")]
   [InlineData("DispatchAsyncEnumerator.DisposeAsync")]
   [InlineData("DispatchStringEnumerator.Dispose")]
   [InlineData("DispatchBaseEnumerator.Dispose")]
   [InlineData("DispatchReimplementingEnumerator.Dispose")]
   [InlineData("DispatchStructEnumerator.Dispose")]
   [InlineData("IDispatchDisposable.Dispose")]
   [InlineData("DispatchList.Count")]
   [InlineData("DispatchSliceableExtensions.Slice")]
   [InlineData("DispatchPinnedExtensions.GetPinnableReference")]
   [InlineData("DispatchSpanEnumerator.Dispose")]
   [InlineData("DispatchExtendedSequenceExtensions.GetEnumerator")]
   [InlineData("DispatchBlockSequenceExtensions.GetEnumerator")]
   public async Task FindReferencesAndCallers_MemberReachedThroughInterfaceOrExtension_ListOnlyTheCallsThatCanRunIt(string member)
   {
      (int Line, int Column, (string Caller, string File, int Line, int Column, ReferenceKind Kind)[] Uses) reached = member switch
      {
         "DispatchGenericEnumerator.Dispose" => (19, 16, [("Method Loops", CompilerInsertedBoundaries, 61, 7, ReferenceKind.Call), ("Method Loops", CompilerInsertedDispatch, 199, 7, ReferenceKind.Call), ("Method Count", CompilerInsertedGenericReceivers, 40, 7, ReferenceKind.Call), ("Method Sum", CompilerInsertedGenericReceivers, 49, 7, ReferenceKind.Call), ("Method Rows", CompilerInsertedGenericReceivers, 85, 7, ReferenceKind.Call)]),
         "DispatchAsyncEnumerator.MoveNextAsync" => (28, 27, [("Method AsyncLoop", CompilerInsertedDispatch, 213, 7, ReferenceKind.Call)]),
         "DispatchAsyncEnumerator.DisposeAsync" => (30, 21, [("Method AsyncLoop", CompilerInsertedDispatch, 213, 7, ReferenceKind.Call)]),
         "DispatchStringEnumerator.Dispose" => (45, 16, [("Method Loops", CompilerInsertedDispatch, 199, 7, ReferenceKind.Call), ("Method Count", CompilerInsertedGenericReceivers, 40, 7, ReferenceKind.Call)]),
         "DispatchBaseEnumerator.Dispose" => (62, 16, [("Method Loops", CompilerInsertedBoundaries, 61, 7, ReferenceKind.Call), ("Method Loops", CompilerInsertedDispatch, 201, 7, ReferenceKind.Call), ("Method Count", CompilerInsertedGenericReceivers, 40, 7, ReferenceKind.Call), ("Method Sum", CompilerInsertedGenericReceivers, 49, 7, ReferenceKind.Call)]),
         "DispatchReimplementingEnumerator.Dispose" => (69, 21, [("Method Loops", CompilerInsertedBoundaries, 61, 7, ReferenceKind.Call), ("Method Loops", CompilerInsertedDispatch, 201, 7, ReferenceKind.Call), ("Method Count", CompilerInsertedGenericReceivers, 40, 7, ReferenceKind.Call), ("Method Sum", CompilerInsertedGenericReceivers, 49, 7, ReferenceKind.Call)]),
         "DispatchStructEnumerator.Dispose" => (91, 16, [("Method Loops", CompilerInsertedBoundaries, 61, 7, ReferenceKind.Call), ("Method Loops", CompilerInsertedDispatch, 203, 7, ReferenceKind.Call), ("Method Count", CompilerInsertedGenericReceivers, 40, 7, ReferenceKind.Call), ("Method Sum", CompilerInsertedGenericReceivers, 49, 7, ReferenceKind.Call)]),
         "IDispatchDisposable.Dispose" => (103, 21, [("Method Loops", CompilerInsertedBoundaries, 61, 7, ReferenceKind.Call), ("Method Loops", CompilerInsertedDispatch, 205, 7, ReferenceKind.Call), ("Method Count", CompilerInsertedGenericReceivers, 40, 7, ReferenceKind.Call), ("Method Sum", CompilerInsertedGenericReceivers, 49, 7, ReferenceKind.Call)]),
         "DispatchList.Count" => (128, 15, [("Method Lists", CompilerInsertedDispatch, 219, 14, ReferenceKind.Read), ("Method Lists", CompilerInsertedDispatch, 219, 52, ReferenceKind.Read)]),
         "DispatchSliceableExtensions.Slice" => (146, 36, [("Method Extended", CompilerInsertedDispatch, 223, 28, ReferenceKind.Call)]),
         "DispatchPinnedExtensions.GetPinnableReference" => (158, 22, [("Method Extended", CompilerInsertedDispatch, 228, 27, ReferenceKind.Call)]),
         "DispatchSpanEnumerator.Dispose" => (168, 16, [("Method Extended", CompilerInsertedDispatch, 224, 7, ReferenceKind.Call), ("Method Extended", CompilerInsertedDispatch, 226, 7, ReferenceKind.Call)]),
         "DispatchExtendedSequenceExtensions.GetEnumerator" => (179, 41, [("Method Extended", CompilerInsertedDispatch, 224, 7, ReferenceKind.Call)]),
         "DispatchBlockSequenceExtensions.GetEnumerator" => (190, 37, [("Method Extended", CompilerInsertedDispatch, 226, 7, ReferenceKind.Call)]),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedDispatch), Line = reached.Line, Column = reached.Column };

      await AssertReferencesAsync(lookup, [.. reached.Uses.Select(use => (use.File, use.Line, use.Column, use.Kind))]);
      await AssertCallersInAsync(lookup, [.. reached.Uses.Select(use => (use.Caller, use.File, use.Line, use.Column))]);
   }

   /// <summary>
   /// The loops of generic code dispose an IEnumerator&lt;T&gt; of the method's own T, or the IEnumerator&lt;int&gt; of a
   /// collection type parameter. The using disposes a value of a type parameter whose constraint GenericReceiverResource
   /// meets and the enumerator does not. The loop over an IEnumerable&lt;T[]&gt; disposes an IEnumerator&lt;T[]&gt;, which an
   /// IEnumerator&lt;int[]&gt; can be, as it can be the covariant IEnumerator&lt;object&gt; of
   /// CompilerInsertedDispatch.cs. Find-references reports MoveNext and the using itself.
   /// </summary>
   [Theory]
   [InlineData("GenericReceiverEnumerator.Dispose")]
   [InlineData("GenericReceiverEnumerator.MoveNext")]
   [InlineData("GenericReceiverResource.Dispose")]
   [InlineData("ArrayReceiverEnumerator.Dispose")]
   public async Task FindReferences_MemberCalledFromGenericCode_ListsTheCallsOnTypeParameters(string member)
   {
      (int Line, int Column, (string File, int Line, int Column)[] Uses) called = member switch
      {
         "GenericReceiverEnumerator.Dispose" or "GenericReceiverEnumerator.MoveNext" =>
         (
            member.EndsWith("Dispose", StringComparison.Ordinal) ? 19 : 13,
            16,
            [(CompilerInsertedGenericReceivers, 40, 7), (CompilerInsertedGenericReceivers, 49, 7), (CompilerInsertedBoundaries, 61, 7)]
         ),
         "ArrayReceiverEnumerator.Dispose" =>
         (
            75,
            16,
            [(CompilerInsertedDispatch, 199, 7), (CompilerInsertedGenericReceivers, 40, 7), (CompilerInsertedGenericReceivers, 85, 7)]
         ),
         "GenericReceiverResource.Dispose" => (30, 16, [(CompilerInsertedGenericReceivers, 57, 7)]),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };

      await AssertReferencesAsync(
         new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedGenericReceivers), Line = called.Line, Column = called.Column },
         [.. called.Uses.Select(use => (use.File, use.Line, use.Column, ReferenceKind.Call))]);
   }

   /// <summary>
   /// Code that names Invoke calls it explicitly. Find-references also cascades from Invoke to the delegate type.
   /// </summary>
   [Fact]
   public async Task FindReferencesAndCallers_DelegateInvoke_ListTheInvocationThatOmitsTheName()
   {
      var lookup = new LookupByName { Name = "InsertedDelegate.Invoke" };

      await AssertReferencesAsync(
         lookup,
         (CompilerInsertedCalls, 353, 27, ReferenceKind.Read),
         (CompilerInsertedCalls, 353, 65, ReferenceKind.Call),
         (CompilerInsertedCalls, 353, 80, ReferenceKind.Call));
      await AssertCallersInAsync(
         lookup,
         [("Method Call", CompilerInsertedCalls, 353, 65), ("Method Call", CompilerInsertedCalls, 353, 80)]);
   }

   /// <summary>
   /// The static method that the compiler emits for a member of a generic extension block has the calls of the member.
   /// Find-references on the method finds them through the other target's copy when both targets load, but not on one
   /// target, so each case also runs on the net10.0 project alone.
   /// </summary>
   [Theory]
   [InlineData("CallGenericBoxExtensions", "Deconstruct", false)]
   [InlineData("CallGenericBoxExtensions", "Deconstruct", true)]
   [InlineData("InsertedGenericAwaitableExtensions", "GetAwaiter", false)]
   [InlineData("InsertedGenericAwaitableExtensions", "GetAwaiter", true)]
   [InlineData("InsertedGenericQueryExtensions", "Where", false)]
   [InlineData("InsertedGenericQueryExtensions", "Where", true)]
   public async Task FindCallersAndReferences_GenericExtensionBlockImplementationMethod_ListTheCallsOfTheMember(
      string holder, string name, bool singleTarget)
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      if (singleTarget)
         solution = solution.RemoveProject(Assert.Single(solution.Projects, project => project.Name.EndsWith("(net11.0)", StringComparison.Ordinal)).Id);

      var compilation = await solution.Projects.First().GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var extensions = compilation.GetTypeByMetadataName($"ReferenceSearchTestProject.{holder}")
         ?? throw new InvalidOperationException($"The fixture declares {holder}");
      var implementation = Assert.Single(extensions.GetMembers(name).OfType<IMethodSymbol>());
      var member = Assert.Single(extensions.GetTypeMembers().SelectMany(block => block.GetMembers(name)).OfType<IMethodSymbol>());
      Assert.Equal(implementation, member.AssociatedExtensionImplementation?.OriginalDefinition, SymbolEqualityComparer.Default);

      foreach (var searched in new[] { implementation, member })
      {
         var callers = await ReferenceSearch.FindCallersAsync(searched, solution, CT);
         var references = await ReferenceSearch.FindReferencesAsync(searched, solution, CT);

         Assert.Equal(GenericBlockCalls(name), callers.SelectMany(caller => caller.Locations).Select(PositionInFile).Order());
         Assert.Equal(GenericBlockCalls(name), references.Select(reference => PositionInFile(reference.Location)).Order());
      }
   }

   private static (string File, int Line, int Column)[] GenericBlockCalls(string name) => name switch
   {
      "Deconstruct" =>
      [
         (GenericBlockDeconstruction, 26, 7),
         (GenericBlockDeconstruction, 33, 16),
         (GenericBlockDeconstruction, 38, 66),
         (GenericBlockDeconstruction, 42, 11),
         (GenericBlockDeconstruction, 43, 32),
      ],
      "GetAwaiter" => [(CompilerInsertedCalls, 263, 22)],
      "Where" => [(CompilerInsertedCalls, 322, 48)],
      _ => throw new InvalidOperationException($"Unexpected member: {name}"),
   };

   [Fact]
   public async Task FindReferences_GenericExtensionBlockDeconstruct_ReportsEveryCallAsCall()
   {
      await AssertReferencesAsync(
         new LookupByPosition { FilePath = _fixture.GetPath(GenericBlockDeconstruction), Line = 14, Column = 19 },
         [.. GenericBlockCalls("Deconstruct").Select(call => (call.File, call.Line, call.Column, ReferenceKind.Call))]);
   }

   private static (string File, int Line, int Column) PositionInFile(Location location)
   {
      var start = location.GetLineSpan();
      return (Path.GetFileName(start.Path), start.StartLinePosition.Line + 1, start.StartLinePosition.Character + 1);
   }

   private LookupByPosition AtCompilerInsertedCalls(int line, int column) =>
      new() { FilePath = _fixture.GetPath(CompilerInsertedCalls), Line = line, Column = column };

   /// <summary>
   /// Asserts each caller as its kind and name, then the use.
   /// </summary>
   private async Task AssertCallersInAsync(SymbolLookup lookup, (string Caller, string File, int Line, int Column)[] expected)
   {
      var tool = new FindCallersTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace));

      var result = await tool.FindCallersAsync(lookup, maxResults: 100, cancellationToken: CT);

      var callers = result.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers");
      Assert.Equal(
         expected.OrderBy(c => c.File, StringComparer.Ordinal).ThenBy(c => c.Line).ThenBy(c => c.Column),
         callers.Select(c => (Describe(c.CallingSymbol), c.Location.FilePath, c.Location.Line, c.Location.Column))
            .OrderBy(c => c.FilePath, StringComparer.Ordinal).ThenBy(c => c.Line).ThenBy(c => c.Column));
      Assert.Equal(expected.Length, result.Data.TotalCallers);
   }

   private static (int Line, int Column) Position(Location location)
   {
      var start = location.GetLineSpan().StartLinePosition;
      return (start.Line + 1, start.Character + 1);
   }

   private SymbolLookup DeconstructLookup(string type)
   {
      if (type == "CallRecord")
         return new LookupByName { Name = "CallRecord.Deconstruct" };

      var (line, column) = type switch
      {
         "CallPair" => (20, 16),
         "CallExtended" => (172, 23),
         "CallBlock" => (255, 19),
         "ICallSource" => (330, 9),
         "CallSource" => (335, 16),
         "CallBase" => (344, 24),
         "CallDerived" => (353, 25),
         _ => throw new InvalidOperationException($"Unexpected type: {type}"),
      };
      return new LookupByPosition { FilePath = _fixture.GetPath(DeconstructionCalls), Line = line, Column = column };
   }

   private static (string Caller, int Line, int Column)[] ExpectedDeconstructions(string type) => type switch
   {
      "CallPair" =>
      [
         ("Field FieldPattern", 35, 61),
         ("Property PropertyPattern", 37, 45),
         ("Method Positional", 39, 61),
         ("Method Untyped", 41, 51),
         ("Method VarPattern", 43, 58),
         ("Method NestedPositional", 45, 78),
         ("Method NestedVar", 47, 66),
         ("Method Switch", 49, 63),
         ("Method Lambda", 51, 70),
         ("Method Declaration", 55, 7),
         ("Method Typed", 61, 7),
         ("Method Existing", 69, 7),
         ("Method NestedAssignment", 75, 7),
         ("Method Loop", 82, 16),
         ("Method TypedLoop", 90, 16),
      ],
      "CallRecord" =>
      [
         ("Field FieldPattern", 102, 61),
         ("Property PropertyPattern", 104, 45),
         ("Method Positional", 106, 63),
         ("Method Untyped", 108, 53),
         ("Method VarPattern", 110, 60),
         ("Method NestedPositional", 112, 82),
         ("Method NestedVar", 114, 68),
         ("Method Switch", 116, 65),
         ("Method Lambda", 118, 72),
         ("Method Declaration", 122, 7),
         ("Method Typed", 128, 7),
         ("Method Existing", 136, 7),
         ("Method NestedAssignment", 142, 7),
         ("Method Loop", 149, 16),
         ("Method TypedLoop", 157, 16),
      ],
      "CallExtended" =>
      [
         ("Field FieldPattern", 183, 61),
         ("Property PropertyPattern", 185, 45),
         ("Method Positional", 187, 65),
         ("Method Untyped", 189, 55),
         ("Method VarPattern", 191, 62),
         ("Method NestedPositional", 193, 86),
         ("Method NestedVar", 195, 70),
         ("Method Switch", 197, 67),
         ("Method Lambda", 199, 74),
         ("Method Declaration", 203, 7),
         ("Method Typed", 209, 7),
         ("Method Existing", 217, 7),
         ("Method NestedAssignment", 223, 7),
         ("Method Loop", 230, 16),
         ("Method TypedLoop", 238, 16),
      ],
      "CallBlock" =>
      [
         ("Field FieldPattern", 267, 61),
         ("Property PropertyPattern", 269, 45),
         ("Method Positional", 271, 62),
         ("Method Untyped", 273, 52),
         ("Method VarPattern", 275, 59),
         ("Method NestedPositional", 277, 80),
         ("Method NestedVar", 279, 67),
         ("Method Switch", 281, 64),
         ("Method Lambda", 283, 71),
         ("Method Declaration", 287, 7),
         ("Method Typed", 293, 7),
         ("Method Existing", 301, 7),
         ("Method NestedAssignment", 307, 7),
         ("Method Loop", 314, 16),
         ("Method TypedLoop", 322, 16),
      ],
      _ => throw new InvalidOperationException($"Unexpected type: {type}"),
   };

   private static (string Caller, int Line, int Column) HierarchyUse(string member) => member switch
   {
      "ViaInterface" => ("Method ViaInterface", 371, 69),
      "ViaImplementation" => ("Method ViaImplementation", 373, 73),
      "ViaBase" => ("Method ViaBase", 375, 59),
      "ViaDerived" => ("Method ViaDerived", 377, 65),
      "ViaSibling" => ("Method ViaSibling", 379, 65),
      "ViaSiblingAssignment" => ("Method Assignment", 386, 7),
      _ => throw new InvalidOperationException($"Unexpected member: {member}"),
   };

   /// <summary>
   /// Asserts each caller as its kind and name, then the use, all in DeconstructionCalls.cs.
   /// </summary>
   private async Task AssertCallersAsync(SymbolLookup lookup, (string Caller, int Line, int Column)[] expected)
   {
      var tool = new FindCallersTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace));

      var result = await tool.FindCallersAsync(lookup, maxResults: 100, cancellationToken: CT);

      var callers = (result.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers"))
         .OrderBy(c => c.Location.Line).ThenBy(c => c.Location.Column)
         .ToList();
      Assert.All(callers, c => Assert.Equal(DeconstructionCalls, c.Location.FilePath));
      Assert.Equal(expected, callers.Select(c => (Describe(c.CallingSymbol), c.Location.Line, c.Location.Column)));
      Assert.Equal(expected.Length, result.Data.TotalCallers);
   }

   private static string Describe(SymbolResponse? symbol) =>
      symbol is null ? "(top-level statements)" : $"{symbol.GetType().Name.Replace("SymbolResponse", "")} {symbol.Name}";

   private async Task AssertReferencesAsync(SymbolLookup lookup, params (string File, int Line, int Column, ReferenceKind Kind)[] expected)
   {
      var tool = new FindReferencesTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace));

      var result = await tool.FindReferencesAsync(lookup, maxResults: 100, cancellationToken: CT);

      Assert.Equal(
         expected.Select(e => new ReferenceInfo { FilePath = e.File, Line = e.Line, Column = e.Column, Kind = e.Kind })
            .OrderBy(r => r.FilePath, StringComparer.Ordinal).ThenBy(r => r.Line).ThenBy(r => r.Column),
         (result.Data.References ?? throw new InvalidOperationException("Compact verbosity lists references"))
            .OrderBy(r => r.FilePath, StringComparer.Ordinal).ThenBy(r => r.Line).ThenBy(r => r.Column));
      Assert.Equal(expected.Length, result.Data.TotalReferences);
   }
}
