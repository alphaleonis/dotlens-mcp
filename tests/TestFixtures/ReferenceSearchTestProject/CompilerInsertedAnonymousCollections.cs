using System.Collections;

namespace ReferenceSearchTestProject.InsertedAnonymousCollections;

// The tests assert every use of each member that they look up, so add no other uses. Each collection type is built on
// an anonymous type, so it has no name in source.

public readonly struct AnonymousElementWrap
{
   public static implicit operator AnonymousElementWrap(int value) => default;
}

// Its iteration type is object, so an element binds to the Add that fits it.
public sealed class AnonymousBag<T> : IEnumerable<object>
{
   public void Add(T item)
   {
   }

   public void Add(string text)
   {
   }

   public IEnumerator<object> GetEnumerator() => Enumerable.Empty<object>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class AnonymousGenericBag<T> : IEnumerable<T>
{
   public void Add<TItem>(TItem item)
   {
   }

   public IEnumerator<T> GetEnumerator() => Enumerable.Empty<T>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class AnonymousExtendedBag<T> : IEnumerable<T>
{
   public IEnumerator<T> GetEnumerator() => Enumerable.Empty<T>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class AnonymousExtendedBagExtensions
{
   public static void Add<T>(this AnonymousExtendedBag<T> bag, T item)
   {
   }
}

public sealed class AnonymousParamsBag<T> : IEnumerable<T>
{
   public void Add(params T[] items)
   {
   }

   public IEnumerator<T> GetEnumerator() => Enumerable.Empty<T>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class AnonymousPairBag<T> : IEnumerable<(T, AnonymousElementWrap)>
{
   public void Add((T, AnonymousElementWrap) pair)
   {
   }

   public IEnumerator<(T, AnonymousElementWrap)> GetEnumerator() => Enumerable.Empty<(T, AnonymousElementWrap)>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

// It implements its enumeration explicitly only, so its elements can be named only through the interface.
public sealed class AnonymousHiddenSource<T>(T item) : IEnumerable<T>
{
   IEnumerator<T> IEnumerable<T>.GetEnumerator() => Enumerable.Repeat(item, 1).GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => Enumerable.Repeat(item, 1).GetEnumerator();
}

public class AnonymousBagHolder(object bag)
{
   public object Bag { get; } = bag;
}

public sealed class AnonymousBagInitializer : AnonymousBagHolder
{
   public AnonymousBagInitializer() : base(AnonymousCollectionUses.ToBag(new { Name = "one" }, [new { Name = "two" }]))
   {
   }
}

public sealed class AnonymousBagPrimary() : AnonymousBagHolder(AnonymousCollectionUses.ToBag(new { Name = "one" }, [new { Name = "two" }]));

public static class AnonymousCollectionUses
{
   private static readonly object Field = ToBag(new { Name = "one" }, [new { Name = "two" }]);

   private static object Property { get; } = ToPairBag(new { Name = "one" }, [.. new[] { (new { Name = "two" }, 1) }]);

   public static AnonymousBag<T> ToBag<T>(T sample, AnonymousBag<T> items) => items;

   public static AnonymousGenericBag<T> ToGenericBag<T>(T sample, AnonymousGenericBag<T> items) => items;

   public static AnonymousExtendedBag<T> ToExtendedBag<T>(T sample, AnonymousExtendedBag<T> items) => items;

   public static AnonymousParamsBag<T> ToParamsBag<T>(T sample, AnonymousParamsBag<T> items) => items;

   public static AnonymousPairBag<T> ToPairBag<T>(T sample, AnonymousPairBag<T> items) => items;

   public static AnonymousHiddenSource<T> Hide<T>(T item) => new(item);

   public static List<(T, AnonymousElementWrap)> ToPairList<T>(T sample, List<(T, AnonymousElementWrap)> items) => items;

   public static TCollection ToGeneric<TCollection>() where TCollection : ICollection<(object, AnonymousElementWrap)>, new()
   {
      var pairs = new[] { (new { Name = "one" }, 1) };
      return [.. pairs];
   }

   public static object Arrow() => ToBag(new { Name = "one" }, [.. AnonymousPatterns.Of(new { Name = "two" })]);

   public static void Fill()
   {
      var names = new[] { new { Name = "one" } };
      var pairs = new[] { (new { Name = "one" }, 1) };
      var bag = ToBag(new { Name = "two" }, [new { Name = "three" }, "text", .. names]);
      var generic = ToGenericBag(new { Name = "two" }, [new { Name = "three" }, .. names]);
      var extended = ToExtendedBag(new { Name = "two" }, [new { Name = "three" }, .. names]);
      var multiple = ToParamsBag(new { Name = "two" }, [new { Name = "three" }, .. names]);
      var pairBag = ToPairBag(new { Name = "two" }, [.. pairs]);
      var pairList = ToPairList(new { Name = "two" }, [.. pairs.AsSpan()]);
      var nested = ToBag(new { Inner = new { Name = "two" } }, [new { Inner = new { Name = "three" } }]);
      var hidden = ToBag(new { Name = "two" }, [.. Hide(names[0])]);
      var lazy = names.Select(name => ToBag(name, [name, .. names]));
      AnonymousBag<object> objects = [.. names];
   }
}

// Its enumerator has no Dispose, so a spread of it calls its pattern members only.
public readonly struct AnonymousPatternSource<T>(T item)
{
   public AnonymousPatternEnumerator<T> GetEnumerator() => new(item);
}

public struct AnonymousPatternEnumerator<T>(T item)
{
   public readonly T Current => item;

   public bool MoveNext() => false;
}

public static class AnonymousPatterns
{
   public static AnonymousPatternSource<T> Of<T>(T item) => new(item);
}
