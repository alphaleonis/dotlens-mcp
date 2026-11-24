namespace MultiTargetTestProject;

public class FrameworkSpecific
{
   private const string Shared = "shared literal";

   [Obsolete]
   public static int Legacy() => 1;

   // Virtual, so find_unused_code counts it as code that runs under each framework.
   public virtual string Describe()
   {
#if NET11_0_OR_GREATER
      return UsedOnlyUnderNet11();
#else
      return Shared;
#endif
   }

   internal static string UsedOnlyUnderNet11() => Shared;

#if NET11_0_OR_GREATER
   public static string DeclaredOnlyUnderNet11() => "net11 literal";
#endif
}
