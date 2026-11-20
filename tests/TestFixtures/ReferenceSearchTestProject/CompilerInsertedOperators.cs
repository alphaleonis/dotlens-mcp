namespace ReferenceSearchTestProject.InsertedOperators;

// The tests assert every use of each member that they look up, so add no other uses.

public struct OperatorValue
{
   public int Value;
}

public static class OperatorValueExtensions
{
   extension(OperatorValue)
   {
      public static OperatorValue operator +(OperatorValue left, OperatorValue right) => left;

      public static OperatorValue operator checked +(OperatorValue left, OperatorValue right) => right;

      public static OperatorValue operator -(OperatorValue value) => value;

      public static OperatorValue operator ++(OperatorValue value) => value;

      public static bool operator ==(OperatorValue left, OperatorValue right) => left.Value == right.Value;

      public static bool operator !=(OperatorValue left, OperatorValue right) => left.Value != right.Value;

      public static bool operator true(OperatorValue value) => value.Value != 0;

      public static bool operator false(OperatorValue value) => value.Value == 0;

      public static OperatorValue operator &(OperatorValue left, OperatorValue right) => left;
   }

   extension(ref OperatorValue value)
   {
      public void operator *=(OperatorValue other) => value.Value *= other.Value;

      public void operator checked *=(OperatorValue other) => value.Value = checked(value.Value * other.Value);

      public void operator --() => value.Value--;
   }
}

public sealed class OperatorBag<T>
{
   public List<T> Items { get; } = [];
}

public static class OperatorBagExtensions
{
   extension<T>(OperatorBag<T> bag)
   {
      public void operator <<=(T item) => bag.Items.Add(item);

      public void operator ++() => bag.Items.Clear();
   }
}

public class OperatorCounter
{
   public int Count;

   public virtual void operator -=(int amount) => Count -= amount;

   public void operator ++() => Count++;
}

public sealed class OperatorDerivedCounter : OperatorCounter
{
   public override void operator -=(int amount) => Count -= 2 * amount;
}

public interface IOperatorTally
{
   void operator +=(int amount);
}

public sealed class OperatorTally : IOperatorTally
{
   public int Total;

   public void operator +=(int amount) => Total += amount;
}

public static class OperatorUses
{
   public static OperatorValue Arithmetic(OperatorValue left, OperatorValue right)
   {
      var sum = left + right;
      var negated = -sum;
      negated++;
      sum += right;
      return checked(sum + negated);
   }

   public static bool Compare(OperatorValue left, OperatorValue right, OperatorValue? maybe) =>
      left == right || left != right || maybe == left || (left, 1) == (right, 1);

   public static bool Test(OperatorValue value, OperatorValue other)
   {
      if (value && other)
         return true;

      return false;
   }

   public static void Assign(OperatorValue value, OperatorValue other)
   {
      value *= other;
      checked
      {
         value *= other;
      }

      value--;
      --value;
   }

   public static void Collect(OperatorBag<int> numbers, OperatorBag<string> names)
   {
      numbers <<= 1;
      names <<= "one";
      numbers++;
   }

   public static void Count(OperatorCounter counter, OperatorDerivedCounter derived, IOperatorTally tally, OperatorTally concrete)
   {
      counter -= 1;
      derived -= 2;
      ++counter;
      tally += 3;
      concrete += 4;
   }
}
