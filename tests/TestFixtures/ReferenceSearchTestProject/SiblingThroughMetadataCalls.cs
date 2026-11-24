namespace ReferenceSearchTestProject;

public sealed class SiblingLabel
{
   public override string ToString() => "label";
}

public sealed class SiblingTag
{
   public override string ToString() => "tag";
}

public sealed class SiblingHandle : IDisposable
{
   public void Dispose() { }
}

public sealed class SiblingLease : IDisposable
{
   public void Dispose() { }
}

public class SiblingSourceBase
{
   public override string ToString() => "base";
}

public class SiblingDerived : SiblingSourceBase
{
   public override string ToString() => "derived";
}

public class SiblingDerivedPeer : SiblingSourceBase
{
   public override string ToString() => "peer";
}

public static class SiblingThroughMetadataUses
{
   public static string Describe(SiblingLabel label, SiblingTag tag, int count, object value) =>
      label.ToString() + tag.ToString() + count.ToString() + value.ToString();

   public static string DescribeSource(SiblingSourceBase source, SiblingDerived derived, SiblingDerivedPeer peer) =>
      source.ToString() + derived.ToString() + peer.ToString();

   public static void Release(SiblingHandle handle, SiblingLease lease)
   {
      handle.Dispose();
      lease.Dispose();
      new MemoryStream().Dispose();
   }
}
