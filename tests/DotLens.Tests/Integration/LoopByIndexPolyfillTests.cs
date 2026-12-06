using DotLens.Tools.Intelligence;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers a foreach over a System.Span&lt;T&gt; or System.ReadOnlySpan&lt;T&gt; declared in source. The compiler runs it by
/// index only when the span has an int Length and an int indexer that returns by ref or ref readonly; the emitted IL of
/// each other case calls GetEnumerator, MoveNext and Current.
/// </summary>
public class LoopByIndexPolyfillTests
{
   private const string Loop = "Run 26:7";

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   public static TheoryData<string, string, string, bool, bool> SpanCases => new()
   {
      { "Span", "", "T", true, true },
      { "ReadOnlySpan", "", "T", true, true },
      { "Span", "ref ", "ref T", false, true },
      { "Span", "ref ", "ref T", true, false },
      { "ReadOnlySpan", "ref ", "ref readonly T", true, false },
      { "Span", "ref ", "ref readonly T", true, false },
      { "ReadOnlySpan", "ref ", "ref T", true, false },
   };

   [Theory]
   [MemberData(nameof(SpanCases))]
   public async Task FindCallers_LoopByIndex_SourceSpanRunsByIndexOnlyWithLengthAndARefIndexer(
      string span, string modifiers, string indexer, bool hasLength, bool callsEnumerator)
   {
      using var workspace = CreateWorkspace(span, modifiers, indexer, hasLength);
      var solution = workspace.CurrentSolution;
      var spanType = await GetSpanAsync(solution, span);
      var enumerator = Assert.Single(spanType.GetTypeMembers("Enumerator"));

      foreach (var member in new[] { Assert.Single(spanType.GetMembers("GetEnumerator")), Assert.Single(enumerator.GetMembers("MoveNext")), Assert.Single(enumerator.GetMembers("Current")) })
      {
         var callers = await ReferenceSearch.FindCallersAsync(member, solution, CT);

         Assert.Equal(
            callsEnumerator ? [Loop] : [],
            callers.SelectMany(caller => caller.Locations.Select(location => $"{caller.CallingSymbol?.Name} {Position(location)}")));
      }
   }

   [Theory]
   [MemberData(nameof(SpanCases))]
   public async Task GetOutgoingCalls_LoopByIndex_SourceSpanRunsByIndexOnlyWithLengthAndARefIndexer(
      string span, string modifiers, string indexer, bool hasLength, bool callsEnumerator)
   {
      using var workspace = CreateWorkspace(span, modifiers, indexer, hasLength);
      var solution = workspace.CurrentSolution;
      var compilation = await Assert.Single(solution.Projects).GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
      var run = Assert.Single(compilation.Assembly.GetTypeByMetadataName("Uses")?.GetMembers("Run") ?? []);

      var calls = await OutgoingCalls.FindAsync((IMethodSymbol)run, solution, CT);

      string[] enumeratorCalls =
      [
         $"System.{span}<T>.GetEnumerator() 26:7 ForEach",
         $"System.{span}<T>.Enumerator.MoveNext() 26:7 ForEach",
         $"System.{span}<T>.Enumerator.Current 26:7 ForEach",
      ];
      string[] expected = [$"System.{span}<T>.{span}(T[]) 26:36 Explicit", .. callsEnumerator ? enumeratorCalls : []];
      Assert.Equivalent(
         expected,
         calls.Select(call => $"{call.Callee.ToDisplayString()} {Position(call.Location)} {call.Kind}"),
         strict: true);
   }

   /// <summary>
   /// The project also references the framework's spans; the compiler and GetTypeByMetadataName take the source one.
   /// </summary>
   private static AdhocWorkspace CreateWorkspace(string span, string modifiers, string indexer, bool hasLength)
   {
      var length = hasLength ? "public int Length => _items.Length;" : "";
      var reference = indexer.StartsWith("ref ", StringComparison.Ordinal) ? "ref " : "";
      var code = $$"""
         namespace System
         {
            public {{modifiers}}struct {{span}}<T>
            {
               private readonly T[] _items;
               public {{span}}(T[] items) => _items = items;
               {{length}}
               public {{indexer}} this[int index] => {{reference}}_items[index];
               public Enumerator GetEnumerator() => new(_items);
               public struct Enumerator
               {
                  private readonly T[] _items;
                  private int _index;
                  public Enumerator(T[] items) { _items = items; _index = -1; }
                  public bool MoveNext() => ++_index < _items.Length;
                  public T Current => _items[_index];
               }
            }
         }

         public static class Uses
         {
            public static int Run(int[] values)
            {
               var count = 0;
               foreach (var _ in new System.{{span}}<int>(values))
                  count++;
               return count;
            }
         }
         """;
      return TestHelpers.CreateWorkspaceWithCode(code).workspace;
   }

   private static async Task<INamedTypeSymbol> GetSpanAsync(Solution solution, string span)
   {
      var compilation = await Assert.Single(solution.Projects).GetCompilationAsync(CT) ?? throw new InvalidOperationException("The project compiles");
      Assert.Empty(compilation.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
      return compilation.Assembly.GetTypeByMetadataName($"System.{span}`1") ?? throw new InvalidOperationException($"The project declares System.{span}`1");
   }

   private static string Position(Location location)
   {
      var start = location.GetLineSpan().StartLinePosition;
      return $"{start.Line + 1}:{start.Character + 1}";
   }
}
