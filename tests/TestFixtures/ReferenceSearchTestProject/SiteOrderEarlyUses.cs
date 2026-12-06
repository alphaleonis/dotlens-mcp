namespace ReferenceSearchTestProject;

public static class SiteOrderEarlyUses
{
   public static void Mixed(SiteOrderTarget target)
   {
      ((ISiteOrderTarget)target).Touch();
      target.Touch();
   }

   public static void Indirect(ISiteOrderTarget target) => target.Touch();
}
