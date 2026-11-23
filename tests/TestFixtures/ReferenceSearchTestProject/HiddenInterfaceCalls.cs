namespace ReferenceSearchTestProject;

public interface IHiddenPlug
{
   void Plug();
}

public class HiddenSocket : IHiddenPlug
{
   public virtual void Plug()
   {
   }
}

public class HiddenNewSocket : HiddenSocket
{
   public new virtual void Plug()
   {
   }
}

public class HiddenInheritedBase
{
   public void Plug()
   {
   }
}

public class HiddenInheritedPlug : HiddenInheritedBase, IHiddenPlug
{
}

public static class HiddenUses
{
   public static void Run(IHiddenPlug plug, HiddenNewSocket socket, HiddenInheritedBase plain)
   {
      plug.Plug();
      socket.Plug();
      plain.Plug();
   }
}

public class HiddenRelaySocket : HiddenSocket
{
   public new virtual void Plug()
   {
   }
}

public class HiddenRelayPlug : HiddenRelaySocket, IHiddenPlug
{
   public override void Plug()
   {
   }
}

public static class HiddenRelayUses
{
   public static void Run(HiddenRelaySocket relay) => relay.Plug();
}
