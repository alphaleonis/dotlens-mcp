namespace ReferenceSearchTestProject;

public interface IDrum
{
   event EventHandler? Beaten;
}

public class Drum : IDrum
{
   public virtual event EventHandler? Beaten;

   public void Inside(EventHandler handler)
   {
      (Beaten) += handler;
      (this.Beaten) -= handler;
      ((Beaten)) += handler;
   }
}

public class SnareDrum : Drum
{
   public override event EventHandler? Beaten;
}

public static class DrumUses
{
   public static void Single(SnareDrum drum, EventHandler handler) => (drum.Beaten) += handler;

   public static void Nested(SnareDrum drum, EventHandler handler) => ((drum.Beaten)) -= handler;

   public static void ThroughBase(Drum drum, EventHandler handler) => (drum.Beaten) -= handler;

   public static void ThroughInterface(IDrum drum, EventHandler handler) => (drum.Beaten) += handler;
}
