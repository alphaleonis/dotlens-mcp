namespace ReferenceSearchTestProject;

public interface ISiteOrderTarget
{
   void Touch();
}

public sealed class SiteOrderTarget : ISiteOrderTarget
{
   public void Touch() { }

   public void TouchAgain() => Touch();
}
