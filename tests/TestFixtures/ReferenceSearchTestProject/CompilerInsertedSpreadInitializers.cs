namespace ReferenceSearchTestProject.InsertedSpreads;

// The tests assert every use of each member that they look up, so add no other uses.

public sealed class SpreadNestedSource
{
   public SpreadNestedEnumerator GetEnumerator() => new();
}

public sealed class SpreadNestedEnumerator
{
   private bool _done;

   public int Current => 1;

   public bool MoveNext()
   {
      var more = !_done;
      _done = true;
      return more;
   }
}

public sealed class SpreadNestedItems : IEnumerable<int>
{
   private readonly List<int> _items = [];

   public void Add(int item) => _items.Add(item);

   public IEnumerator<int> GetEnumerator() => _items.GetEnumerator();

   System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class SpreadNestedUses
{
   private static readonly int[] Looped = [.. Make(() => { foreach (var item in new[] { 1 }) { } })];

   private static readonly SpreadNestedItems Items = [Pick(new[] { 2 }), .. Make(() => { foreach (var item in new[] { 3 }) { } })];

   public static int[] Property { get; } = [.. Make(() => { foreach (var item in new[] { 4 }) { } })];

   private static int Pick(int[] items) => items.Length;

   private static SpreadNestedSource Make(Action action)
   {
      action();
      return new();
   }
}
