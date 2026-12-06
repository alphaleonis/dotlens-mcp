namespace ReferenceSearchTestProject;

public static class SiteOrderLateUses
{
   public static void Indirect(ISiteOrderTarget target) => target.Touch();

   public static void Direct(SiteOrderTarget target)
   {
      target.Touch();
      target.Touch();
   }
}
