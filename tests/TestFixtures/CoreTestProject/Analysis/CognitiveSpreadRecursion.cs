namespace CoreTestProject.Analysis;

// Each comment gives the cognitive complexity increments of the constructs on its line. The call graph tests look up
// the members that CognitiveSpreadCalls spreads and converts.
public sealed class CognitiveSpreadSource
{
   public Enumerator GetEnumerator()
      => new(Spread().Length); // +1 for the cycle through the spread

   public static int[] Spread()
      => [.. new CognitiveSpreadSource()]; // +1 for the cycle through GetEnumerator

   public sealed class Enumerator(int count)
   {
      public int Current
         => count;

      public bool MoveNext()
         => false;
   }
}

public sealed class CognitiveSpreadCurrent
{
   public Enumerator GetEnumerator()
      => new();

   public static int[] Spread()
      => [.. new CognitiveSpreadCurrent()]; // +1 for the cycle through Current

   public sealed class Enumerator
   {
      public int Current
         => Spread().Length;

      public bool MoveNext()
         => false;
   }
}

public readonly struct CognitiveSpreadWrap
{
   public static implicit operator CognitiveSpreadWrap(int value)
      => Wrap([value])[0]; // +1 for the cycle through the spread

   public static CognitiveSpreadWrap[] Wrap(int[] values)
      => [.. values]; // +1 for the cycle through the element conversion
}

public sealed class CognitiveSpreadLabel
{
   public static implicit operator CognitiveSpreadLabel(string text)
      => Label([(0, text)])[0].Item2; // +1 for the cycle through the spread

   public static (int, CognitiveSpreadLabel)[] Label((int, string)[] pairs)
      => [.. pairs]; // +1 for the cycle through the tuple element conversion
}

public sealed class CognitiveSpreadCounted
{
   public int Count
      => 0;

   public Enumerator GetEnumerator()
      => new();

   public ref struct Enumerator
   {
      public int Current
         => 0;

      public bool MoveNext()
         => false;

      public void Dispose()
      {
      }
   }
}

public readonly struct CognitiveSpreadDegrees
{
   public static implicit operator CognitiveSpreadDegrees(int degrees)
      => default;
}

public static class CognitiveSpreadCalls
{
   public static CognitiveSpreadDegrees[] ConvertDegrees(CognitiveSpreadCounted source)
      => [.. source];

   public static (CognitiveSpreadDegrees, CognitiveSpreadDegrees)[] ConvertPairs((int, int)[] pairs)
      => [.. pairs];
}
