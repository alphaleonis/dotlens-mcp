using System.Runtime.CompilerServices;

namespace MultiTargetTestProject;

internal static class FrameworkDiagnostics
{
   // A module initializer counts as called, so find_unused_code lists neither this method nor its class.
   [ModuleInitializer]
   internal static void DeclareUnusedLocals()
   {
      int shared;
#if NET11_0_OR_GREATER
      int only11;
#else
      int only10;
#endif
   }
}
