using System.Collections;
using System.Runtime.CompilerServices;

namespace ReferenceSearchTestProject.InsertedAnonymousContexts;

// The tests assert every use of each member that they look up, so add no other uses. Each collection type is built on
// an anonymous type, so it has no name in source.

public readonly struct ContextWrap
{
   public static implicit operator ContextWrap(int value) => default;
}

public sealed class ContextBag<T> : IEnumerable<T>
{
   public void Add(T item)
   {
   }

   public IEnumerator<T> GetEnumerator() => Enumerable.Empty<T>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public struct ContextStructBag<T> : IEnumerable<T>
{
   public readonly void Add(T item)
   {
   }

   public readonly IEnumerator<T> GetEnumerator() => Enumerable.Empty<T>().GetEnumerator();

   readonly IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class ContextPairBag<T> : IEnumerable<(T, ContextWrap)>
{
   public void Add((T, ContextWrap) pair)
   {
   }

   public IEnumerator<(T, ContextWrap)> GetEnumerator() => Enumerable.Empty<(T, ContextWrap)>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

// It is no collection, but a target-typed new() can create it, so new() { ... } could be it as well as a ContextBag.
public sealed class ContextHolder<T>;

[InlineArray(2)]
public struct ContextBuffer<T>
{
   private T _element;
}

public static class AnonymousContextUses
{
   private static readonly Func<object> FieldLambda = () => { return ToBag(new { Name = "one" }, [new { Name = "two" }]); };

   private static Func<object> PropertyLambda { get; } = () => { return ToBag(new { Name = "one" }, [new { Name = "two" }]); };

   private static readonly Func<object> LocalFunction = () => { object Make() => ToBag(new { Name = "one" }, [new { Name = "two" }]); return Make(); };

   private static readonly Func<Func<object>> NestedLambda = () => () => { return ToBag(new { Name = "one" }, [new { Name = "two" }]); };

   private static readonly Func<object> PairLambda = () => { var pairs = new[] { (new { Name = "one" }, 1) }; return ToPairBag(new { Name = "two" }, [.. pairs]); };

   public static ContextBag<T> ToBag<T>(T sample, ContextBag<T> items) => items;

   public static ContextStructBag<T>? ToStructBag<T>(T sample, ContextStructBag<T>? items) => items;

   public static ContextPairBag<T> ToPairBag<T>(T sample, ContextPairBag<T> items) => items;

   public static object Choose<T>(T sample, ContextBag<T> items) => items;

   public static object Choose<T>(T sample, ContextHolder<T> holder) => holder;

   public static ContextBuffer<T> Buffer<T>(T item) => default;

   public static void Fill()
   {
      var nullable = ToStructBag(new { Name = "one" }, [new { Name = "two" }]);
      var chosen = Choose(new { Name = "one" }, [new { Name = "two" }]);
      var buffer = Buffer(new { Name = "one" });
      var fromLocal = ToBag(new { Name = "two" }, [.. buffer]);
      var fromCall = ToBag(new { Name = "two" }, [.. Buffer(new { Name = "three" })]);
   }
}
