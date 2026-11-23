namespace ReferenceSearchTestProject;

public interface IRoutedShape
{
   int Area();

   string Label { get; }

   void Describe()
   {
   }
}

public class RoutedSquare : IRoutedShape
{
   public int Area() => 4;

   public string Label => "square";
}

public class RoutedCircle : IRoutedShape
{
   int IRoutedShape.Area() => 3;

   public string Label => "circle";

   public void Describe()
   {
   }
}

public struct RoutedPoint : IRoutedShape
{
   public int Area() => 0;

   public string Label => "point";
}

public abstract class RoutedAnimal
{
   public abstract string Sound();

   public virtual string Move() => "walk";
}

public abstract class RoutedPet : RoutedAnimal
{
   public abstract override string Sound();
}

public class RoutedDog : RoutedPet
{
   public override string Sound() => "woof";
}

public class RoutedBird : RoutedAnimal
{
   public override string Sound() => "tweet";

   public override string Move() => "fly";
}

public class RoutedParrot : RoutedBird
{
   public sealed override string Sound() => "hello";
}

public class RoutedPenguin : RoutedBird
{
   public override string Move() => base.Move() + " and swim";
}

public interface IRoutedSource<T>
{
   T Next();
}

public class RoutedNumbers : IRoutedSource<int>
{
   public int Next() => 1;
}

public class RoutedWords : IRoutedSource<string>
{
   public string Next() => "word";
}

public interface IRoutedSpan
{
   int Width();
}

public ref struct RoutedSpanShape : IRoutedSpan
{
   public int Width() => 1;
}

public interface IRoutedMaker
{
   static abstract int Make();
}

public class RoutedMaker : IRoutedMaker
{
   public static int Make() => 1;
}

public static class RoutedUses
{
   public static int Shapes(IRoutedShape shape, RoutedSquare square, RoutedPoint point)
   {
      shape.Describe();
      return shape.Area() + shape.Label.Length + square.Area() + point.Area();
   }

   public static string Animals(RoutedAnimal animal, RoutedBird bird, RoutedParrot parrot) =>
      animal.Sound() + animal.Move() + bird.Move() + parrot.Sound();

   public static int Sources(IRoutedSource<int> numbers) => numbers.Next();

   public static int Constrained<T>(T shape)
      where T : struct, IRoutedShape =>
      shape.Area();

   public static int Spans<T>(IRoutedSpan span, T value)
      where T : IRoutedSpan, allows ref struct =>
      span.Width() + value.Width();

   public static int Made<T>()
      where T : IRoutedMaker =>
      T.Make();
}
