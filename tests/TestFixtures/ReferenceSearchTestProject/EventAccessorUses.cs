namespace ReferenceSearchTestProject;

public class GongSource
{
   public virtual event EventHandler? Struck;

   public void Arm(EventHandler handler)
   {
      Struck += handler;
      Struck -= handler;
      Struck = null;
      Struck?.Invoke(this, EventArgs.Empty);
   }
}

public class TempleGongSource : GongSource
{
   public override event EventHandler? Struck
   {
      add => base.Struck += value;
      remove => base.Struck -= value;
   }
}

public static class GongSubscriptions
{
   public static void Maybe(GongSource? source, EventHandler handler) => source?.Struck += handler;

   public static void Off(TempleGongSource source, EventHandler handler) => source.Struck -= handler;
}
