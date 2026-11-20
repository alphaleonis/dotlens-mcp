namespace ReferenceSearchTestProject;

// The tests assert every use of each member that they look up, so add no other uses.

public sealed class TupleElement
{
   public static implicit operator TupleElement(int value) => new();
}

public sealed class TupleCastElement
{
   public static explicit operator TupleCastElement(int value) => new();
}

public sealed class TupleCompared
{
   public static bool operator ==(TupleCompared? left, TupleCompared? right) => true;

   public static bool operator !=(TupleCompared? left, TupleCompared? right) => false;

   public static implicit operator TupleCompared(int value) => new();

   public override bool Equals(object? obj) => true;

   public override int GetHashCode() => 0;
}

public struct TupleComparedValue
{
   public static bool operator ==(TupleComparedValue left, TupleComparedValue right) => true;

   public static bool operator !=(TupleComparedValue left, TupleComparedValue right) => false;

   public override readonly bool Equals(object? obj) => true;

   public override readonly int GetHashCode() => 0;
}

public sealed class TupleTruth
{
   public static TupleTruth operator ==(TupleTruth? left, TupleTruth? right) => new();

   public static TupleTruth operator !=(TupleTruth? left, TupleTruth? right) => new();

   public static bool operator true(TupleTruth truth) => true;

   public static bool operator false(TupleTruth truth) => false;

   public override bool Equals(object? obj) => true;

   public override int GetHashCode() => 0;
}

public sealed class TupleBooleanCompared
{
   public static TupleBoolean operator ==(TupleBooleanCompared? left, TupleBooleanCompared? right) => new();

   public static TupleBoolean operator !=(TupleBooleanCompared? left, TupleBooleanCompared? right) => new();

   public override bool Equals(object? obj) => true;

   public override int GetHashCode() => 0;
}

public sealed class TupleBoolean
{
   public static implicit operator bool(TupleBoolean value) => true;
}

public static class TupleConversionUses
{
   public static (TupleElement, TupleElement) Convert((int, int) pair, (int, (int, int)) nested, (int, int)? maybe)
   {
      (TupleElement, TupleElement) local = pair;
      (TupleElement, (TupleElement, TupleElement)) deep = nested;
      (TupleElement, TupleElement)? lifted = maybe;
      local = pair;
      Take(pair);
      return pair;
   }

   public static void Take((TupleElement, TupleElement) pair)
   {
   }

   public static void Split(((int, int), int) source, (int, int)[] pairs)
   {
      ((TupleElement, TupleElement) first, int second) = source;
      foreach ((TupleElement, TupleElement) pair in pairs)
      {
      }

      foreach (((TupleElement, TupleElement) left, int right) in new[] { source })
      {
      }
   }

   public static (TupleElement, TupleElement) Literal() => (1, 2);

   public static (TupleCastElement, TupleCastElement) Cast((int, int) pair) => ((TupleCastElement, TupleCastElement))pair;
}

public static class TupleEqualityUses
{
   public static bool Equal((TupleCompared, TupleCompared) left, (TupleCompared, TupleCompared) right) => left == right;

   public static bool NotEqual((TupleCompared, int) left, (TupleCompared, int) right) => left != right;

   public static bool Nested((int, (int, TupleCompared)) left, (int, (int, TupleCompared)) right) => left == right;

   public static bool Literal((int, TupleCompared) left) => left == (1, null);

   public static bool Defaulted((int, TupleCompared) left) => left == default;

   public static bool Converted((int, TupleCompared) left, (int, int) right) => left == right;

   public static bool Nullable((TupleComparedValue, int)? left, (TupleComparedValue, int)? right) => left == right;

   public static bool Lifted((TupleComparedValue?, int) left, (TupleComparedValue, int) right) => left == right;

   public static bool Builtin((int, string) left, (int, string) right) => left == right;

   public static bool Truth((TupleTruth, int) left, (TupleTruth, int) right) => left == right;

   public static bool Untruth((TupleTruth, int) left, (TupleTruth, int) right) => left != right;

   public static bool Boolean((TupleBooleanCompared, int) left, (TupleBooleanCompared, int) right) => left == right;
}
