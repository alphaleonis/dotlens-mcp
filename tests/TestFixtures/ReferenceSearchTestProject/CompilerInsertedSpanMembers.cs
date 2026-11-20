using System.Collections;
using System.Runtime.CompilerServices;

namespace ReferenceSearchTestProject;

// The tests assert every use of each member that they look up, so add no other uses.

public static class SpanQueryExtensions
{
   public static IEnumerable<T> Cast<T>(this ReadOnlySpan<object> source) => [];
}

[CollectionBuilder(typeof(SpanBagBuilder), "Create")]
public interface ISpanBag : IEnumerable<int>
{
}

public sealed class SpanBag : ISpanBag
{
   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class SpanBagBuilder
{
   public static SpanBag Create(ReadOnlySpan<int> items) => new();
}

public static class SpanHelpers
{
   public static int Sum(ReadOnlySpan<int> values) => values.Length;
}

public static class SpanMemberUses
{
   public static IEnumerable<int> Query(ReadOnlySpan<object> source) => from int item in source select item;

   public static void Bag() => Take(1, 2);

   public static void Take(params ISpanBag items)
   {
   }

   [AsyncMethodBuilder(typeof(OverrideTaskBuilder))]
   public static async void Fire()
   {
      await Task.Yield();
   }

   public static void Nested()
   {
      Action fire = [AsyncMethodBuilder(typeof(OverrideTaskBuilder))] async void () => await Task.Yield();
      fire();
      Local();

      [AsyncMethodBuilder(typeof(OverrideTaskBuilder))]
      async void Local() => await Task.Yield();
   }

   [AsyncMethodBuilder(typeof(BuiltValueTaskBuilder<>))]
   public static async IAsyncEnumerable<int> Stream()
   {
      await Task.Yield();
      yield return 1;
   }
}
