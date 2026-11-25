namespace ReferenceSearchTestProject;

public class HiddenBell
{
   public event EventHandler? Rung;
}

public class HidingBell : HiddenBell
{
   public new virtual event EventHandler? Rung;
}

public class PealingBell : HidingBell
{
   public override event EventHandler? Rung;
}

public interface IBell
{
   event EventHandler? Rung;
}

public class PlainBell
{
   public event EventHandler? Rung;
}

public class InterfaceHidingBell : PlainBell, IBell
{
   public new event EventHandler? Rung;
}

public class Crate<T>
{
   public virtual event EventHandler? Opened;
}

public class IntCrate : Crate<int>
{
   public override event EventHandler? Opened;
}

public static class BellUses
{
   public static void OnHidden(HiddenBell bell, EventHandler handler) => bell.Rung += handler;

   public static void OnHiding(HidingBell bell, EventHandler handler) => bell.Rung += handler;

   public static void OnPealing(PealingBell bell, EventHandler handler) => bell.Rung += handler;

   public static void OnInterface(IBell bell, EventHandler handler) => bell.Rung += handler;

   public static void OnPlain(PlainBell bell, EventHandler handler) => bell.Rung += handler;

   public static void OnInterfaceHiding(InterfaceHidingBell bell, EventHandler handler) => bell.Rung += handler;

   public static void OnCrate(Crate<int> crate, EventHandler handler) => crate.Opened += handler;

   public static void OnIntCrate(IntCrate crate, EventHandler handler) => crate.Opened += handler;
}

public class QuietBell
{
   public event EventHandler? Rung;
}

public class HushingBell : QuietBell
{
   public new event EventHandler? Rung;
}

public static class QuietBellUses
{
   public static void OnQuiet(QuietBell bell, EventHandler handler) => bell.Rung += handler;

   public static void OnHushing(HushingBell bell, EventHandler handler) => bell.Rung += handler;
}
