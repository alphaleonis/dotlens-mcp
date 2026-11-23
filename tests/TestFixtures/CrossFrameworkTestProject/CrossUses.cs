using CrossFrameworkLibrary;

namespace CrossFrameworkTestProject;

public sealed class LocalTask : ISharedTask
{
   public void Run()
   {
   }
}

public static class CrossUses
{
   public static string Describe(object value) => value.ToString() ?? "";

   public static bool Compare(object first, object second) => first.Equals(second);

   public static void Start(ISharedTask task) => task.Run();
}
