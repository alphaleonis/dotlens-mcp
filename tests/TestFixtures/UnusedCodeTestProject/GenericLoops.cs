using System.Collections;

namespace UnusedCodeTestProject;

internal sealed class LoopEnumerator : IEnumerator<int>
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

internal sealed class LoopSequence : IEnumerable<int>
{
   public IEnumerator<int> GetEnumerator() => new LoopEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal static class GenericLoopUses
{
   [System.Runtime.CompilerServices.ModuleInitializer]
   internal static void Run() => Console.WriteLine(Count(new LoopSequence()));

   private static int Count<T>(IEnumerable<T> items)
   {
      var count = 0;
      foreach (var item in items)
         count++;
      return count;
   }
}
