namespace ReferenceSearchTestProject;

public class RoutedLamp
{
   public virtual string Glow() => "lamp";
}

public class RoutedNewLamp : RoutedLamp
{
   public new virtual string Glow() => "new";
}

public class RoutedNewLampChild : RoutedNewLamp
{
   public override string Glow() => "child";
}

public abstract class RoutedAbstractLamp : RoutedLamp
{
   public new abstract string Glow();
}

public class RoutedAbstractLampChild : RoutedAbstractLamp
{
   public override string Glow() => "abstract child";
}

public interface IRoutedSwitch
{
   void Flip();
}

public class RoutedSwitch : IRoutedSwitch
{
   public void Flip()
   {
   }
}

public class RoutedResetSwitch : RoutedSwitch, IRoutedSwitch
{
   public new void Flip()
   {
   }
}

public static class RoutedHidingUses
{
   public static string Lamps(RoutedLamp lamp, RoutedNewLamp newLamp) => lamp.Glow() + newLamp.Glow();

   public static void Switches(IRoutedSwitch flipper, RoutedSwitch plain)
   {
      flipper.Flip();
      plain.Flip();
   }
}
