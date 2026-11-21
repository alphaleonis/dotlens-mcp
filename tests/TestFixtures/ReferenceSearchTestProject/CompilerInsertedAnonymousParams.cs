using System.Collections;

namespace ReferenceSearchTestProject.InsertedAnonymousParams;

// The tests assert every use of each member that they look up, so add no other uses. Each params collection type is
// built on an anonymous type, so it has no name in source.

public sealed class AnonymousArgumentsBag<T> : IEnumerable<T>
{
   public void Add(T item)
   {
   }

   public IEnumerator<T> GetEnumerator() => Enumerable.Empty<T>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class AnonymousArgumentsAdder : IEnumerable<object>
{
   public void Add<T>(T sample, params AnonymousArgumentsBag<T> items)
   {
   }

   public IEnumerator<object> GetEnumerator() => Enumerable.Empty<object>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class AnonymousParamsUses
{
   private static readonly object Field = Pass(new { Name = "one" }, new { Name = "two" });

   public static AnonymousArgumentsBag<T> Pass<T>(T sample, params AnonymousArgumentsBag<T> items) => items;

   public static void Fill()
   {
      var none = Pass(new { Name = "one" });
      var one = Pass(new { Name = "one" }, new { Name = "two" });
      var many = Pass(new { Name = "one" }, new { Name = "two" }, new { Name = "three" });
      var named = Pass(sample: new { Name = "one" }, items: new { Name = "two" });
      var reordered = Pass(items: new { Name = "two" }, sample: new { Name = "one" });
      var lambda = new Func<object>(() => { return Pass(new { Name = "one" }, new { Name = "two" }); });
      var adder = new AnonymousArgumentsAdder { { new { Name = "one" }, new { Name = "two" }, new { Name = "three" } } };
   }
}
