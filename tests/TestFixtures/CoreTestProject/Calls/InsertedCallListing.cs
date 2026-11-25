using System.Collections;
using System.Runtime.CompilerServices;

namespace CoreTestProject.Calls;

// Each method of InsertedCallListing makes a written call and an inserted call to the same member.

public interface IListingPair
{
   void Deconstruct(out int first, out int second);
}

public sealed class ListingPair : IListingPair
{
   public void Deconstruct(out int first, out int second) => (first, second) = (1, 2);
}

public interface IListingAdder
{
   void Add(int item);
}

public sealed class ListingBag : IListingAdder, IEnumerable<int>
{
   public void Add(int item) { }

   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class ListingCursor
{
   public int Current => 0;

   public bool MoveNext() => false;
}

public interface IListingItems
{
   ListingCursor GetEnumerator();
}

public sealed class ListingItems : IListingItems
{
   public ListingCursor GetEnumerator() => new();
}

public interface IListingAwaiter : INotifyCompletion
{
   bool IsCompleted { get; }

   int GetResult();
}

public sealed class ListingAwaiter : IListingAwaiter
{
   public bool IsCompleted => true;

   public int GetResult() => 1;

   public void OnCompleted(Action continuation) { }
}

public sealed class ListingAwaitable
{
   public IListingAwaiter GetAwaiter() => new ListingAwaiter();
}

// ListingResource does not implement IListingMarker, so no type argument of ReleaseMarked is a ListingResource.

public interface IListingMarker
{
}

public sealed class ListingResource : IDisposable
{
   public void Dispose() { }
}

public static class InsertedCallListing
{
   public static bool PairMatches(IListingPair pair)
   {
      pair.Deconstruct(out _, out _);
      return pair is (1, 2);
   }

   public static string PairLabel(IListingPair pair)
   {
      pair.Deconstruct(out _, out _);
      return pair switch
      {
         (1, 2) => "first",
         _ => "other",
      };
   }

   public static ListingBag FillBag(IListingAdder adder)
   {
      adder.Add(0);
      ListingBag bag = [1, 2];
      bag.Add(3);
      return bag;
   }

   public static int[] SpreadItems(IListingItems items)
   {
      _ = items.GetEnumerator();
      return [.. items];
   }

   public static async Task<int> WaitForListing(ListingAwaitable awaitable)
   {
      var awaiter = awaitable.GetAwaiter();
      _ = awaiter.IsCompleted;
      _ = awaiter.GetResult();
      return await awaitable;
   }

   public static void ReleaseMarked<T>(T resource)
      where T : IDisposable, IListingMarker
   {
      resource.Dispose();
      using (resource)
      {
      }
   }
}
