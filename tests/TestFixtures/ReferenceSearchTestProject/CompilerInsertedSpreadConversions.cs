using System.Collections;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace ReferenceSearchTestProject.InsertedSpreadConversions;

// The tests assert every use of each member that they look up, so add no other uses.

public readonly struct SpreadWrap
{
   public static implicit operator SpreadWrap(int value) => default;
}

public class SpreadOrigin
{
   public static implicit operator SpreadWrap(SpreadOrigin origin) => default;
}

public sealed class SpreadDerivedOrigin : SpreadOrigin;

public readonly struct SpreadBox<T>
{
   public static implicit operator SpreadBox<T>(T value) => default;
}

public sealed class SpreadLabel
{
   public static implicit operator SpreadLabel(string text) => new();
}

[CollectionBuilder(typeof(SpreadBuilt), nameof(Create))]
public sealed class SpreadBuilt : IEnumerable<SpreadWrap>
{
   public static SpreadBuilt Create(ReadOnlySpan<SpreadWrap> items) => new();

   public IEnumerator<SpreadWrap> GetEnumerator() => Enumerable.Empty<SpreadWrap>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

// Its iteration type is object, so a spread converts each value to the type that Add takes.
public sealed class SpreadBag : IEnumerable<object>
{
   public void Add(SpreadWrap wrap)
   {
   }

   public void Add((SpreadWrap Wrap, SpreadLabel Label) pair)
   {
   }

   public IEnumerator<object> GetEnumerator() => Enumerable.Empty<object>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class SpreadConversionUses
{
   private static readonly SpreadWrap[] Initial = [.. new[] { 1 }];

   private static readonly (SpreadWrap, SpreadLabel)[] InitialPairs = [.. new[] { (1, "one") }];

   public static SpreadWrap[] ToArray(int[] values) => [.. values];

   public static List<SpreadWrap> ToList(List<int> values) => [.. values];

   public static int ToSpans(int[] values)
   {
      Span<SpreadWrap> span = [.. values];
      ReadOnlySpan<SpreadWrap> readOnly = [.. values];
      return span.Length + readOnly.Length;
   }

   public static IEnumerable<SpreadWrap> ToEnumerable(int[] values) => [.. values];

   public static ImmutableArray<SpreadWrap> ToImmutable(int[] values) => [.. values];

   public static SpreadBuilt ToBuilt(int[] values) => [.. values];

   public static SpreadBag ToBag(int[] values) => [.. values];

   public static T ToGeneric<T>(int[] values) where T : ICollection<SpreadWrap>, new() => [.. values];

   public static SpreadWrap?[] Lifted(int?[] values) => [.. values];

   public static SpreadWrap?[] ToNullable(int[] values) => [.. values];

   public static SpreadWrap[][] Nested(int[] values) => [[.. values]];

   public static SpreadWrap[] FromSpan(ReadOnlySpan<int> values) => [.. values];

   public static SpreadWrap[] Mixed(int[] values) => [1, .. values];

   public static SpreadWrap[] Cast(int[] values) => (SpreadWrap[])[.. values];

   public static Func<SpreadWrap[]> Later(int[] values) => () => [.. values];

   public static SpreadWrap[] FromOrigins(SpreadDerivedOrigin[] origins) => [.. origins];

   public static SpreadBox<int>[] ToBoxes(int[] values) => [.. values];

   public static (SpreadWrap, SpreadLabel)[] ToPairs((int, string)[] pairs) => [.. pairs];

   public static List<(SpreadWrap, SpreadLabel)> ToPairList((int, string)[] pairs) => [.. pairs];

   public static (SpreadWrap, SpreadLabel)?[] ToNullablePairs((int, string)[] pairs) => [.. pairs];

   public static SpreadBag ToPairBag((int, string)[] pairs) => [.. pairs];

   public static SpreadWrap[] Copy(SpreadWrap[] values) => [.. values];

   public static object[] ToObjects(SpreadWrap[] values) => [.. values];
}
