using System.Collections;

namespace ReferenceSearchTestProject;

// The tests assert every use of each member that they look up, so add no other uses.

public sealed class DispatchGenericEnumerator<T> : IEnumerator<T>
{
   public T Current => default!;

   object? IEnumerator.Current => Current;

   public bool MoveNext() => false;

   public void Reset()
   {
   }

   public void Dispose()
   {
   }
}

public sealed class DispatchAsyncEnumerator<T> : IAsyncEnumerator<T>
{
   public T Current => default!;

   public ValueTask<bool> MoveNextAsync() => default;

   public ValueTask DisposeAsync() => default;
}

public sealed class DispatchStringEnumerator : IEnumerator<string>
{
   public string Current => "";

   object IEnumerator.Current => Current;

   public bool MoveNext() => false;

   public void Reset()
   {
   }

   public void Dispose()
   {
   }
}

public class DispatchBaseEnumerator : IEnumerator<int>
{
   public int Current => 1;

   object IEnumerator.Current => Current;

   public bool MoveNext() => false;

   public void Reset()
   {
   }

   public void Dispose()
   {
   }
}

public sealed class DispatchReimplementingEnumerator : DispatchBaseEnumerator, IDisposable
{
   void IDisposable.Dispose()
   {
   }
}

public sealed class DispatchBaseSequence
{
   public DispatchBaseEnumerator GetEnumerator() => new DispatchReimplementingEnumerator();
}

public struct DispatchStructEnumerator : IEnumerator<int>
{
   public int Current => 1;

   object IEnumerator.Current => Current;

   public bool MoveNext() => false;

   public void Reset()
   {
   }

   public void Dispose()
   {
   }
}

public sealed class DispatchStructSequence
{
   public DispatchStructEnumerator GetEnumerator() => default;
}

public interface IDispatchDisposable : IDisposable
{
   void IDisposable.Dispose()
   {
   }
}

public sealed class DispatchDefaultEnumerator : IEnumerator<int>, IDispatchDisposable
{
   public int Current => 1;

   object IEnumerator.Current => Current;

   public bool MoveNext() => false;

   public void Reset()
   {
   }
}

public sealed class DispatchDefaultSequence
{
   public DispatchDefaultEnumerator GetEnumerator() => new();
}

public sealed class DispatchList : IReadOnlyList<int>
{
   public int Count => 1;

   public int this[int index] => index;

   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class DispatchSliceable
{
   public int Length => 2;

   public int this[int index] => index;
}

public static class DispatchSliceableExtensions
{
   public static DispatchSliceable Slice(this DispatchSliceable sliceable, int start, int length) => sliceable;
}

public sealed class DispatchPinned
{
   public int Value;
}

public static class DispatchPinnedExtensions
{
   extension(DispatchPinned pinned)
   {
      public ref int GetPinnableReference() => ref pinned.Value;
   }
}

public ref struct DispatchSpanEnumerator
{
   public int Current => 1;

   public bool MoveNext() => false;

   public void Dispose()
   {
   }
}

public sealed class DispatchExtendedSequence
{
}

public static class DispatchExtendedSequenceExtensions
{
   public static DispatchSpanEnumerator GetEnumerator(this DispatchExtendedSequence sequence) => default;
}

public sealed class DispatchBlockSequence
{
}

public static class DispatchBlockSequenceExtensions
{
   extension(DispatchBlockSequence sequence)
   {
      public DispatchSpanEnumerator GetEnumerator() => default;
   }
}

public static class DispatchUses
{
   public static int Loops(IEnumerable<object> objects, DispatchBaseSequence bases, DispatchStructSequence structs, DispatchDefaultSequence defaults)
   {
      var count = 0;
      foreach (var item in objects)
         count++;
      foreach (var item in bases)
         count += item;
      foreach (var item in structs)
         count += item;
      foreach (var item in defaults)
         count += item;
      return count;
   }

   public static async Task<int> AsyncLoop(IAsyncEnumerable<int> numbers)
   {
      var sum = 0;
      await foreach (var item in numbers)
         sum += item;
      return sum;
   }

   public static int Lists(IReadOnlyList<int> numbers, IReadOnlyList<string> names) =>
      numbers[^1] + names[^1].Length + (numbers is [_, ..] ? 1 : 0) + (names is [_, ..] ? 1 : 0);

   public static unsafe int Extended(DispatchSliceable sliceable, DispatchPinned pinned, DispatchExtendedSequence extended, DispatchBlockSequence block)
   {
      var count = sliceable[1..2][0];
      foreach (var item in extended)
         count += item;
      foreach (var item in block)
         count += item;
      fixed (int* value = pinned)
      {
         return count + *value;
      }
   }
}
