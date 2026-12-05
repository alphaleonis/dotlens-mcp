using System.Collections;
using System.Runtime.CompilerServices;

namespace CoreTestProject.Calls;

// Each method of MultiTokenInsertedCalls makes inserted calls at elements, targets and operands of more than one token,
// of kinds that find-references reports itself.

public sealed class MultiTokenBag : IEnumerable<int>
{
   public void Add(int item) { }

   public void Add(int first, int second) { }

   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class MultiTokenHolder
{
   public MultiTokenBag Items { get; } = new();
}

public sealed class MultiTokenCursor
{
   public int Current => 0;

   public bool MoveNext() => false;
}

public sealed class MultiTokenRows
{
   public MultiTokenCursor GetEnumerator() => new();
}

public sealed class MultiTokenPair
{
   public void Deconstruct(out int first, out int second) => (first, second) = (1, 2);
}

public sealed class MultiTokenNest
{
   public void Deconstruct(out MultiTokenPair inner, out int last) => (inner, last) = (new MultiTokenPair(), 3);
}

public sealed class MultiTokenWaitable
{
   public TaskAwaiter<int> GetAwaiter() => Task.FromResult(1).GetAwaiter();
}

public static class MultiTokenInsertedCalls
{
   private static int Make() => 1;

   public static MultiTokenBag Fill() => new MultiTokenBag { Make() + 1, { 1, 2 }, (3), Make() };

   public static MultiTokenHolder FillNested() => new MultiTokenHolder { Items = { Make() + 4, { 5, 6 } } };

   public static MultiTokenBag Collect(MultiTokenBag other) => [Make() + 7, .. other];

   public static int Loop(MultiTokenHolder holder, MultiTokenRows[] rows)
   {
      var total = 0;
      foreach (var item in holder.Items)
         total += item;
      foreach (var row in rows[0])
         total += row;
      return total;
   }

   public static int Split(MultiTokenNest nest, MultiTokenPair[] pairs)
   {
      var ((first, second), last) = nest;
      (first, second) = pairs[0];
      foreach (var (left, right) in pairs)
         first += left + right;
      return first + second + last;
   }

   public static async Task<int> WaitFor(MultiTokenWaitable[] waitables) => await waitables[0] + await (waitables[0]);

   public static MultiTokenBag FillCreated() => new MultiTokenBag { new int(), { new int(), 8 } };

   public static MultiTokenBag FillTargetTyped() => new() { Make() * 2 };
}
