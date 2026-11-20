using System.Collections;

namespace ReferenceSearchTestProject;

// The tests assert every use of each member that they look up, so add no other uses.

public sealed class ImplicitParamsItems : IEnumerable<int>
{
   public ImplicitParamsItems()
   {
   }

   public void Add(int item)
   {
   }

   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public class ImplicitParamsBase
{
   public ImplicitParamsBase(params ImplicitParamsItems items)
   {
   }
}

public sealed class ImplicitParamsNoConstructor : ImplicitParamsBase;

public sealed class ImplicitParamsBodyConstructor : ImplicitParamsBase
{
   public ImplicitParamsBodyConstructor()
   {
   }
}

public sealed class ImplicitParamsPrimary() : ImplicitParamsBase;

public partial class ImplicitParamsPartial : ImplicitParamsBase;

public partial class ImplicitParamsPartial
{
}

public record ImplicitParamsRecordBase(params ImplicitParamsItems Items);

public sealed record ImplicitParamsRecord : ImplicitParamsRecordBase;

public sealed class ImplicitParamsHolder : IEnumerable<int>
{
   public int this[params ImplicitParamsItems keys]
   {
      get => 0;
      set
      {
      }
   }

   public void Add(params ImplicitParamsItems items)
   {
   }

   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class ImplicitParamsUses
{
   public static ImplicitParamsHolder Fill() => new() { 1, { 2, 3 } };

   public static ImplicitParamsHolder Index() => new() { [4, 5] = 0 };
}
