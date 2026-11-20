using System.Collections;

namespace ReferenceSearchTestProject;

// The tests assert every use of each member that they look up, so add no other uses.

public sealed class GenericReceiverEnumerator : IEnumerator<int>
{
   public int Current => 1;

   object IEnumerator.Current => Current;

   public bool MoveNext() => false;

   public void Reset()
   {
   }

   public void Dispose()
   {
   }
}

public interface IGenericReceiverResource : IDisposable
{
}

public sealed class GenericReceiverResource : IGenericReceiverResource
{
   public void Dispose()
   {
   }
}

public static class GenericReceiverUses
{
   public static int Count<T>(IEnumerable<T> items)
   {
      var count = 0;
      foreach (var item in items)
         count++;
      return count;
   }

   public static int Sum<TCollection>(TCollection items)
      where TCollection : IEnumerable<int>
   {
      var sum = 0;
      foreach (var item in items)
         sum += item;
      return sum;
   }

   public static void Release<TResource>(TResource resource)
      where TResource : IGenericReceiverResource
   {
      using (resource)
      {
      }
   }
}

public sealed class ArrayReceiverEnumerator : IEnumerator<int[]>
{
   public int[] Current => [];

   object IEnumerator.Current => Current;

   public bool MoveNext() => false;

   public void Reset()
   {
   }

   public void Dispose()
   {
   }
}

public static class ArrayReceiverUses
{
   public static int Rows<T>(IEnumerable<T[]> rows)
   {
      var count = 0;
      foreach (var row in rows)
         count += row.Length;
      return count;
   }
}
