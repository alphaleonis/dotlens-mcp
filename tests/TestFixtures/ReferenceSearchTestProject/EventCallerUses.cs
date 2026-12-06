namespace ReferenceSearchTestProject;

public delegate void LampHandler(object sender, int level);

public class Lamp
{
   public event LampHandler Dimmed = (_, _) => { };

   public void Wire(LampHandler handler)
   {
      Dimmed += handler;
      Dimmed -= handler;
   }

   public void Dim(int level)
   {
      Dimmed?.Invoke(this, level);
      Dimmed(this, level);
   }
}

public class Switchboard
{
   private LampHandler? _handlers;

   public event LampHandler Flipped
   {
      add => _handlers += value;
      remove => _handlers -= value;
   }

   public void Flip(int level) => _handlers?.Invoke(this, level);
}

public class Beacon
{
   public virtual event LampHandler? Flashed;

   public void Flash(int level) => Flashed?.Invoke(this, level);
}

public class HarborBeacon : Beacon
{
   public override event LampHandler? Flashed;

   public void FlashHarbor(int level) => Flashed?.Invoke(this, level);
}

public interface ISignal
{
   event LampHandler? Signaled;
}

public class Flare : ISignal
{
   public event LampHandler? Signaled;

   public void Fire(int level) => Signaled?.Invoke(this, level);
}

public static class LampUses
{
   public static void Board(Switchboard board, LampHandler handler)
   {
      board.Flipped += handler;
      board.Flipped -= handler;
   }

   public static void Beacons(Beacon beacon, HarborBeacon harbor, LampHandler handler)
   {
      beacon.Flashed += handler;
      harbor.Flashed -= handler;
   }

   public static void Signals(ISignal signal, Flare flare, LampHandler handler)
   {
      signal.Signaled += handler;
      flare.Signaled -= handler;
   }
}
