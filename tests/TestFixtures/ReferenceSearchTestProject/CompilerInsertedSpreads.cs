using System.Collections.Immutable;

namespace ReferenceSearchTestProject.InsertedSpreads;

// The tests assert every use of each member that they look up, so add no other uses.

public sealed class SpreadCounted
{
   public int Count => 2;

   public SpreadCountedEnumerator GetEnumerator() => new();
}

public sealed class SpreadCountedEnumerator : IDisposable
{
   private int _index;

   public int Current => _index;

   public bool MoveNext() => _index++ < 2;

   public void Dispose()
   {
   }
}

public sealed class SpreadMeasured
{
   public int Length => 1;

   public int Count => 1;

   public SpreadMeasuredEnumerator GetEnumerator() => new();
}

public ref struct SpreadMeasuredEnumerator
{
   private bool _done;

   public readonly int Current => 7;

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

public sealed class SpreadExtended
{
   public int Count => 2;
}

public static class SpreadExtendedExtensions
{
   extension(SpreadExtended extended)
   {
      public SpreadCountedEnumerator GetEnumerator() => new();
   }
}

public interface ISpreadSource
{
   SpreadCountedEnumerator GetEnumerator();
}

public sealed class SpreadSequence : ISpreadSource
{
   public SpreadCountedEnumerator GetEnumerator() => new();
}

public static class SpreadUses
{
   private static readonly int[] Initial = [.. new SpreadCounted()];

   public static int[] ToArray(SpreadCounted counted) => [.. counted];

   public static List<int> ToList(SpreadMeasured measured) => [0, .. measured];

   public static ImmutableArray<int> ToImmutable(SpreadExtended extended) => [.. extended];

   public static IEnumerable<int> FromSources(ISpreadSource source, SpreadSequence sequence) => [.. source, .. sequence];

   public static Func<int[]> Later(SpreadCounted counted) => () => [.. counted];

   public static int[] Constrained<T>(T values) where T : ISpreadSource => [.. values];

   public static int[] Copy(int[] values) => [.. values];
}
