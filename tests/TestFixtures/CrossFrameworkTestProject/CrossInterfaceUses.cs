namespace CrossFrameworkTestProject;

public static class CrossInterfaceUses
{
   public static void Use(IDisposable resource)
   {
      using (resource)
      {
      }
   }

   public static async Task UseAsync(IAsyncDisposable resource)
   {
      await using (resource)
      {
      }
   }

   public static void Loop(IEnumerable<int> items)
   {
      foreach (var item in items)
      {
      }
   }

   public static object? Find(IServiceProvider provider) => provider.GetService(typeof(string));

   public static bool Same<T>(T first, T second) where T : IEquatable<T> => first.Equals(second);

   public static int Order<T>(T first, T second) where T : IComparable<T> => first.CompareTo(second);
}
