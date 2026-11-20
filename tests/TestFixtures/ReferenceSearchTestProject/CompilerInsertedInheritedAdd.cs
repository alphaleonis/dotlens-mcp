using System.Collections;

namespace ReferenceSearchTestProject.InheritedAdd;

// The tests assert every use of each member that they look up, so add no other uses.

public class InheritedAddBase
{
   public void Add(int item)
   {
   }
}

public static class InheritedAddExtensions
{
   public static void Add(this InheritedAddBase items, string item)
   {
   }
}

public static class ObjectAddExtensions
{
   public static void Add(this object items, long item)
   {
   }
}

public static class MetadataBaseAddExtensions
{
   public static void Add(this MarshalByRefObject target, int item)
   {
   }
}

public class OpenAdder
{
   public void Add(int item)
   {
   }
}

public sealed class InheritedAddItems : InheritedAddBase, IEnumerable
{
   public IEnumerator GetEnumerator() => Array.Empty<object>().GetEnumerator();
}

public interface IInheritedAdd
{
   void Add(int item);
}

public sealed class InterfaceAddItems : IInheritedAdd, IEnumerable<int>
{
   public void Add(int item)
   {
   }

   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class InheritedAddUses
{
   public static InheritedAddItems Initialize() => new() { 1, "a" };

   public static InheritedAddItems Collect() => [2, "b", 3L];

   public static T Make<T>()
      where T : IInheritedAdd, IEnumerable<int>, new() => [4];

   public static InterfaceAddItems Interface() => [5];
}
