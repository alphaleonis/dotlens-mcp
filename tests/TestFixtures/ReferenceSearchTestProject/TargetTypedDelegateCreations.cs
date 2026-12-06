namespace ReferenceSearchTestProject;

// The tests assert every creation of these delegates, so add no other uses of these types.

public delegate int TypedCallback(int value);

public delegate T TypedFactory<T>();

public static class TypedCallbackUses
{
   private static readonly TypedCallback Field = new(Twice);

   public static TypedCallback Property { get; } = new(value => value + 1);

   public static int Twice(int value) => value * 2;

   public static int One() => 1;

   public static int Run(TypedCallback callback) => callback(1);

   public static TypedCallback Make() => new(Twice);

   public static int Pass(TypedCallback? other)
   {
      var total = Run(new(Twice));
      TypedCallback lambda = new(value => value - 1);
      TypedCallback chosen = other ?? new(Twice);
      TypedCallback? copied = other is null ? null : new(other);
      TypedFactory<int> factory = new(One);
      return total + lambda(2) + chosen(3) + (copied?.Invoke(4) ?? 0) + Field(5) + Property(6) + factory();
   }
}
