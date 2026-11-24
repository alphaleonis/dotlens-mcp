namespace ReferenceSearchTestProject;

public class GroupedButton
{
   public event EventHandler? Click;

   public void Raise() => Click?.Invoke(this, EventArgs.Empty);
}

public static class GroupedMath
{
   public static int Square(int value) => value * value;
}

public static class GroupedExtensions
{
   public static int GroupedLength(this string text) => text.Length;
}

public class GroupedBase
{
   public virtual int Compute() => 1;
}

public class GroupedDerived : GroupedBase
{
   public override int Compute() => 2;

   public Func<int> BaseGroup() => base.Compute;
}

public class GroupedLeaf : GroupedDerived
{
   public override int Compute() => 3;
}

public abstract class GroupedShape
{
   public abstract int Area();
}

public class GroupedSquare : GroupedShape
{
   public override int Area() => 4;
}

public class GroupedCircle : GroupedShape
{
   public override int Area() => 3;
}

public interface IGroupedSource
{
   int Next();
}

public class GroupedNumbers : IGroupedSource
{
   public int Next() => 1;
}

public struct GroupedWords : IGroupedSource
{
   public int Next() => 2;
}

public class GroupedUses
{
   public static int Parse(string text) => text.Length;

   public static int Produce() => 1;

   public static int Apply(Func<string, int> parse) => parse("x");

   private void OnClick(object? sender, EventArgs e)
   {
   }

   public static Func<string, int> Assignment()
   {
      Func<int> first = Produce;
      Func<string, int> second;
      second = Parse;
      return second;
   }

   public static int Argument() => Apply(Parse);

   public static Func<int> Creation() => new Func<int>(Produce);

   public static Func<int> Cast() => (Func<int>)Produce;

   public void Subscribe(GroupedButton button) => button.Click += OnClick;

   public static Func<int> Local()
   {
      return Inner;

      static int Inner() => 1;
   }

   public static Func<int, int> Static() => GroupedMath.Square;

   public static Func<int> Extension(string text) => text.GroupedLength;

   public static unsafe delegate*<int> Pointer() => &Produce;

   public static string Named() => nameof(Produce) + nameof(GroupedUses.Parse);

   public static Func<int> Virtual(GroupedBase value) => value.Compute;

   public static Func<int> Abstract(GroupedShape shape) => shape.Area;

   public static Func<int> Interface(IGroupedSource source) => source.Next;

   public static int Both()
   {
      Func<int> later = Produce;
      return Produce() + later();
   }

   public static int ExtensionBoth(string text)
   {
      Func<int> later = text.GroupedLength;
      return text.GroupedLength() + later();
   }
}
