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
   private const string CompilerInsertedTuples = "CompilerInsertedTuples.cs";
   private const string CompilerInsertedCollections = "CompilerInsertedCollections.cs";
   private const string CompilerInsertedBuilders = "CompilerInsertedBuilders.cs";
   private const string CompilerInsertedSpanMembers = "CompilerInsertedSpanMembers.cs";
   private const string CompilerInsertedImplicitParams = "CompilerInsertedImplicitParams.cs";
   private const string CompilerInsertedInheritedAdd = "CompilerInsertedInheritedAdd.cs";
   private const string CompilerInsertedOperators = "CompilerInsertedOperators.cs";
   private const string CompilerInsertedSpreads = "CompilerInsertedSpreads.cs";
   private const string CompilerInsertedSpreadInitializers = "CompilerInsertedSpreadInitializers.cs";
   private const string CompilerInsertedSpreadConversions = "CompilerInsertedSpreadConversions.cs";
   private const string CompilerInsertedAnonymousSpreads = "CompilerInsertedAnonymousSpreads.cs";
   private const string CompilerInsertedAnonymousCollections = "CompilerInsertedAnonymousCollections.cs";
   private const string CompilerInsertedAnonymousContexts = "CompilerInsertedAnonymousContexts.cs";
   private const string CompilerInsertedAnonymousParams = "CompilerInsertedAnonymousParams.cs";
   private const string OutgoingCallsParity = "OutgoingCallsParity.cs";

   /// <summary>
   /// The foreach loops, spreads and usings of the fixture project that dispose through IDisposable.Dispose.
   /// </summary>
   /// <remarks>
   /// find_callers lists each under every Dispose that implements IDisposable.Dispose, as it lists a written call
   /// through it. find_references lists only those whose receiver can run the searched member until dotlens-nt9s.
   /// </remarks>
   private static readonly (string Caller, string File, int Line, int Column)[] DisposeThroughInterfaceSites =
   [
      ("Method Fill", CompilerInsertedAnonymousCollections, 135, 56),
      ("Method Fill", CompilerInsertedAnonymousCollections, 137, 49),
      ("Method Fill", CompilerInsertedAnonymousContexts, 85, 52),
      ("Method Fill", CompilerInsertedAnonymousContexts, 86, 51),
      ("Method Loops", CompilerInsertedBoundaries, 59, 7),
      ("Method Loops", CompilerInsertedBoundaries, 61, 7),
      ("Method Loops", CompilerInsertedBoundaries, 63, 7),
      ("Method Loops", CompilerInsertedDispatch, 199, 7),
      ("Method Loops", CompilerInsertedDispatch, 201, 7),
      ("Method Loops", CompilerInsertedDispatch, 203, 7),
      ("Method Loops", CompilerInsertedDispatch, 205, 7),
      ("Method Count", CompilerInsertedGenericReceivers, 40, 7),
      ("Method Sum", CompilerInsertedGenericReceivers, 49, 7),
      ("Method Release", CompilerInsertedGenericReceivers, 57, 7),
      ("Method Rows", CompilerInsertedGenericReceivers, 85, 7),
      ("Method ToList", CompilerInsertedSpreadConversions, 65, 64),
      ("Method FromSpan", CompilerInsertedSpreadConversions, 90, 70),
      ("Field Initial", CompilerInsertedSpreads, 79, 45),
      ("Method ToArray", CompilerInsertedSpreads, 81, 59),
      ("Method ToImmutable", CompilerInsertedSpreads, 85, 79),
      ("Method FromSources", CompilerInsertedSpreads, 87, 98),
      ("Method FromSources", CompilerInsertedSpreads, 87, 109),
      ("Method Later", CompilerInsertedSpreads, 89, 69),
      ("Method Constrained", CompilerInsertedSpreads, 91, 77),
      ("Method GenericRelease", OutgoingCallsParity, 328, 7),
      ("Method Library", OutgoingCallsParity, 412, 7),
      ("Method NoEnumerator", OutgoingCallsParity, 537, 7),
      ("Method OneEnumerator", OutgoingCallsParity, 544, 7),
      ("Method TwoEnumerators", OutgoingCallsParity, 551, 7),
      ("Method ClassAndInterface", OutgoingCallsParity, 848, 7),
      ("Method StructAndInterface", OutgoingCallsParity, 856, 7),
      ("Method InterfaceOnly", OutgoingCallsParity, 864, 7),
      ("Method IntFeed", OutgoingCallsParity, 878, 7),
      ("Method StringFeed", OutgoingCallsParity, 885, 7),
   ];

   /// <summary>
   /// The awaits of the fixture project whose awaiter's OnCompleted the builder calls through INotifyCompletion. find_callers
   /// lists each under every OnCompleted that implements INotifyCompletion.OnCompleted, and find_references lists
   /// only those of the searched awaiter until dotlens-nt9s.
   /// </summary>
   private static readonly (string Caller, string File, int Line, int Column)[] OnCompletedThroughInterfaceSites =
   [
      ("Method Plain", CompilerInsertedBuilders, 145, 7),
      ("Method Nested", CompilerInsertedBuilders, 163, 44),
      ("Method Nested", CompilerInsertedBuilders, 164, 108),
      ("Method Enclosing", CompilerInsertedBuilders, 174, 38),
      ("Method Await", CompilerInsertedCalls, 261, 19),
      ("Method Await", CompilerInsertedCalls, 263, 22),
      ("Method Loop", CompilerInsertedCalls, 268, 7),
      ("Method Loop", CompilerInsertedCalls, 272, 7),
      ("Method Loop", CompilerInsertedCalls, 276, 7),
      ("Method Await", ImplicitCalls, 82, 72),
      ("Method Await", OutgoingCallsParity, 301, 70),
      ("Method AsyncLoop", OutgoingCallsParity, 306, 7),
      ("Method Built", OutgoingCallsParity, 382, 7),
   ];

   /// <summary>
   /// The awaits of the fixture project whose awaiter's UnsafeOnCompleted the builder calls through
   /// ICriticalNotifyCompletion, listed as <see cref="OnCompletedThroughInterfaceSites"/> are.
   /// </summary>
   private static readonly (string Caller, string File, int Line, int Column)[] UnsafeOnCompletedThroughInterfaceSites =
   [
      ("Method Plain", CompilerInsertedBuilders, 146, 7),
      ("Method Generic", CompilerInsertedBuilders, 151, 7),
      ("Method Overridden", CompilerInsertedBuilders, 158, 7),
      ("Method Local", CompilerInsertedBuilders, 169, 34),
      ("Method Enclosing", CompilerInsertedBuilders, 175, 7),
      ("Method Await", CompilerInsertedCalls, 262, 7),
      ("Method Release", CompilerInsertedCalls, 290, 7),
      ("Method Release", CompilerInsertedCalls, 294, 7),
      ("Method AsyncLoop", CompilerInsertedDispatch, 213, 7),
      ("Method Fire", CompilerInsertedSpanMembers, 48, 7),
      ("Method Nested", CompilerInsertedSpanMembers, 53, 88),
      ("Method Local", CompilerInsertedSpanMembers, 58, 29),
      ("Method Stream", CompilerInsertedSpanMembers, 64, 7),
      ("Method AsyncRelease", OutgoingCallsParity, 313, 7),
      ("Method Library", OutgoingCallsParity, 411, 7),
   ];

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
   /// Find-references cascades from CallDerived.Deconstruct through CallBase.Deconstruct to the sibling override, so it
   /// lists the sibling's deconstruction assignment, which Roslyn's reference search reports. It leaves out the
   /// sibling's positional pattern, an inserted call, until dotlens-nt9s.
   /// </summary>
   [Theory]
   [InlineData("ICallSource", new[] { "ViaInterface", "ViaImplementation" })]
   [InlineData("CallSource", new[] { "ViaInterface", "ViaImplementation" })]
   [InlineData("CallBase", new[] { "ViaBase", "ViaDerived", "ViaSibling", "ViaSiblingAssignment" })]
   [InlineData("CallDerived", new[] { "ViaBase", "ViaDerived", "ViaSiblingAssignment" })]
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

      // The await foreach of AsyncLoop disposes through IAsyncDisposable.DisposeAsync, which the hidden resource implements.
      (string Caller, string File, int Line, int Column)[] throughInterface =
         member == "InsertedHiddenAsyncResource.DisposeAsync" ? [("Method AsyncLoop", CompilerInsertedDispatch, 213, 7)] : [];

      await AssertReferencesAsync(lookup, [.. inserted.Uses.Select(use => (CompilerInsertedCalls, use.Line, use.Column, use.Kind))]);
      await AssertCallersInAsync(lookup, [.. inserted.Uses.Select(use => (use.Caller, CompilerInsertedCalls, use.Line, use.Column)), .. throughInterface]);
   }

   /// <summary>
   /// Find-references cascades through INotifyCompletion to the OnCompleted of every awaiter, but the awaits of other
   /// awaiters do not count. The critical awaiter's awaits call UnsafeOnCompleted, so its OnCompleted has no use.
   /// find_callers lists every await through INotifyCompletion.OnCompleted, see <see cref="OnCompletedThroughInterfaceSites"/>.
   /// </summary>
   [Theory]
   [InlineData("InsertedAwaiter")]
   [InlineData("InsertedCriticalAwaiter")]
   public async Task FindReferencesAndCallers_OnCompletedOfAwaiter_FindReferencesListsOnlyTheAwaitsOfThatAwaiter(string awaiter)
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
      await AssertCallersInAsync(onCompleted.Lookup, OnCompletedThroughInterfaceSites);
   }

   /// <summary>
   /// The await usings await a ValueTask, which binds to the UnsafeOnCompleted of a framework awaiter that
   /// find-references cascades to through ICriticalNotifyCompletion, outside this awaiter's hierarchy. find_callers
   /// lists every await through ICriticalNotifyCompletion.UnsafeOnCompleted, see
   /// <see cref="UnsafeOnCompletedThroughInterfaceSites"/>.
   /// </summary>
   [Fact]
   public async Task FindReferencesAndCallers_UnsafeOnCompletedOfCriticalAwaiter_FindReferencesListsOnlyItsOwnAwait()
   {
      var lookup = AtCompilerInsertedCalls(36, 16);

      await AssertReferencesAsync(lookup, (CompilerInsertedCalls, 262, 7, ReferenceKind.Call));
      await AssertCallersInAsync(lookup, UnsafeOnCompletedThroughInterfaceSites);
   }

   /// <summary>
   /// The loop over a List&lt;int&gt; disposes the list's own enumerator. The loop over an IEnumerable&lt;int&gt; disposes an
   /// IEnumerator&lt;int&gt;, which BoundaryEnumerator implements and BoundaryResource does not. The using statements of
   /// ImplicitCalls.cs, which find-references cascades to through IDisposable, dispose an ImplicitResource. find_callers
   /// lists every loop, spread and using through IDisposable.Dispose, see <see cref="DisposeThroughInterfaceSites"/>.
   /// </summary>
   [Theory]
   [InlineData("BoundaryResource")]
   [InlineData("BoundaryEnumerator")]
   [InlineData("BoundaryDerivedEnumerator")]
   public async Task FindReferencesAndCallers_DisposeOfForeach_FindReferencesListsOnlyTheLoopsThatCanCallIt(string type)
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
      await AssertCallersInAsync(lookup, DisposeThroughInterfaceSites);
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
   /// find_callers also lists the reads of IReadOnlyCollection&lt;T&gt;.Count in CompilerInsertedDispatch.cs, as it lists a
   /// written call through the interface member, and find_references leaves them out until dotlens-nt9s.
   /// </summary>
   [Fact]
   public async Task FindReferencesAndCallers_CountOfCollection_FindReferencesListsOnlyItsOwnAccesses()
   {
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedBoundaries), Line = 45, Column = 15 };

      await AssertReferencesAsync(
         lookup,
         (CompilerInsertedBoundaries, 69, 17, ReferenceKind.Read),
         (CompilerInsertedBoundaries, 69, 50, ReferenceKind.Read));
      await AssertCallersInAsync(
         lookup,
         [
            ("Method Counts", CompilerInsertedBoundaries, 69, 17),
            ("Method Counts", CompilerInsertedBoundaries, 69, 50),
            ("Method Lists", CompilerInsertedDispatch, 219, 14),
            ("Method Lists", CompilerInsertedDispatch, 219, 26),
            ("Method Lists", CompilerInsertedDispatch, 219, 52),
            ("Method Lists", CompilerInsertedDispatch, 219, 81),
         ]);
   }

   /// <summary>
   /// Each member is reached through an interface member, a pattern member on a struct, or an extension form. A loop
   /// counts when a value of its enumerator's static type can be an instance whose implementation is the member: an
   /// open generic or a variant enumerator, a class that re-implements the interface, a boxed struct, or a class that
   /// takes a default interface method. Other implementations of the interface do not count for find_references, see
   /// ReferenceSearch.DispatchFilter. find_callers lists each call through an interface member that the member
   /// implements, as it lists a written call, until dotlens-nt9s gives find_references the same rule.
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
   public async Task FindReferencesAndCallers_MemberReachedThroughInterfaceOrExtension_FindReferencesListsOnlyTheCallsThatCanRunIt(string member)
   {
      (int Line, int Column, (string Caller, string File, int Line, int Column, ReferenceKind Kind)[] Uses) reached = member switch
      {
         "DispatchGenericEnumerator.Dispose" => (19, 16, [("Method Fill", CompilerInsertedAnonymousCollections, 137, 49, ReferenceKind.Call), ("Method Loops", CompilerInsertedBoundaries, 61, 7, ReferenceKind.Call), ("Method Loops", CompilerInsertedDispatch, 199, 7, ReferenceKind.Call), ("Method Count", CompilerInsertedGenericReceivers, 40, 7, ReferenceKind.Call), ("Method Sum", CompilerInsertedGenericReceivers, 49, 7, ReferenceKind.Call), ("Method Rows", CompilerInsertedGenericReceivers, 85, 7, ReferenceKind.Call)]),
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
      (string Caller, string File, int Line, int Column)[] callerSites = member switch
      {
         "DispatchGenericEnumerator.Dispose" or "DispatchStringEnumerator.Dispose" or "DispatchBaseEnumerator.Dispose"
            or "DispatchReimplementingEnumerator.Dispose" or "DispatchStructEnumerator.Dispose" or "IDispatchDisposable.Dispose" => DisposeThroughInterfaceSites,
         "DispatchAsyncEnumerator.DisposeAsync" => [("Method Release", CompilerInsertedCalls, 294, 7), ("Method AsyncLoop", CompilerInsertedDispatch, 213, 7)],
         "DispatchList.Count" =>
         [
            ("Method Lists", CompilerInsertedDispatch, 219, 14),
            ("Method Lists", CompilerInsertedDispatch, 219, 26),
            ("Method Lists", CompilerInsertedDispatch, 219, 52),
            ("Method Lists", CompilerInsertedDispatch, 219, 81),
         ],
         _ => [.. reached.Uses.Select(use => (use.Caller, use.File, use.Line, use.Column))],
      };

      await AssertReferencesAsync(lookup, [.. reached.Uses.Select(use => (use.File, use.Line, use.Column, use.Kind))]);
      await AssertCallersInAsync(lookup, callerSites);
   }

   /// <summary>
   /// The loops of generic code dispose an IEnumerator&lt;T&gt; of the method's own T, or the IEnumerator&lt;int&gt; of a
   /// collection type parameter. The using disposes a value of a type parameter whose constraint GenericReceiverResource
   /// meets and the enumerator does not. The loop over an IEnumerable&lt;T[]&gt; disposes an IEnumerator&lt;T[]&gt;, which an
   /// IEnumerator&lt;int[]&gt; can be, as it can be the covariant IEnumerator&lt;object&gt; of
   /// CompilerInsertedDispatch.cs. Find-references reports the using itself, and MoveNext at every loop of the project
   /// whose MoveNext binds to IEnumerator.MoveNext. find_references lists the Dispose of a loop, an inserted call, only
   /// where its receiver can run the searched member until dotlens-nt9s.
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
         "GenericReceiverEnumerator.Dispose" =>
         (19, 16, [(CompilerInsertedGenericReceivers, 40, 7), (CompilerInsertedGenericReceivers, 49, 7), (CompilerInsertedBoundaries, 61, 7)]),
         "GenericReceiverEnumerator.MoveNext" =>
         (
            13,
            16,
            [
               (CompilerInsertedBoundaries, 61, 7),
               (CompilerInsertedCalls, 301, 7),
               (CompilerInsertedDispatch, 199, 7),
               (CompilerInsertedGenericReceivers, 40, 7),
               (CompilerInsertedGenericReceivers, 49, 7),
               (CompilerInsertedGenericReceivers, 85, 7),
               (CompilerInsertedSpreadInitializers, 37, 60),
               (CompilerInsertedSpreadInitializers, 39, 90),
               (CompilerInsertedSpreadInitializers, 41, 61),
               (CompilerInsertedTuples, 89, 7),
               (CompilerInsertedTuples, 93, 7),
               (OutgoingCallsParity, 537, 7),
               (OutgoingCallsParity, 544, 7),
               (OutgoingCallsParity, 551, 7),
               (OutgoingCallsParity, 878, 7),
               (OutgoingCallsParity, 885, 7),
            ]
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

   /// <summary>
   /// Each operator is one that a tuple conversion calls for an element, or that a tuple equality calls for a pair
   /// of elements or for the result of a pair. A tuple literal converts each element itself, so its conversions sit
   /// at the elements.
   /// </summary>
   [Theory]
   [InlineData("implicit operator TupleElement")]
   [InlineData("explicit operator TupleCastElement")]
   [InlineData("TupleCompared.operator ==")]
   [InlineData("TupleCompared.operator !=")]
   [InlineData("implicit operator TupleCompared")]
   [InlineData("TupleComparedValue.operator ==")]
   [InlineData("TupleTruth.operator ==")]
   [InlineData("TupleTruth.operator false")]
   [InlineData("TupleTruth.operator !=")]
   [InlineData("TupleTruth.operator true")]
   [InlineData("TupleBooleanCompared.operator ==")]
   [InlineData("implicit operator bool")]
   public async Task FindReferencesAndCallers_OperatorOfTupleElement_ListEachInsertedCall(string member)
   {
      (int Line, int Column, (string Caller, int Line, int Column, ReferenceKind Kind)[] Uses) inserted = member switch
      {
         "implicit operator TupleElement" => (7, 27, [("Method Convert", 74, 44, ReferenceKind.Call), ("Method Convert", 75, 59, ReferenceKind.Call), ("Method Convert", 76, 46, ReferenceKind.Call), ("Method Convert", 77, 15, ReferenceKind.Call), ("Method Convert", 78, 12, ReferenceKind.Call), ("Method Convert", 79, 14, ReferenceKind.Call), ("Method Split", 88, 37, ReferenceKind.Call), ("Method Split", 89, 45, ReferenceKind.Call), ("Method Split", 93, 46, ReferenceKind.Call), ("Method Literal", 98, 61, ReferenceKind.Call), ("Method Literal", 98, 64, ReferenceKind.Call)]),
         "explicit operator TupleCastElement" => (12, 27, [("Method Cast", 100, 80, ReferenceKind.Call)]),
         "TupleCompared.operator ==" => (17, 23, [("Method Equal", 105, 112, ReferenceKind.Call), ("Method Nested", 109, 107, ReferenceKind.Call), ("Method Literal", 111, 66, ReferenceKind.Call), ("Method Defaulted", 113, 68, ReferenceKind.Call), ("Method Converted", 115, 86, ReferenceKind.Call)]),
         "TupleCompared.operator !=" => (19, 23, [("Method NotEqual", 107, 95, ReferenceKind.Call)]),
         "implicit operator TupleCompared" => (21, 27, [("Method Converted", 115, 89, ReferenceKind.Call)]),
         "TupleComparedValue.operator ==" => (30, 23, [("Method Nullable", 117, 107, ReferenceKind.Call), ("Method Lifted", 119, 104, ReferenceKind.Call)]),
         "TupleTruth.operator ==" => (41, 29, [("Method Truth", 123, 86, ReferenceKind.Call)]),
         "TupleTruth.operator false" => (47, 32, [("Method Truth", 123, 86, ReferenceKind.Call)]),
         "TupleTruth.operator !=" => (43, 29, [("Method Untruth", 125, 88, ReferenceKind.Call)]),
         "TupleTruth.operator true" => (45, 32, [("Method Untruth", 125, 88, ReferenceKind.Call)]),
         "TupleBooleanCompared.operator ==" => (56, 31, [("Method Boolean", 127, 108, ReferenceKind.Call)]),
         "implicit operator bool" => (67, 27, [("Method Boolean", 127, 108, ReferenceKind.Call)]),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedTuples), Line = inserted.Line, Column = inserted.Column };

      await AssertReferencesAsync(lookup, [.. inserted.Uses.Select(use => (CompilerInsertedTuples, use.Line, use.Column, use.Kind))]);
      await AssertCallersInAsync(lookup, [.. inserted.Uses.Select(use => (use.Caller, CompilerInsertedTuples, use.Line, use.Column))]);
   }

   /// <summary>
   /// Each member is the Add that a collection expression calls for an element or a spread, or the constructor or the
   /// builder method that a params collection calls at the call site. Find-references reports the constructor and the
   /// builder method of a collection expression with brackets itself. An Add through an interface reaches only the
   /// implementations that the collection type can hold, see ReferenceSearch.DispatchFilter.
   /// </summary>
   [Theory]
   [InlineData("CollectedItems()")]
   [InlineData("CollectedItems.Add(short)")]
   [InlineData("CollectedItems.Add(long)")]
   [InlineData("ExtendedItemsExtensions.Add")]
   [InlineData("BlockItemsExtensions.Add")]
   [InlineData("ICollectedItems.Add")]
   [InlineData("CollectedImplementation.Add")]
   [InlineData("OtherCollectedImplementation.Add")]
   [InlineData("BuiltItemsBuilder.Create")]
   public async Task FindReferencesAndCallers_MemberThatACollectionExpressionCalls_ListEachInsertedCall(string member)
   {
      (int Line, int Column, (string Caller, int Line, int Column, ReferenceKind Kind)[] Uses) inserted = member switch
      {
         "CollectedItems()" => (10, 11, [("Constructor .ctor", 103, 56, ReferenceKind.Call), ("Field Seeded", 107, 52, ReferenceKind.Call), ("Method Elements", 111, 30, ReferenceKind.Call), ("Method Elements", 112, 41, ReferenceKind.Call), ("Method Arguments", 121, 14, ReferenceKind.Call), ("Method Arguments", 122, 14, ReferenceKind.Call), ("Constructor .ctor", 150, 13, ReferenceKind.Call), ("Constructor .ctor", 155, 63, ReferenceKind.Call), ("Method Hold", 159, 74, ReferenceKind.Call), ("Method Hold", 159, 78, ReferenceKind.Call), ("Method Hold", 159, 93, ReferenceKind.Call)]),
         "CollectedItems.Add(short)" => (18, 16, [("Constructor .ctor", 103, 57, ReferenceKind.Call), ("Field Seeded", 107, 53, ReferenceKind.Call), ("Method Elements", 111, 31, ReferenceKind.Call), ("Method Elements", 111, 50, ReferenceKind.Call), ("Method Elements", 112, 42, ReferenceKind.Call), ("Method Arguments", 121, 15, ReferenceKind.Call), ("Constructor .ctor", 150, 14, ReferenceKind.Call), ("Constructor .ctor", 155, 64, ReferenceKind.Call), ("Method Hold", 159, 75, ReferenceKind.Call), ("Method Hold", 159, 79, ReferenceKind.Call), ("Method Hold", 159, 94, ReferenceKind.Call)]),
         "CollectedItems.Add(long)" => (14, 16, [("Method Elements", 111, 34, ReferenceKind.Call), ("Method Elements", 111, 41, ReferenceKind.Call), ("Method Arguments", 121, 18, ReferenceKind.Call)]),
         "ExtendedItemsExtensions.Add" => (36, 23, [("Method Elements", 113, 33, ReferenceKind.Call)]),
         "BlockItemsExtensions.Add" => (52, 19, [("Method Elements", 114, 27, ReferenceKind.Call)]),
         "ICollectedItems.Add" => (60, 9, [("Method Elements", 115, 45, ReferenceKind.Call), ("Method Generic", 127, 44, ReferenceKind.Call)]),
         "CollectedImplementation.Add" => (65, 16, [("Method Generic", 127, 44, ReferenceKind.Call)]),
         "OtherCollectedImplementation.Add" => (76, 16, [("Method Elements", 115, 45, ReferenceKind.Call), ("Method Generic", 127, 44, ReferenceKind.Call)]),
         "BuiltItemsBuilder.Create" => (95, 29, [("Method Elements", 116, 26, ReferenceKind.Call), ("Method Arguments", 123, 12, ReferenceKind.Call)]),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedCollections), Line = inserted.Line, Column = inserted.Column };

      await AssertReferencesAsync(lookup, [.. inserted.Uses.Select(use => (CompilerInsertedCollections, use.Line, use.Column, use.Kind))]);
      await AssertCallersInAsync(lookup, [.. inserted.Uses.Select(use => (use.Caller, CompilerInsertedCollections, use.Line, use.Column))]);
   }

   /// <summary>
   /// Each member is one of the async method builder that the compiler calls for an async method, lambda or local
   /// function: the builder of the return type, or the builder that the function names in its own attribute. An await
   /// calls AwaitUnsafeOnCompleted when its awaiter implements ICriticalNotifyCompletion, and AwaitOnCompleted
   /// otherwise. The awaits of a nested function belong to its own builder.
   /// </summary>
   [Theory]
   [InlineData("BuiltTaskBuilder.Create")]
   [InlineData("BuiltTaskBuilder.Task")]
   [InlineData("BuiltTaskBuilder.Start")]
   [InlineData("BuiltTaskBuilder.SetStateMachine")]
   [InlineData("BuiltTaskBuilder.SetException")]
   [InlineData("BuiltTaskBuilder.SetResult")]
   [InlineData("BuiltTaskBuilder.AwaitOnCompleted")]
   [InlineData("BuiltTaskBuilder.AwaitUnsafeOnCompleted")]
   [InlineData("BuiltValueTaskBuilder.Create")]
   [InlineData("BuiltValueTaskBuilder.Task")]
   [InlineData("BuiltValueTaskBuilder.Start")]
   [InlineData("BuiltValueTaskBuilder.SetStateMachine")]
   [InlineData("BuiltValueTaskBuilder.SetException")]
   [InlineData("BuiltValueTaskBuilder.SetResult")]
   [InlineData("BuiltValueTaskBuilder.AwaitOnCompleted")]
   [InlineData("BuiltValueTaskBuilder.AwaitUnsafeOnCompleted")]
   [InlineData("OverrideTaskBuilder.Create")]
   [InlineData("OverrideTaskBuilder.Task")]
   [InlineData("OverrideTaskBuilder.Start")]
   [InlineData("OverrideTaskBuilder.SetStateMachine")]
   [InlineData("OverrideTaskBuilder.SetException")]
   [InlineData("OverrideTaskBuilder.SetResult")]
   [InlineData("OverrideTaskBuilder.AwaitOnCompleted")]
   [InlineData("OverrideTaskBuilder.AwaitUnsafeOnCompleted")]
   public async Task FindReferencesAndCallers_MemberOfAsyncMethodBuilder_ListEachInsertedCall(string member)
   {
      (int Line, int Column, (string Caller, int Line, int Column, ReferenceKind Kind)[] Uses) inserted = member switch
      {
         "BuiltTaskBuilder.Create" => (14, 35, [("Method Plain", 143, 18, ReferenceKind.Call), ("Method Nested", 163, 32, ReferenceKind.Call), ("Method Local", 169, 7, ReferenceKind.Call), ("Method Enclosing", 172, 18, ReferenceKind.Call), ("Method Dynamic", 178, 18, ReferenceKind.Call)]),
         "BuiltTaskBuilder.Task" => (16, 21, [("Method Plain", 143, 18, ReferenceKind.Read), ("Method Nested", 163, 32, ReferenceKind.Read), ("Method Local", 169, 7, ReferenceKind.Read), ("Method Enclosing", 172, 18, ReferenceKind.Read), ("Method Dynamic", 178, 18, ReferenceKind.Read)]),
         "BuiltTaskBuilder.Start" => (18, 16, [("Method Plain", 143, 18, ReferenceKind.Call), ("Method Nested", 163, 32, ReferenceKind.Call), ("Method Local", 169, 7, ReferenceKind.Call), ("Method Enclosing", 172, 18, ReferenceKind.Call), ("Method Dynamic", 178, 18, ReferenceKind.Call)]),
         "BuiltTaskBuilder.SetStateMachine" => (23, 16, [("Method Plain", 143, 18, ReferenceKind.Call), ("Method Nested", 163, 32, ReferenceKind.Call), ("Method Local", 169, 7, ReferenceKind.Call), ("Method Enclosing", 172, 18, ReferenceKind.Call), ("Method Dynamic", 178, 18, ReferenceKind.Call)]),
         "BuiltTaskBuilder.SetException" => (27, 16, [("Method Plain", 143, 18, ReferenceKind.Call), ("Method Nested", 163, 32, ReferenceKind.Call), ("Method Local", 169, 7, ReferenceKind.Call), ("Method Enclosing", 172, 18, ReferenceKind.Call), ("Method Dynamic", 178, 18, ReferenceKind.Call)]),
         "BuiltTaskBuilder.SetResult" => (31, 16, [("Method Plain", 143, 18, ReferenceKind.Call), ("Method Nested", 163, 32, ReferenceKind.Call), ("Method Local", 169, 7, ReferenceKind.Call), ("Method Enclosing", 172, 18, ReferenceKind.Call), ("Method Dynamic", 178, 18, ReferenceKind.Call)]),
         "BuiltTaskBuilder.AwaitOnCompleted" => (35, 16, [("Method Plain", 145, 7, ReferenceKind.Call), ("Method Nested", 163, 44, ReferenceKind.Call), ("Method Dynamic", 180, 7, ReferenceKind.Call)]),
         "BuiltTaskBuilder.AwaitUnsafeOnCompleted" => (41, 16, [("Method Plain", 146, 7, ReferenceKind.Call), ("Method Local", 169, 34, ReferenceKind.Call), ("Method Enclosing", 175, 7, ReferenceKind.Call), ("Method Dynamic", 180, 7, ReferenceKind.Call)]),
         "BuiltValueTaskBuilder.Create" => (55, 43, [("Method Generic", 149, 18, ReferenceKind.Call)]),
         "BuiltValueTaskBuilder.Task" => (57, 29, [("Method Generic", 149, 18, ReferenceKind.Read)]),
         "BuiltValueTaskBuilder.Start" => (59, 16, [("Method Generic", 149, 18, ReferenceKind.Call)]),
         "BuiltValueTaskBuilder.SetStateMachine" => (64, 16, [("Method Generic", 149, 18, ReferenceKind.Call)]),
         "BuiltValueTaskBuilder.SetException" => (68, 16, [("Method Generic", 149, 18, ReferenceKind.Call)]),
         "BuiltValueTaskBuilder.SetResult" => (72, 16, [("Method Generic", 149, 18, ReferenceKind.Call)]),
         "BuiltValueTaskBuilder.AwaitOnCompleted" => (76, 16, []),
         "BuiltValueTaskBuilder.AwaitUnsafeOnCompleted" => (82, 16, [("Method Generic", 151, 7, ReferenceKind.Call)]),
         "OverrideTaskBuilder.Create" => (91, 38, [("Method Overridden", 156, 18, ReferenceKind.Call), ("Method Nested", 164, 86, ReferenceKind.Call)]),
         "OverrideTaskBuilder.Task" => (93, 21, [("Method Overridden", 156, 18, ReferenceKind.Read), ("Method Nested", 164, 86, ReferenceKind.Read)]),
         "OverrideTaskBuilder.Start" => (95, 16, [("Method Overridden", 156, 18, ReferenceKind.Call), ("Method Nested", 164, 86, ReferenceKind.Call)]),
         "OverrideTaskBuilder.SetStateMachine" => (100, 16, [("Method Overridden", 156, 18, ReferenceKind.Call), ("Method Nested", 164, 86, ReferenceKind.Call)]),
         "OverrideTaskBuilder.SetException" => (104, 16, [("Method Overridden", 156, 18, ReferenceKind.Call), ("Method Nested", 164, 86, ReferenceKind.Call)]),
         "OverrideTaskBuilder.SetResult" => (108, 16, [("Method Overridden", 156, 18, ReferenceKind.Call), ("Method Nested", 164, 86, ReferenceKind.Call)]),
         "OverrideTaskBuilder.AwaitOnCompleted" => (112, 16, [("Method Nested", 164, 108, ReferenceKind.Call)]),
         "OverrideTaskBuilder.AwaitUnsafeOnCompleted" => (118, 16, [("Method Overridden", 158, 7, ReferenceKind.Call)]),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedBuilders), Line = inserted.Line, Column = inserted.Column };

      await AssertReferencesAsync(lookup, [.. inserted.Uses.Select(use => (CompilerInsertedBuilders, use.Line, use.Column, use.Kind))]);
      await AssertCallersInAsync(lookup, [.. inserted.Uses.Select(use => (use.Caller, CompilerInsertedBuilders, use.Line, use.Column))]);
   }

   /// <summary>
   /// Each member takes a ReadOnlySpan as its last parameter. The query calls Cast on a span, and the params collection of
   /// an interface type calls the builder that the interface names, which returns an implementation of it.
   /// </summary>
   [Theory]
   [InlineData("SpanQueryExtensions.Cast")]
   [InlineData("SpanBagBuilder.Create")]
   public async Task FindReferencesAndCallers_MemberThatTakesASpan_ListEachInsertedCall(string member)
   {
      (int Line, int Column, (string Caller, int Line, int Column) Use) inserted = member switch
      {
         "SpanQueryExtensions.Cast" => (10, 33, ("Method Query", 37, 78)),
         "SpanBagBuilder.Create" => (27, 26, ("Method Bag", 39, 36)),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedSpanMembers), Line = inserted.Line, Column = inserted.Column };

      await AssertReferencesAsync(lookup, (CompilerInsertedSpanMembers, inserted.Use.Line, inserted.Use.Column, ReferenceKind.Call));
      await AssertCallersInAsync(lookup, [(inserted.Use.Caller, CompilerInsertedSpanMembers, inserted.Use.Line, inserted.Use.Column)]);
   }

   /// <summary>
   /// A static method that takes a ReadOnlySpan last is a collection builder only when a collection type names it, see
   /// ImplicitCalls.GetShapes. The shapes that its name gives still apply.
   /// </summary>
   [Theory]
   [InlineData("ReferenceSearchTestProject.SpanHelpers", "Sum", "None")]
   [InlineData("ReferenceSearchTestProject.SpanQueryExtensions", "Cast", "Query")]
   [InlineData("ReferenceSearchTestProject.SpanBagBuilder", "Create", "CollectionExpression")]
   [InlineData("ReferenceSearchTestProject.BuiltItemsBuilder", "Create", "CollectionExpression")]
   [InlineData("ReferenceSearchTestProject.BuiltTaskBuilder", "Create", "AsyncMethodBuilder")]
   [InlineData("ReferenceSearchTestProject.QueryBagBuilder", "Cast", "Query, CollectionExpression")]
   public async Task GetShapes_StaticMethod_CombinesItsNameAndCollectionBuilderShapes(string type, string name, string expected)
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var compilation = await solution.Projects.First().GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var holder = compilation.GetTypeByMetadataName(type) ?? throw new InvalidOperationException($"The fixture declares {type}");
      var method = Assert.Single(holder.GetMembers(name).OfType<IMethodSymbol>());

      Assert.Equal(Enum.Parse<ImplicitCallShapes>(expected), DotLens.Tools.Shared.ImplicitCalls.GetShapes(method));
   }

   /// <summary>
   /// Each params collection is created by a call without syntax of its own: the base call of a constructor without an
   /// initializer, of an implicitly declared constructor, of a primary constructor without base arguments, and of a
   /// record's implicit constructor, the Add calls of a collection initializer, and an object initializer's indexer.
   /// </summary>
   [Theory]
   [InlineData("ImplicitParamsItems()")]
   [InlineData("ImplicitParamsItems.Add")]
   public async Task FindReferencesAndCallers_ParamsCollectionOfCallWithoutSyntax_ListEachInsertedCall(string member)
   {
      (int Line, int Column, (string Caller, int Line, int Column)[] Uses) inserted = member switch
      {
         "ImplicitParamsItems()" => (9, 11, [("Constructor .ctor", 29, 21), ("Constructor .ctor", 33, 11), ("Constructor .ctor", 38, 21), ("Constructor .ctor", 40, 22), ("Constructor .ctor", 48, 22), ("Method Fill", 71, 57), ("Method Fill", 71, 60), ("Method Index", 73, 58)]),
         "ImplicitParamsItems.Add" => (13, 16, [("Method Fill", 71, 57), ("Method Fill", 71, 62), ("Method Fill", 71, 65), ("Method Index", 73, 59), ("Method Index", 73, 62)]),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedImplicitParams), Line = inserted.Line, Column = inserted.Column };

      await AssertReferencesAsync(lookup, [.. inserted.Uses.Select(use => (CompilerInsertedImplicitParams, use.Line, use.Column, ReferenceKind.Call))]);
      await AssertCallersInAsync(lookup, [.. inserted.Uses.Select(use => (use.Caller, CompilerInsertedImplicitParams, use.Line, use.Column))]);
   }

   /// <summary>
   /// A member named as the compiler calls it gets the shape only where its type can play the role: an Add of a type
   /// that implements IEnumerable, and a builder member of a type with a static Create that returns the type, see
   /// ImplicitCalls.GetShapes.
   /// </summary>
   [Theory]
   [InlineData("ReferenceSearchTestProject.PlainAdder", "Add", "None")]
   [InlineData("ReferenceSearchTestProject.PlainAdderExtensions", "Add", "None")]
   [InlineData("ReferenceSearchTestProject.ICollectedItems", "Add", "CollectionExpression")]
   [InlineData("ReferenceSearchTestProject.ExtendedItemsExtensions", "Add", "CollectionExpression")]
   [InlineData("ReferenceSearchTestProject.BlockItemsExtensions", "Add", "CollectionExpression")]
   [InlineData("ReferenceSearchTestProject.GenericAdderExtensions", "Add", "CollectionExpression")]
   [InlineData("ReferenceSearchTestProject.InheritedAdd.ObjectAddExtensions", "Add", "CollectionExpression")]
   [InlineData("ReferenceSearchTestProject.InheritedAdd.IInheritedAdd", "Add", "CollectionExpression")]
   [InlineData("ReferenceSearchTestProject.InheritedAdd.MetadataBaseAddExtensions", "Add", "CollectionExpression")]
   [InlineData("ReferenceSearchTestProject.InheritedAdd.OpenAdder", "Add", "None")]
   [InlineData("ReferenceSearchTestProject.PlainAdder", ".ctor", "None")]
   [InlineData("ReferenceSearchTestProject.ImplicitParamsItems", ".ctor", "CollectionExpression")]
   [InlineData("ReferenceSearchTestProject.PlainStarter", "Task", "None")]
   [InlineData("ReferenceSearchTestProject.PlainStarter", "Create", "None")]
   [InlineData("ReferenceSearchTestProject.PlainStarter", "Start", "None")]
   [InlineData("ReferenceSearchTestProject.PlainStarter", "SetResult", "None")]
   [InlineData("ReferenceSearchTestProject.BuiltTaskBuilder", "Task", "AsyncMethodBuilder")]
   [InlineData("ReferenceSearchTestProject.BuiltTaskBuilder", "SetResult", "AsyncMethodBuilder")]
   [InlineData("ReferenceSearchTestProject.BuiltValueTaskBuilder`1", "Start", "AsyncMethodBuilder")]
   [InlineData("ReferenceSearchTestProject.InsertedOperators.OperatorTally", "op_AdditionAssignment", "CompoundAssignment")]
   [InlineData("ReferenceSearchTestProject.InsertedOperators.OperatorValueExtensions", "op_DecrementAssignment", "CompoundAssignment")]
   [InlineData("ReferenceSearchTestProject.InsertedSpreads.SpreadCounted", "Count", "IndexOrRange, ListPattern, Spread")]
   [InlineData("ReferenceSearchTestProject.InsertedSpreads.SpreadCounted", "GetEnumerator", "Spread")]
   [InlineData("ReferenceSearchTestProject.InsertedSpreads.SpreadCountedEnumerator", "Current", "Spread")]
   [InlineData("ReferenceSearchTestProject.InsertedSpreads.SpreadCountedEnumerator", "Dispose", "ForEachDispose, TypeParameterUsing, Spread")]
   public async Task GetShapes_PatternNamedMember_GetsTheShapeOnlyForATypeThatCanPlayTheRole(string type, string name, string expected)
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var compilation = await solution.Projects.First().GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var holder = compilation.GetTypeByMetadataName(type) ?? throw new InvalidOperationException($"The fixture declares {type}");
      var member = Assert.Single(holder.GetMembers(name));

      Assert.Equal(Enum.Parse<ImplicitCallShapes>(expected), DotLens.Tools.Shared.ImplicitCalls.GetShapes(member));
   }

   /// <summary>
   /// Each Add is declared on a type that does not implement IEnumerable: a base class of the collection, an extension of
   /// that base class or of object, and an interface that a collection or a type parameter implements.
   /// </summary>
   [Theory]
   [InlineData("InheritedAddBase.Add")]
   [InlineData("InheritedAddExtensions.Add")]
   [InlineData("ObjectAddExtensions.Add")]
   [InlineData("IInheritedAdd.Add")]
   public async Task FindReferencesAndCallers_AddOfTypeThatACollectionInherits_ListEachInsertedCall(string member)
   {
      (int Line, int Column, (string Caller, int Line, int Column)[] Uses) inserted = member switch
      {
         "InheritedAddBase.Add" => (9, 16, [("Method Initialize", 65, 60), ("Method Collect", 67, 50)]),
         "InheritedAddExtensions.Add" => (16, 23, [("Method Initialize", 65, 63), ("Method Collect", 67, 53)]),
         "ObjectAddExtensions.Add" => (23, 23, [("Method Collect", 67, 58)]),
         "IInheritedAdd.Add" => (49, 9, [("Method Make", 70, 60), ("Method Interface", 72, 52)]),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedInheritedAdd), Line = inserted.Line, Column = inserted.Column };

      await AssertReferencesAsync(lookup, [.. inserted.Uses.Select(use => (CompilerInsertedInheritedAdd, use.Line, use.Column, ReferenceKind.Call))]);
      await AssertCallersInAsync(lookup, [.. inserted.Uses.Select(use => (use.Caller, CompilerInsertedInheritedAdd, use.Line, use.Column))]);
   }

   /// <summary>
   /// An Add of a class in the solution that is not sealed and does not implement IEnumerable is decided by its derived
   /// classes, see ImplicitCalls.GetAddBaseClass.
   /// </summary>
   [Theory]
   [InlineData("ReferenceSearchTestProject.InheritedAdd.InheritedAddBase", "InheritedAddBase")]
   [InlineData("ReferenceSearchTestProject.InheritedAdd.InheritedAddExtensions", "InheritedAddBase")]
   [InlineData("ReferenceSearchTestProject.InheritedAdd.OpenAdder", "OpenAdder")]
   [InlineData("ReferenceSearchTestProject.InheritedAdd.ObjectAddExtensions", null)]
   [InlineData("ReferenceSearchTestProject.InheritedAdd.MetadataBaseAddExtensions", null)]
   [InlineData("ReferenceSearchTestProject.PlainAdder", null)]
   [InlineData("ReferenceSearchTestProject.ICollectedItems", null)]
   public async Task GetAddBaseClass_AddMethod_ReturnsTheClassOnlyWhenItsDerivedClassesDecide(string type, string? expected)
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var compilation = await solution.Projects.First().GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var holder = compilation.GetTypeByMetadataName(type) ?? throw new InvalidOperationException($"The fixture declares {type}");
      var add = Assert.Single(holder.GetMembers("Add"));

      Assert.Equal(expected, DotLens.Tools.Shared.ImplicitCalls.GetAddBaseClass(add)?.Name);
   }

   /// <summary>
   /// Each operator is declared in an extension block, or is a user-defined compound assignment or increment that the
   /// compound assignment, ++ or -- calls on its operand. A call through a base or interface operator reaches the
   /// searched operator's hierarchy, see ReferenceSearch.DispatchFilter.
   /// </summary>
   [Theory]
   [InlineData("OperatorValueExtensions.operator +")]
   [InlineData("OperatorValueExtensions.operator checked +")]
   [InlineData("OperatorValueExtensions.operator -")]
   [InlineData("OperatorValueExtensions.operator ++")]
   [InlineData("OperatorValueExtensions.operator ==")]
   [InlineData("OperatorValueExtensions.operator !=")]
   [InlineData("OperatorValueExtensions.operator true")]
   [InlineData("OperatorValueExtensions.operator false")]
   [InlineData("OperatorValueExtensions.operator &")]
   [InlineData("OperatorValueExtensions.operator *=")]
   [InlineData("OperatorValueExtensions.operator checked *=")]
   [InlineData("OperatorValueExtensions.operator --")]
   [InlineData("OperatorBagExtensions.operator <<=")]
   [InlineData("OperatorBagExtensions.operator ++")]
   [InlineData("OperatorCounter.operator -=")]
   [InlineData("OperatorCounter.operator ++")]
   [InlineData("OperatorDerivedCounter.operator -=")]
   [InlineData("IOperatorTally.operator +=")]
   [InlineData("OperatorTally.operator +=")]
   public async Task FindReferencesAndCallers_ExtensionBlockOrCompoundAssignmentOperator_ListEachUse(string member)
   {
      (int Line, int Column, (string Caller, int Line, int Column)[] Uses) declared = member switch
      {
         "OperatorValueExtensions.operator +" => (14, 35, [("Method Arithmetic", 88, 22), ("Method Arithmetic", 91, 11)]),
         "OperatorValueExtensions.operator checked +" => (16, 35, [("Method Arithmetic", 92, 26)]),
         "OperatorValueExtensions.operator -" => (18, 35, [("Method Arithmetic", 89, 21)]),
         "OperatorValueExtensions.operator ++" => (20, 35, [("Method Arithmetic", 90, 14)]),
         "OperatorValueExtensions.operator ==" => (22, 26, [("Method Compare", 96, 12), ("Method Compare", 96, 47), ("Method Compare", 96, 68)]),
         "OperatorValueExtensions.operator !=" => (24, 26, [("Method Compare", 96, 29)]),
         "OperatorValueExtensions.operator true" => (26, 26, [("Method Test", 100, 11)]),
         "OperatorValueExtensions.operator false" => (28, 26, [("Method Test", 100, 17)]),
         "OperatorValueExtensions.operator &" => (30, 35, [("Method Test", 100, 17)]),
         "OperatorValueExtensions.operator *=" => (35, 19, [("Method Assign", 108, 13)]),
         "OperatorValueExtensions.operator checked *=" => (37, 19, [("Method Assign", 111, 16)]),
         "OperatorValueExtensions.operator --" => (39, 19, [("Method Assign", 114, 12), ("Method Assign", 115, 7)]),
         "OperatorBagExtensions.operator <<=" => (52, 19, [("Method Collect", 120, 15), ("Method Collect", 121, 13)]),
         "OperatorBagExtensions.operator ++" => (54, 19, [("Method Collect", 122, 14)]),
         "OperatorCounter.operator -=" => (62, 24, [("Method Count", 127, 15), ("Method Count", 128, 15)]),
         "OperatorCounter.operator ++" => (64, 16, [("Method Count", 129, 7)]),
         "OperatorDerivedCounter.operator -=" => (69, 25, [("Method Count", 127, 15), ("Method Count", 128, 15)]),
         "IOperatorTally.operator +=" => (74, 9, [("Method Count", 130, 13), ("Method Count", 131, 16)]),
         "OperatorTally.operator +=" => (81, 16, [("Method Count", 130, 13), ("Method Count", 131, 16)]),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedOperators), Line = declared.Line, Column = declared.Column };

      await AssertReferencesAsync(lookup, [.. declared.Uses.Select(use => (CompilerInsertedOperators, use.Line, use.Column, ReferenceKind.Call))]);
      await AssertCallersInAsync(lookup, [.. declared.Uses.Select(use => (use.Caller, CompilerInsertedOperators, use.Line, use.Column))]);
   }

   /// <summary>
   /// Each member is one that a spread of a collection expression can call on its operand, at the <c>..</c>: the Length
   /// or Count, and the members of the enumeration. A spread of an array calls none of them. A Count of a type with a
   /// Length goes uncalled, as the compiler takes the Length.
   /// </summary>
   [Theory]
   [InlineData("SpreadCounted.Count")]
   [InlineData("SpreadCounted.GetEnumerator")]
   [InlineData("SpreadCountedEnumerator.Current")]
   [InlineData("SpreadCountedEnumerator.MoveNext")]
   [InlineData("SpreadCountedEnumerator.Dispose")]
   [InlineData("SpreadMeasured.Length")]
   [InlineData("SpreadMeasured.Count")]
   [InlineData("SpreadMeasured.GetEnumerator")]
   [InlineData("SpreadMeasuredEnumerator.Current")]
   [InlineData("SpreadMeasuredEnumerator.MoveNext")]
   [InlineData("SpreadMeasuredEnumerator.Dispose")]
   [InlineData("SpreadExtended.Count")]
   [InlineData("SpreadExtendedExtensions.GetEnumerator")]
   [InlineData("ISpreadSource.GetEnumerator")]
   [InlineData("SpreadSequence.GetEnumerator")]
   public async Task FindReferencesAndCallers_MemberThatASpreadCalls_ListEachSpread(string member)
   {
      (string Caller, int Line, int Column)[] counted = [("Field Initial", 79, 45), ("Method ToArray", 81, 59), ("Method Later", 89, 69)];
      (string Caller, int Line, int Column)[] sources = [("Method FromSources", 87, 98), ("Method FromSources", 87, 109), ("Method Constrained", 91, 77)];
      (string Caller, int Line, int Column)[] enumerated = [.. counted, ("Method ToImmutable", 85, 79), .. sources];
      (string Caller, int Line, int Column)[] measured = [("Method ToList", 83, 67)];
      (string Caller, int Line, int Column)[] extended = [("Method ToImmutable", 85, 79)];
      (int Line, int Column, (string Caller, int Line, int Column)[] Uses, ReferenceKind Kind) declared = member switch
      {
         "SpreadCounted.Count" => (9, 15, counted, ReferenceKind.Read),
         "SpreadCounted.GetEnumerator" => (11, 35, counted, ReferenceKind.Call),
         "SpreadCountedEnumerator.Current" => (18, 15, enumerated, ReferenceKind.Read),
         "SpreadCountedEnumerator.MoveNext" => (20, 16, enumerated, ReferenceKind.Call),
         "SpreadCountedEnumerator.Dispose" => (22, 16, enumerated, ReferenceKind.Call),
         "SpreadMeasured.Length" => (29, 15, measured, ReferenceKind.Read),
         "SpreadMeasured.Count" => (31, 15, [], ReferenceKind.Read),
         "SpreadMeasured.GetEnumerator" => (33, 36, measured, ReferenceKind.Call),
         "SpreadMeasuredEnumerator.Current" => (40, 24, measured, ReferenceKind.Read),
         "SpreadMeasuredEnumerator.MoveNext" => (42, 16, measured, ReferenceKind.Call),
         "SpreadMeasuredEnumerator.Dispose" => (49, 25, measured, ReferenceKind.Call),
         "SpreadExtended.Count" => (56, 15, extended, ReferenceKind.Read),
         "SpreadExtendedExtensions.GetEnumerator" => (63, 38, extended, ReferenceKind.Call),
         "ISpreadSource.GetEnumerator" => (69, 28, sources, ReferenceKind.Call),
         "SpreadSequence.GetEnumerator" => (74, 35, sources, ReferenceKind.Call),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedSpreads), Line = declared.Line, Column = declared.Column };

      // SpreadCountedEnumerator.Dispose implements IDisposable.Dispose, see DisposeThroughInterfaceSites.
      (string Caller, string File, int Line, int Column)[] callerSites = member == "SpreadCountedEnumerator.Dispose"
         ? DisposeThroughInterfaceSites
         : [.. declared.Uses.Select(use => (use.Caller, CompilerInsertedSpreads, use.Line, use.Column))];

      await AssertReferencesAsync(lookup, [.. declared.Uses.Select(use => (CompilerInsertedSpreads, use.Line, use.Column, declared.Kind))]);
      await AssertCallersInAsync(lookup, callerSites);
   }

   /// <summary>
   /// Each spread or element sits in a field or property initializer, and its operand holds a lambda with a foreach of
   /// its own, which the speculative bind of the spread copies.
   /// </summary>
   [Theory]
   [InlineData("SpreadNestedSource.GetEnumerator")]
   [InlineData("SpreadNestedEnumerator.Current")]
   [InlineData("SpreadNestedEnumerator.MoveNext")]
   [InlineData("SpreadNestedItems.Add")]
   public async Task FindReferencesAndCallers_MemberCalledInInitializerWithNestedLoop_ListEachCall(string member)
   {
      (string Caller, int Line, int Column)[] spreads = [("Field Looped", 37, 44), ("Field Items", 39, 74), ("Property Property", 41, 45)];
      (int Line, int Column, (string Caller, int Line, int Column)[] Uses, ReferenceKind Kind) declared = member switch
      {
         "SpreadNestedSource.GetEnumerator" => (7, 34, spreads, ReferenceKind.Call),
         "SpreadNestedEnumerator.Current" => (14, 15, spreads, ReferenceKind.Read),
         "SpreadNestedEnumerator.MoveNext" => (16, 16, spreads, ReferenceKind.Call),
         "SpreadNestedItems.Add" => (28, 16, [("Field Items", 39, 55), ("Field Items", 39, 74)], ReferenceKind.Call),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedSpreadInitializers), Line = declared.Line, Column = declared.Column };

      await AssertReferencesAsync(lookup, [.. declared.Uses.Select(use => (CompilerInsertedSpreadInitializers, use.Line, use.Column, declared.Kind))]);
      await AssertCallersInAsync(lookup, [.. declared.Uses.Select(use => (use.Caller, CompilerInsertedSpreadInitializers, use.Line, use.Column))]);
   }

   /// <summary>
   /// Each operator is a user-defined conversion that a spread applies to each value it adds, at the <c>..</c>, or to an
   /// element of each tuple it adds. A spread whose values need no conversion, or only a built-in one, calls none.
   /// </summary>
   [Theory]
   [InlineData("implicit operator SpreadWrap(int)")]
   [InlineData("implicit operator SpreadWrap(SpreadOrigin)")]
   [InlineData("implicit operator SpreadBox<T>")]
   [InlineData("implicit operator SpreadLabel")]
   public async Task FindReferencesAndCallers_ConversionThatASpreadApplies_ListEachSpread(string member)
   {
      (string Caller, int Line, int Column)[] pairs = [("Field InitialPairs", 61, 72), ("Method ToPairs", 102, 81), ("Method ToPairList", 104, 88), ("Method ToNullablePairs", 106, 90), ("Method ToPairBag", 108, 65)];
      (int Line, int Column, (string Caller, int Line, int Column)[] Uses) declared = member switch
      {
         "implicit operator SpreadWrap(int)" => (11, 27,
         [
            ("Field Initial", 59, 52),
            ("Method ToArray", 63, 57),
            ("Method ToList", 65, 64),
            ("Method ToSpans", 69, 32),
            ("Method ToSpans", 70, 44),
            ("Method ToEnumerable", 74, 73),
            ("Method ToImmutable", 76, 75),
            ("Method ToBuilt", 78, 56),
            ("Method ToBag", 80, 52),
            ("Method ToGeneric", 82, 92),
            ("Method Lifted", 84, 58),
            ("Method ToNullable", 86, 61),
            ("Method Nested", 88, 59),
            ("Method FromSpan", 90, 70),
            ("Method Mixed", 92, 55),
            ("Method Mixed", 92, 58),
            ("Method Cast", 94, 68),
            ("Method Later", 96, 67),
            .. pairs,
         ]),
         "implicit operator SpreadWrap(SpreadOrigin)" => (16, 27, [("Method FromOrigins", 98, 78)]),
         "implicit operator SpreadBox<T>" => (23, 27, [("Method ToBoxes", 100, 61)]),
         "implicit operator SpreadLabel" => (28, 27, pairs),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedSpreadConversions), Line = declared.Line, Column = declared.Column };

      await AssertReferencesAsync(lookup, [.. declared.Uses.Select(use => (CompilerInsertedSpreadConversions, use.Line, use.Column, ReferenceKind.Call))]);
      await AssertCallersInAsync(lookup, [.. declared.Uses.Select(use => (use.Caller, CompilerInsertedSpreadConversions, use.Line, use.Column))]);
   }

   /// <summary>
   /// Each spread adds tuples that hold an anonymous type, so the collection type has no name in source.
   /// </summary>
   [Fact]
   public async Task FindReferencesAndCallers_ConversionThatASpreadAppliesToAnonymousTuples_ListEachSpread()
   {
      (string Caller, int Line, int Column)[] uses = [("Method Spread", 25, 45), ("Method Spread", 26, 42), ("Method Spread", 27, 48), ("Method Spread", 28, 47)];
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedAnonymousSpreads), Line = 9, Column = 27 };

      await AssertReferencesAsync(lookup, [.. uses.Select(use => (CompilerInsertedAnonymousSpreads, use.Line, use.Column, ReferenceKind.Call))]);
      await AssertCallersInAsync(lookup, [.. uses.Select(use => (use.Caller, CompilerInsertedAnonymousSpreads, use.Line, use.Column))]);
   }

   /// <summary>
   /// Each collection type is built on an anonymous type, so it has no name in source, or a spread adds values of such a
   /// type. The collection expressions sit in a body, a lambda, an expression-bodied member, a field or property
   /// initializer, a constructor initializer and a primary constructor's base call.
   /// </summary>
   [Theory]
   [InlineData("AnonymousBag.Add(T)")]
   [InlineData("AnonymousBag.Add(string)")]
   [InlineData("AnonymousGenericBag.Add")]
   [InlineData("AnonymousExtendedBagExtensions.Add")]
   [InlineData("AnonymousParamsBag.Add")]
   [InlineData("AnonymousPairBag.Add")]
   [InlineData("implicit operator AnonymousElementWrap")]
   public async Task FindReferencesAndCallers_AddOrConversionOfCollectionWithoutSourceName_ListEachElement(string member)
   {
      (int Line, int Column, (string Caller, int Line, int Column)[] Uses) declared = member switch
      {
         "AnonymousBag.Add(T)" => (16, 16,
         [
            ("Constructor .ctor", 91, 97),
            ("Constructor .ctor", 96, 117),
            ("Field Field", 100, 72),
            ("Method Arrow", 124, 65),
            ("Method Fill", 130, 46),
            ("Method Fill", 130, 78),
            ("Method Fill", 136, 65),
            ("Method Fill", 137, 49),
            ("Method Fill", 138, 52),
            ("Method Fill", 138, 58),
            ("Method Fill", 139, 39),
         ]),
         "AnonymousBag.Add(string)" => (20, 16, [("Method Fill", 130, 70)]),
         "AnonymousGenericBag.Add" => (31, 16, [("Method Fill", 131, 57), ("Method Fill", 131, 81)]),
         "AnonymousExtendedBagExtensions.Add" => (49, 23, [("Method Fill", 132, 59), ("Method Fill", 132, 83)]),
         "AnonymousParamsBag.Add" => (56, 16, [("Method Fill", 133, 57), ("Method Fill", 133, 81)]),
         "AnonymousPairBag.Add" => (67, 16, [("Property Property", 102, 79), ("Method Fill", 134, 54)]),
         "implicit operator AnonymousElementWrap" => (10, 27,
            [("Property Property", 102, 79), ("Method ToGeneric", 121, 15), ("Method Fill", 134, 54), ("Method Fill", 135, 56)]),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedAnonymousCollections), Line = declared.Line, Column = declared.Column };

      await AssertReferencesAsync(lookup, [.. declared.Uses.Select(use => (CompilerInsertedAnonymousCollections, use.Line, use.Column, ReferenceKind.Call))]);
      await AssertCallersInAsync(lookup, [.. declared.Uses.Select(use => (use.Caller, CompilerInsertedAnonymousCollections, use.Line, use.Column))]);
   }

   /// <summary>
   /// Each collection type is built on an anonymous type. The collection expressions sit in a lambda block or a local
   /// function inside a field or property initializer, target a nullable struct, are an argument that only the
   /// collection expression can be among the overloads, or spread an inline array.
   /// </summary>
   [Theory]
   [InlineData("ContextBag.Add")]
   [InlineData("ContextStructBag.Add")]
   [InlineData("ContextPairBag.Add")]
   [InlineData("implicit operator ContextWrap")]
   public async Task FindReferencesAndCallers_AddOrConversionOfCollectionWithoutSourceNameInOtherContexts_ListEachElement(string member)
   {
      (int Line, int Column, (string Caller, int Line, int Column)[] Uses) declared = member switch
      {
         "ContextBag.Add" => (16, 16,
         [
            ("Field FieldLambda", 58, 99),
            ("Property PropertyLambda", 60, 102),
            ("Method Make", 62, 111),
            ("Field NestedLambda", 64, 112),
            ("Method Fill", 83, 50),
            ("Method Fill", 85, 52),
            ("Method Fill", 86, 51),
         ]),
         "ContextStructBag.Add" => (27, 25, [("Method Fill", 82, 57)]),
         "ContextPairBag.Add" => (38, 16, [("Field PairLambda", 66, 151)]),
         "implicit operator ContextWrap" => (11, 27, [("Field PairLambda", 66, 151)]),
         _ => throw new InvalidOperationException($"Unexpected member: {member}"),
      };
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedAnonymousContexts), Line = declared.Line, Column = declared.Column };

      await AssertReferencesAsync(lookup, [.. declared.Uses.Select(use => (CompilerInsertedAnonymousContexts, use.Line, use.Column, ReferenceKind.Call))]);
      await AssertCallersInAsync(lookup, [.. declared.Uses.Select(use => (use.Caller, CompilerInsertedAnonymousContexts, use.Line, use.Column))]);
   }

   /// <summary>
   /// Each params collection type is built on an anonymous type. The calls pass no, one or several elements, by
   /// position, by name or out of order, in a field initializer, a body, a lambda block, and a collection initializer
   /// element.
   /// </summary>
   [Fact]
   public async Task FindReferencesAndCallers_AddOfParamsCollectionWithoutSourceName_ListEachElement()
   {
      (string Caller, int Line, int Column)[] uses =
      [
         ("Field Field", 32, 70),
         ("Method Fill", 39, 44),
         ("Method Fill", 40, 45),
         ("Method Fill", 40, 67),
         ("Method Fill", 41, 61),
         ("Method Fill", 42, 35),
         ("Method Fill", 43, 79),
         ("Method Fill", 44, 73),
         ("Method Fill", 44, 95),
      ];
      var lookup = new LookupByPosition { FilePath = _fixture.GetPath(CompilerInsertedAnonymousParams), Line = 10, Column = 16 };

      await AssertReferencesAsync(lookup, [.. uses.Select(use => (CompilerInsertedAnonymousParams, use.Line, use.Column, ReferenceKind.Call))]);
      await AssertCallersInAsync(lookup, [.. uses.Select(use => (use.Caller, CompilerInsertedAnonymousParams, use.Line, use.Column))]);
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
