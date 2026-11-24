namespace ReferenceSearchTestProject;

public interface IChimeSource
{
   event EventHandler? Chimed;
}

public class ChimeSource : IChimeSource
{
   public virtual event EventHandler? Chimed;
}

public class TowerChimeSource : ChimeSource
{
   public override event EventHandler? Chimed;
}

public class DoorChimeSource : ChimeSource
{
}

public static class ChimeSubscriptions
{
   public static void ThroughBase(ChimeSource source, EventHandler handler) => source.Chimed += handler;

   public static void ThroughInterface(IChimeSource source, EventHandler handler) => source.Chimed += handler;

   public static void OnSibling(DoorChimeSource source, EventHandler handler) => source.Chimed += handler;
}
