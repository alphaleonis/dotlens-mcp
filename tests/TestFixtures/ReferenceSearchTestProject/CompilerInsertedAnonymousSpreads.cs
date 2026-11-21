using System.Collections.Immutable;

namespace ReferenceSearchTestProject.InsertedAnonymousSpreads;

// The tests assert every use of each member that they look up, so add no other uses.

public readonly struct AnonymousSpreadWrap
{
   public static implicit operator AnonymousSpreadWrap(int value) => default;
}

public static class AnonymousSpreadUses
{
   public static int ToArray<T>(T sample, (T, AnonymousSpreadWrap)[] items) => items.Length;

   public static int ToSpan<T>(T sample, ReadOnlySpan<(T, AnonymousSpreadWrap)> items) => items.Length;

   public static int ToEnumerable<T>(T sample, IEnumerable<(T, AnonymousSpreadWrap)> items) => items.Count();

   public static int ToImmutable<T>(T sample, ImmutableArray<(T, AnonymousSpreadWrap)> items) => items.Length;

   public static int Spread()
   {
      var pairs = new[] { (new { Name = "one" }, 1) };
      return ToArray(new { Name = "two" }, [.. pairs])
         + ToSpan(new { Name = "two" }, [.. pairs])
         + ToEnumerable(new { Name = "two" }, [.. pairs])
         + ToImmutable(new { Name = "two" }, [.. pairs]);
   }
}
