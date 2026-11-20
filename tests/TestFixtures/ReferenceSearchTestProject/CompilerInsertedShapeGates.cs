using System.Collections;
using System.Runtime.CompilerServices;

namespace ReferenceSearchTestProject;

// The tests assert every use of each member that they look up, so add no other uses.

[CollectionBuilder(typeof(QueryBagBuilder), "Cast")]
public sealed class QueryBag : IEnumerable<int>
{
   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class QueryBagBuilder
{
   public static QueryBag Cast(ReadOnlySpan<int> items) => new();
}

public sealed class PlainAdder
{
   public void Add(int item)
   {
   }
}

public static class PlainAdderExtensions
{
   public static void Add(this PlainAdder adder, string item)
   {
   }
}

public static class GenericAdderExtensions
{
   public static void Add<T>(this T items, string item)
      where T : IEnumerable<int>
   {
   }
}

public sealed class PlainStarter
{
   public Task Task => Task.CompletedTask;

   public static int Create() => 0;

   public void Start()
   {
   }

   public void SetResult()
   {
   }
}
