namespace ReferenceSearchTestProject;

// The tests assert every use of each member that they look up, so add no other uses.

public sealed class CallGenericBox<T>(T value)
{
   public T Value { get; } = value;
}

public static class CallGenericBoxExtensions
{
   extension<T>(CallGenericBox<T> box)
   {
      public void Deconstruct(out T first, out int second)
      {
         first = box.Value;
         second = 0;
      }
   }
}

public static class CallGenericBoxUses
{
   public static string Assignment(CallGenericBox<string> box)
   {
      var (first, _) = box;
      return first;
   }

   public static int Loop(CallGenericBox<int>[] boxes)
   {
      var sum = 0;
      foreach (var (first, _) in boxes)
         sum += first;
      return sum;
   }

   public static bool Pattern(CallGenericBox<int> box) => box is (> 0, _);

   public static void Explicit(CallGenericBox<int> box)
   {
      box.Deconstruct(out _, out _);
      CallGenericBoxExtensions.Deconstruct(box, out _, out _);
   }
}
