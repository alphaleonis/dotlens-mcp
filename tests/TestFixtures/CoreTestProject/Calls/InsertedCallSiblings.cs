namespace CoreTestProject.Calls;

// ListingLoopCursor.Dispose and ListingResource.Dispose both implement IDisposable.Dispose and are linked only through
// it. A foreach over ListingLoopItems calls the ref struct's own Dispose.

public ref struct ListingLoopCursor : IDisposable
{
   public int Current => 0;

   public bool MoveNext() => false;

   public void Dispose() { }
}

public sealed class ListingLoopItems
{
   public ListingLoopCursor GetEnumerator() => new();
}

public static class InsertedCallSiblings
{
   public static void ReleaseLoop(ListingLoopItems items)
   {
      var cursor = items.GetEnumerator();
      cursor.Dispose();
      foreach (var item in items)
      {
      }
   }
}
