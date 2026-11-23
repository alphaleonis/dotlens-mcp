namespace CrossFrameworkTestProject;

// Nothing in source creates LocalNote, so only a call through object can run its override.
internal sealed class LocalNote
{
   public override int GetHashCode() => HashLocal();

   private static int HashLocal() => 0;
}
