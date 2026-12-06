using DotLens.Infrastructure;
using DotLens.Infrastructure.Results;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Analysis;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers the foreach loops that the compiler runs by index, over an array, a string, a span or an inline array: the
/// call tools list no call of the enumerator members that such a loop binds to, and find_references still lists the
/// loop under them.
/// </summary>
/// <remarks>
/// ImplicitCalls.LoopsByIndex decides which loops the compiler runs by index. The loops over a List&lt;T&gt;, a source
/// IEnumerable and an IAsyncEnumerable call their enumerators.
/// </remarks>
public class LoopByIndexTests : IClassFixture<LoopByIndexFixtureWorkspace>
{
   private const string Fixture = "LoopsByIndex.cs";

   private const int ArrayLoop = 57;
   private const int StringLoop = 65;
   private const int SpanLoop = 73;
   private const int ReadOnlySpanLoop = 81;
   private const int MultiDimensionalLoop = 89;
   private const int TypeParameterArrayLoop = 97;
   private const int AsSpanLoop = 105;
   private const int InlineArrayLoop = 113;
   private const int ConvertedStringLoop = 121;
   private const int DeconstructingArrayLoop = 129;
   private const int ListLoop = 137;
   private const int FeedLoop = 145;

   private readonly LoopByIndexFixtureWorkspace _fixture;

   public LoopByIndexTests(LoopByIndexFixtureWorkspace fixture)
   {
      _fixture = fixture;
   }

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   [Fact]
   public async Task Diagnostics_LoopByIndexFixture_ReportsNoErrors()
   {
      var compilation = await GetCompilationAsync();

      Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
   }

   public static TheoryData<string, string, string[]> CallerCases => new()
   {
      { "LoopByIndexTestProject.Cursor", "MoveNext", ["FeedLoop 145:7"] },
      { "LoopByIndexTestProject.Cursor", "Current", ["System.Collections.IEnumerator.Current 10:34", "FeedLoop 145:7"] },
      { "LoopByIndexTestProject.Cursor", "System.Collections.IEnumerator.Current", [] },
      { "LoopByIndexTestProject.UncreatedCursor", "MoveNext", ["FeedLoop 145:7"] },
      { "LoopByIndexTestProject.UncreatedCursor", "Current", [] },
      { "LoopByIndexTestProject.Feed", "System.Collections.IEnumerable.GetEnumerator", [] },
      { "System.Collections.IEnumerator", "MoveNext", ["ListLoop 137:7", "FeedLoop 145:7"] },
      { "System.Collections.IEnumerator", "Current", [] },
      { "System.Collections.IEnumerable", "GetEnumerator", [] },
      { "System.Collections.Generic.IEnumerator`1", "Current", ["System.Collections.IEnumerator.Current 10:34", "ListLoop 137:7", "FeedLoop 145:7"] },
      { "System.IDisposable", "Dispose", ["ListLoop 137:7", "FeedLoop 145:7"] },
      { "System.CharEnumerator", "MoveNext", ["FeedLoop 145:7"] },
      { "System.Span`1+Enumerator", "MoveNext", ["FeedLoop 145:7"] },
      { "System.ReadOnlySpan`1+Enumerator", "Current", [] },
      { "System.Span`1", "GetEnumerator", [] },
   };

   /// <summary>
   /// Each member is one that a loop by index binds to, or a source implementation of one, so only the loops over a
   /// List&lt;T&gt; and over Feed remain. The loop over Feed calls IEnumerator.MoveNext, which UncreatedCursor,
   /// CharEnumerator and Span&lt;T&gt;.Enumerator implement.
   /// </summary>
   [Theory]
   [MemberData(nameof(CallerCases))]
   public async Task FindCallers_LoopByIndex_ListsOnlyTheLoopsThatCallAnEnumerator(string type, string member, string[] expected)
   {
      var symbol = await GetMemberAsync(type, member);

      var callers = await ReferenceSearch.FindCallersAsync(symbol, _fixture.Workspace.EnsureSolutionLoaded(), CT);

      Assert.Equivalent(
         expected,
         callers.SelectMany(caller => caller.Locations.Select(location => $"{caller.CallingSymbol?.Name} {Position(location)}")),
         strict: true);
   }

   public static TheoryData<string, string[]> OutgoingCases => new()
   {
      { "Loops.ArrayLoop", [] },
      { "Loops.StringLoop", [] },
      { "Loops.SpanLoop", [] },
      { "Loops.ReadOnlySpanLoop", [] },
      { "Loops.MultiDimensionalLoop", [] },
      { "Loops.TypeParameterArrayLoop", [] },
      { "Loops.AsSpanLoop", ["System.MemoryExtensions.AsSpan<T>(T[]?) 105:36 Explicit"] },
      { "Loops.InlineArrayLoop", [] },
      {
         "Loops.ConvertedStringLoop",
         [
            "LoopByIndexTestProject.Letter.implicit operator LoopByIndexTestProject.Letter(char) 121:23 Conversion",
            "LoopByIndexTestProject.Letter.Value 122:24 Explicit",
         ]
      },
      { "Loops.DeconstructingArrayLoop", ["LoopByIndexTestProject.Pair.Deconstruct(out int, out int) 129:16 Deconstruction"] },
      {
         "Loops.ListLoop",
         [
            "System.Collections.Generic.List<T>.GetEnumerator() 137:7 ForEach",
            "System.Collections.Generic.List<T>.Enumerator.MoveNext() 137:7 ForEach",
            "System.Collections.Generic.List<T>.Enumerator.Current 137:7 ForEach",
            "System.Collections.Generic.List<T>.Enumerator.Dispose() 137:7 ForEach",
         ]
      },
      {
         "Loops.FeedLoop",
         [
            "LoopByIndexTestProject.Feed.GetEnumerator() 145:7 ForEach",
            "System.Collections.IEnumerator.MoveNext() 145:7 ForEach",
            "System.Collections.Generic.IEnumerator<T>.Current 145:7 ForEach",
            "System.IDisposable.Dispose() 145:7 ForEach",
            "LoopByIndexTestProject.Cursor.MoveNext() 145:7 ForEach through System.Collections.IEnumerator.MoveNext()",
            "LoopByIndexTestProject.Cursor.Current 145:7 ForEach through System.Collections.Generic.IEnumerator<T>.Current",
            "LoopByIndexTestProject.Cursor.Dispose() 145:7 ForEach through System.IDisposable.Dispose()",
            "LoopByIndexTestProject.UncreatedCursor.MoveNext() 145:7 ForEach through System.Collections.IEnumerator.MoveNext()",
         ]
      },
      {
         "Loops.AsyncLoop",
         [
            "System.Collections.Generic.IAsyncEnumerable<T>.GetAsyncEnumerator(System.Threading.CancellationToken) 153:7 ForEach",
            "System.Collections.Generic.IAsyncEnumerator<T>.MoveNextAsync() 153:7 ForEach",
            "System.Collections.Generic.IAsyncEnumerator<T>.Current 153:7 ForEach",
            "System.IAsyncDisposable.DisposeAsync() 153:7 ForEach",
            "System.Threading.Tasks.ValueTask<TResult>.GetAwaiter() 153:7 Await",
            "System.Runtime.CompilerServices.ValueTaskAwaiter<TResult>.IsCompleted 153:7 Await",
            "System.Runtime.CompilerServices.ValueTaskAwaiter<TResult>.GetResult() 153:7 Await",
            "System.Threading.Tasks.ValueTask.GetAwaiter() 153:7 Await",
            "System.Runtime.CompilerServices.ValueTaskAwaiter.IsCompleted 153:7 Await",
            "System.Runtime.CompilerServices.ValueTaskAwaiter.GetResult() 153:7 Await",
            "System.Runtime.CompilerServices.ICriticalNotifyCompletion.UnsafeOnCompleted(System.Action) 153:7 Await",
         ]
      },
   };

   /// <summary>
   /// The element conversion of a string loop and the Deconstruct calls of an array loop stay listed. An await foreach
   /// cannot loop over an array, a string or a span.
   /// </summary>
   [Theory]
   [MemberData(nameof(OutgoingCases))]
   public async Task GetOutgoingCalls_LoopByIndex_ListsNoEnumeratorMember(string method, string[] expected)
   {
      var symbol = (await new SymbolLookupService(_fixture.Workspace)
         .FindSingleAsync<IMethodSymbol>(new LookupByName { Name = method }, LookupFilters.CallableMethod, CT)).Symbol;

      var calls = await OutgoingCalls.FindAsync(symbol, _fixture.Workspace.EnsureSolutionLoaded(), CT);

      Assert.Equivalent(
         expected,
         calls.Select(call => $"{call.Callee.ToDisplayString()} {Position(call.Location)} {call.Kind}"
            + (call.Through is { } through ? $" through {through.ToDisplayString()}" : "")),
         strict: true);
   }

   /// <summary>
   /// find_callers on each source callee of the fixture's loops lists exactly the sites that get_outgoing_calls lists
   /// under it, with the same member it goes through.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_LoopByIndex_ListEachOtherInBothDirections()
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var loops = (await GetCompilationAsync()).GetTypeByMetadataName("LoopByIndexTestProject.Loops")
         ?? throw new InvalidOperationException("The fixture declares Loops");
      var listed = new List<(string Callee, string Method, string Position, string? Through)>();
      var callees = new Dictionary<string, ISymbol>();
      foreach (var method in loops.GetMembers().OfType<IMethodSymbol>().Where(method => method.MethodKind == MethodKind.Ordinary))
      {
         foreach (var call in (await OutgoingCalls.FindAsync(method, solution, CT)).Where(call => call.Callee.Locations.Any(location => location.IsInSource)))
         {
            callees.TryAdd(call.Callee.ToDisplayString(), call.Callee);
            listed.Add((call.Callee.ToDisplayString(), method.Name, Position(call.Location), call.Through?.ToDisplayString()));
         }
      }

      var reported = new List<(string Callee, string Method, string Position, string? Through)>();
      foreach (var (name, callee) in callees)
      {
         foreach (var caller in await ReferenceSearch.FindCallersAsync(callee, solution, CT))
         {
            if (caller.CallingSymbol is IMethodSymbol { ContainingType.Name: "Loops" } method)
               reported.AddRange(caller.Sites.Select(site => (name, method.Name, Position(site.Location), site.Through?.ToDisplayString())));
         }
      }

      Assert.Equivalent(
         new[]
         {
            ("LoopByIndexTestProject.Letter.implicit operator LoopByIndexTestProject.Letter(char)", "ConvertedStringLoop", "121:23", (string?)null),
            ("LoopByIndexTestProject.Letter.Value", "ConvertedStringLoop", "122:24", null),
            ("LoopByIndexTestProject.Pair.Deconstruct(out int, out int)", "DeconstructingArrayLoop", "129:16", null),
            ("LoopByIndexTestProject.Feed.GetEnumerator()", "FeedLoop", "145:7", null),
            ("LoopByIndexTestProject.Cursor.MoveNext()", "FeedLoop", "145:7", "System.Collections.IEnumerator.MoveNext()"),
            ("LoopByIndexTestProject.Cursor.Current", "FeedLoop", "145:7", "System.Collections.Generic.IEnumerator<T>.Current"),
            ("LoopByIndexTestProject.Cursor.Dispose()", "FeedLoop", "145:7", "System.IDisposable.Dispose()"),
            ("LoopByIndexTestProject.UncreatedCursor.MoveNext()", "FeedLoop", "145:7", "System.Collections.IEnumerator.MoveNext()"),
         },
         listed,
         strict: true);
      Assert.Equivalent(listed, reported, strict: true);
   }

   [Fact]
   public async Task AnalyzeMethod_LoopByIndex_ListsNoEnumeratorMember()
   {
      var tool = new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace));

      var result = await tool.AnalyzeMethodAsync(new LookupByName { Name = "Loops.DeconstructingArrayLoop" }, IncludeCalls.Outgoing, cancellationToken: CT);

      var calls = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls");
      Assert.Equal(
         [("LoopByIndexTestProject.Pair", "Deconstruct", DeconstructingArrayLoop, 16, OutgoingCallKind.Deconstruction)],
         calls.Select(call => (call.Symbol.ContainingType, call.Symbol.Name, call.CallSite.Line, call.CallSite.Column, call.Kind)));
      Assert.Equal(1, result.Data.OutgoingCallCount);
   }

   /// <summary>
   /// analyze_method lists the callers that find_callers lists, though find_references lists the array loops under the
   /// enumerators' MoveNext.
   /// </summary>
   [Theory]
   [InlineData("Cursor.MoveNext")]
   [InlineData("UncreatedCursor.MoveNext")]
   public async Task AnalyzeMethod_LoopByIndex_ListsOnlyTheLoopsThatCallAnEnumeratorAsCallers(string method)
   {
      var tool = new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace));

      var result = await tool.AnalyzeMethodAsync(new LookupByName { Name = method }, IncludeCalls.Incoming, ToolResultVerbosity.Full, cancellationToken: CT);

      var callers = result.Data.Callers ?? throw new InvalidOperationException("Full verbosity lists callers");
      Assert.Equal([(Fixture, FeedLoop, 7)], callers.Select(caller => (Path.GetFileName(caller.FilePath), caller.Line, caller.Column)));
      Assert.Equal(1, result.Data.CallerCount);
   }

   /// <summary>
   /// Nothing creates UncreatedCursor, so find_unused_code reports the type. Its interface implementations count as used
   /// through it, see UsageAnalysis.GetReferrersAsync, whatever their callers.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_LoopByIndex_ReportsTheUncreatedEnumeratorButNotItsMembers()
   {
      var result = await new FindUnusedCodeTool(_fixture.Workspace).FindUnusedCodeAsync(
         includeInternal: true, includePrivate: true, verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

      Assert.Equivalent(
         new[]
         {
            ("Loops", 52),
            ("ArrayLoop", 54),
            ("StringLoop", 62),
            ("SpanLoop", 70),
            ("ReadOnlySpanLoop", 78),
            ("MultiDimensionalLoop", 86),
            ("TypeParameterArrayLoop", 94),
            ("AsSpanLoop", 102),
            ("InlineArrayLoop", 110),
            ("ConvertedStringLoop", 118),
            ("DeconstructingArrayLoop", 126),
            ("ListLoop", 134),
            ("FeedLoop", 142),
            ("AsyncLoop", 150),
            (".ctor", 37),
            ("UncreatedCursor", 159),
         },
         result.Data.UnusedSymbols.Select(symbol => (symbol.Name, symbol.Location?.Line ?? 0)),
         strict: true);
   }

   public static TheoryData<string, string, int[]> ReferenceCases => new()
   {
      {
         "System.Collections.IEnumerator", "MoveNext",
         [
            ArrayLoop, StringLoop, SpanLoop, ReadOnlySpanLoop, MultiDimensionalLoop, TypeParameterArrayLoop, AsSpanLoop,
            InlineArrayLoop, ConvertedStringLoop, DeconstructingArrayLoop, ListLoop, FeedLoop,
         ]
      },
      { "System.Collections.IEnumerator", "Current", [ArrayLoop, MultiDimensionalLoop, TypeParameterArrayLoop, DeconstructingArrayLoop] },
      { "LoopByIndexTestProject.Cursor", "MoveNext", [ArrayLoop, MultiDimensionalLoop, TypeParameterArrayLoop, DeconstructingArrayLoop, FeedLoop] },
   };

   /// <summary>
   /// find_references lists each loop under the member it binds to and under a source implementation of that member.
   /// </summary>
   [Theory]
   [MemberData(nameof(ReferenceCases))]
   public async Task FindReferences_LoopByIndex_StillListsTheLoopsUnderTheMembersTheyBindTo(string type, string member, int[] lines)
   {
      var symbol = await GetMemberAsync(type, member);

      var references = await ReferenceSearch.FindReferencesAsync(symbol, _fixture.Workspace.EnsureSolutionLoaded(), CT);

      Assert.Equivalent(
         lines.Select(line => (Fixture, $"{line}:7", true)),
         references.Select(reference => (Path.GetFileName(reference.Location.SourceTree?.FilePath), Position(reference.Location), reference.IsImplicit)),
         strict: true);
   }

   private async Task<Compilation> GetCompilationAsync() =>
      await Assert.Single(_fixture.Workspace.EnsureSolutionLoaded().Projects).GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The fixture project compiles");

   private async Task<ISymbol> GetMemberAsync(string type, string member)
   {
      var found = (await GetCompilationAsync()).GetTypeByMetadataName(type) ?? throw new InvalidOperationException($"No type {type}");
      return Assert.Single(found.GetMembers(member));
   }

   private static string Position(Location location)
   {
      var start = location.GetLineSpan().StartLinePosition;
      return $"{start.Line + 1}:{start.Character + 1}";
   }
}
