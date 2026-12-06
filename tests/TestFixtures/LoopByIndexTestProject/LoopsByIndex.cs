using System.Collections;
using System.Runtime.CompilerServices;

namespace LoopByIndexTestProject;

public sealed class Cursor : IEnumerator<int>
{
   public int Current => 0;

   object IEnumerator.Current => Current;

   public bool MoveNext() => false;

   public void Reset()
   {
   }

   public void Dispose()
   {
   }
}

public sealed class Feed : IEnumerable<int>
{
   public IEnumerator<int> GetEnumerator() => new Cursor();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public readonly struct Letter(char value)
{
   public char Value => value;

   public static implicit operator Letter(char value) => new(value);
}

public sealed class Pair(int first, int second)
{
   public void Deconstruct(out int first, out int second) => (first, second) = (First, Second);

   public int First { get; } = first;

   public int Second { get; } = second;
}

[InlineArray(4)]
public struct Buffer4
{
   private int _element;
}

public class Loops
{
   public int ArrayLoop(int[] values)
   {
      var sum = 0;
      foreach (var value in values)
         sum += value;
      return sum;
   }

   public int StringLoop(string text)
   {
      var sum = 0;
      foreach (var letter in text)
         sum += letter;
      return sum;
   }

   public int SpanLoop(Span<int> values)
   {
      var sum = 0;
      foreach (var value in values)
         sum += value;
      return sum;
   }

   public int ReadOnlySpanLoop(ReadOnlySpan<int> values)
   {
      var sum = 0;
      foreach (var value in values)
         sum += value;
      return sum;
   }

   public int MultiDimensionalLoop(int[,] values)
   {
      var sum = 0;
      foreach (var value in values)
         sum += value;
      return sum;
   }

   public int TypeParameterArrayLoop<T>(T[] values)
   {
      var count = 0;
      foreach (var _ in values)
         count++;
      return count;
   }

   public int AsSpanLoop(int[] values)
   {
      var sum = 0;
      foreach (var value in values.AsSpan())
         sum += value;
      return sum;
   }

   public int InlineArrayLoop(Buffer4 buffer)
   {
      var sum = 0;
      foreach (var value in buffer)
         sum += value;
      return sum;
   }

   public int ConvertedStringLoop(string text)
   {
      var sum = 0;
      foreach (Letter letter in text)
         sum += letter.Value;
      return sum;
   }

   public int DeconstructingArrayLoop(Pair[] pairs)
   {
      var sum = 0;
      foreach (var (first, second) in pairs)
         sum += first + second;
      return sum;
   }

   public int ListLoop(List<int> values)
   {
      var sum = 0;
      foreach (var value in values)
         sum += value;
      return sum;
   }

   public int FeedLoop(Feed feed)
   {
      var sum = 0;
      foreach (var value in feed)
         sum += value;
      return sum;
   }

   public async Task<int> AsyncLoop(IAsyncEnumerable<int> values)
   {
      var sum = 0;
      await foreach (var value in values)
         sum += value;
      return sum;
   }
}

public sealed class UncreatedCursor : IEnumerator
{
   public object Current => 0;

   public bool MoveNext() => false;

   public void Reset()
   {
   }
}
