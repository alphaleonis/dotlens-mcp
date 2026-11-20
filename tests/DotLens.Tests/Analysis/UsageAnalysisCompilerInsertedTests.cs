using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers find_unused_code on members that only the calls the compiler inserts use: user-defined compound assignment
/// operators and the enumeration of a spread.
/// </summary>
public class UsageAnalysisCompilerInsertedTests
{
   /// <summary>
   /// Code outside the holders uses each operator once, and each holder is internal, so it is no root.
   /// </summary>
   [Fact]
   public async Task FindUnused_HolderOfExtensionCompoundAssignmentOperators_IsUsed()
   {
      const string source = """
         internal sealed class Tally
         {
            public int Total;
         }

         internal static class TallyOperators
         {
            extension(Tally tally)
            {
               public void operator +=(int amount) => tally.Total += amount;
            }
         }

         internal static class TallyIncrements
         {
            extension(Tally tally)
            {
               public void operator ++() => tally.Total++;
            }
         }

         internal static class TallyUnused
         {
            extension(Tally tally)
            {
               public void operator -=(int amount) => tally.Total -= amount;
            }
         }

         public static class Live
         {
            public static int Run()
            {
               var tally = new Tally();
               tally += 2;
               tally++;
               return tally.Total;
            }
         }
         """;

      var unused = await UsageAnalysisSource.FindUnusedAsync(source, "Tally", "TallyOperators", "TallyIncrements", "TallyUnused");

      Assert.Equal(["TallyUnused"], unused);
   }

   /// <summary>
   /// Only spreads enumerate the internal sequences. A Count beside a Length goes uncalled, as the compiler takes the
   /// Length.
   /// </summary>
   [Fact]
   public async Task FindUnused_MembersThatOnlyASpreadCalls_AreUsed()
   {
      const string source = """
         internal sealed class Counted
         {
            public int Count => 1;

            public CountedEnumerator GetEnumerator() => new();
         }

         internal ref struct CountedEnumerator
         {
            private bool _done;

            public readonly int Current => 1;

            public bool MoveNext()
            {
               var more = !_done;
               _done = true;
               return more;
            }

            public readonly void Dispose()
            {
            }
         }

         internal sealed class Measured
         {
            public int Length => 1;

            public int Count => 1;

            public CountedEnumerator GetEnumerator() => new();
         }

         public static class Live
         {
            public static int[] Run() => [.. new Counted(), .. new Measured()];
         }
         """;

      var unused = await UsageAnalysisSource.FindUnusedAsync(source, "Counted", "CountedEnumerator", "Measured");

      Assert.Equal(["Measured.Count"], unused);
   }

   /// <summary>
   /// The spread sits in a field initializer, and its operand holds a lambda with a foreach of its own, which the
   /// speculative bind of the spread copies.
   /// </summary>
   [Fact]
   public async Task FindUnused_SpreadInInitializerWithNestedLoop_CountsItsEnumeration()
   {
      const string source = """
         using System;

         internal sealed class Source
         {
            public Enumerator GetEnumerator() => new();
         }

         internal sealed class Enumerator
         {
            public int Current => 1;

            public bool MoveNext() => false;
         }

         public static class Live
         {
            public static readonly int[] Values = [.. Make(() => { foreach (var item in new[] { 1 }) { } })];

            private static Source Make(Action action)
            {
               action();
               return new();
            }
         }
         """;

      var unused = await UsageAnalysisSource.FindUnusedAsync(source, "Source", "Enumerator");

      Assert.Empty(unused);
   }

   /// <summary>
   /// Bag implements each collection member explicitly, so only the framework methods that lowering hands the spread
   /// to, such as Enumerable.ToArray, reach them through the interfaces.
   /// </summary>
   [Fact]
   public async Task FindUnused_ExplicitCollectionMembersThatASpreadReachesThroughInterfaces_AreUsed()
   {
      const string source = """
         using System.Collections;
         using System.Collections.Generic;

         internal sealed class Bag : ICollection<int>
         {
            int ICollection<int>.Count => 1;

            bool ICollection<int>.IsReadOnly => true;

            void ICollection<int>.CopyTo(int[] array, int arrayIndex) => array[arrayIndex] = 1;

            void ICollection<int>.Add(int item)
            {
            }

            void ICollection<int>.Clear()
            {
            }

            bool ICollection<int>.Contains(int item) => item == 1;

            bool ICollection<int>.Remove(int item) => false;

            IEnumerator<int> IEnumerable<int>.GetEnumerator() => new List<int> { 1 }.GetEnumerator();

            IEnumerator IEnumerable.GetEnumerator() => new List<int> { 1 }.GetEnumerator();
         }

         public static class Live
         {
            public static int[] Run() => [.. new Bag()];
         }
         """;

      var unused = await UsageAnalysisSource.FindUnusedAsync(source, "Bag");

      Assert.Empty(unused);
   }
}
