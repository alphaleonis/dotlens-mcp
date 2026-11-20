using System.Collections;
using System.Runtime.CompilerServices;

namespace ReferenceSearchTestProject;

// The tests assert every use of each member that they look up, so add no other uses.

public sealed class CollectedItems : IEnumerable<int>
{
   public CollectedItems()
   {
   }

   public void Add(long item)
   {
   }

   public void Add(short item)
   {
   }

   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class ExtendedItems : IEnumerable<int>
{
   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class ExtendedItemsExtensions
{
   public static void Add(this ExtendedItems items, int item)
   {
   }
}

public sealed class BlockItems : IEnumerable<int>
{
   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class BlockItemsExtensions
{
   extension(BlockItems items)
   {
      public void Add(int item)
      {
      }
   }
}

public interface ICollectedItems : IEnumerable<int>
{
   void Add(int item);
}

public sealed class CollectedImplementation : ICollectedItems
{
   public void Add(int item)
   {
   }

   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class OtherCollectedImplementation : ICollectedItems
{
   public void Add(int item)
   {
   }

   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

[CollectionBuilder(typeof(BuiltItemsBuilder), "Create")]
public sealed class BuiltItems : IEnumerable<int>
{
   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class BuiltItemsBuilder
{
   public static BuiltItems Create(ReadOnlySpan<int> items) => new();
}

public class CollectedBase(CollectedItems items)
{
   public CollectedItems Items => items;
}

public sealed class CollectedDerived() : CollectedBase([7]);

public static class CollectionUses
{
   private static readonly CollectedItems Seeded = [6];

   public static void Elements(int value, int[] ints, short[] shorts)
   {
      CollectedItems items = [1, value, .. ints, .. shorts];
      Func<CollectedItems> make = () => [8];
      ExtendedItems extended = [3];
      BlockItems block = [4];
      OtherCollectedImplementation other = [5];
      BuiltItems built = [9];
   }

   public static void Arguments(int value)
   {
      Collect(2, value);
      Collect();
      Build(10);
   }

   public static T Generic<T>()
      where T : ICollectedItems, new() => [11];

   public static void Collect(params CollectedItems items)
   {
   }

   public static void Build(params BuiltItems items)
   {
   }
}

public class CollectedHolder
{
   public CollectedHolder(params CollectedItems items)
   {
   }

   public int this[params CollectedItems items] => 0;
}

public sealed class CollectedHolderDerived : CollectedHolder
{
   public CollectedHolderDerived()
      : base(12)
   {
   }
}

public sealed class CollectedHolderPrimary() : CollectedHolder(16);

public static class CollectedHolderUses
{
   public static int Hold(CollectedHolder? holder) => new CollectedHolder(13)[14] + (holder?[15] ?? 0);
}
