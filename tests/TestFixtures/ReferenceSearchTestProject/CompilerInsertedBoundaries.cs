using System.Collections;

namespace ReferenceSearchTestProject;

// The tests assert every use of each member that they look up, so add no other uses.

public sealed class BoundaryResource : IDisposable
{
   public void Dispose()
   {
   }
}

public sealed class BoundarySequence
{
   public BoundaryEnumerator GetEnumerator() => new();
}

public class BoundaryEnumerator : IEnumerator<int>
{
   public int Current => 1;

   object IEnumerator.Current => Current;

   public bool MoveNext() => false;

   public void Reset()
   {
   }

   public virtual void Dispose()
   {
   }
}

public sealed class BoundaryDerivedEnumerator : BoundaryEnumerator
{
   public override void Dispose()
   {
   }
}

public sealed class BoundaryCollection : IReadOnlyCollection<int>
{
   public int Count => 1;

   public int this[int index] => index;

   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class BoundaryUses
{
   public static int Loops(BoundarySequence sequence, IEnumerable<int> numbers, List<int> list)
   {
      var sum = 0;
      foreach (var item in sequence)
         sum += item;
      foreach (var item in numbers)
         sum += item;
      foreach (var item in list)
         sum += item;
      return sum;
   }

   public static int Counts(BoundaryCollection collection, List<int> list) =>
      collection[^1] + list[^1] + (collection is [_, ..] ? 1 : 0) + (list is [_, ..] ? 1 : 0);
}
