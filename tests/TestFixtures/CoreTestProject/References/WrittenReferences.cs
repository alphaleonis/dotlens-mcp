namespace CoreTestProject.References;

// The written references that find_references lists for members related through an interface, a base class, hiding
// and a member from metadata.

public interface IWrPair<T>
{
   void Deconstruct(out T first, out T second);
}

public sealed class WrIntPair : IWrPair<int>
{
   public void Deconstruct(out int first, out int second) => (first, second) = (1, 2);
}

public class WrBell
{
   public virtual void Ring() { }
}

public class WrMutedBell : WrBell
{
   public new virtual void Ring() { }
}

public sealed record WrLabel(string Text)
{
   public override string ToString() => Text;
}

public sealed record WrNote(string Text);

public sealed class WrTag
{
   public override string ToString() => "tag";
}

public class WrPoolBase
{
   public void Dispose() { }
}

public sealed class WrPool : WrPoolBase, IDisposable
{
}

public sealed class WrHandle : IDisposable
{
   public void Dispose() { }
}

public static class WrittenReferenceUses
{
   public static int Pairs(IWrPair<int> numbers, IWrPair<string> texts, WrIntPair pair)
   {
      var (first, second) = numbers;
      var (text, _) = texts;
      pair.Deconstruct(out var third, out _);
      return first + second + third + text.Length;
   }

   public static void Bells(WrBell bell, WrMutedBell muted)
   {
      bell.Ring();
      muted.Ring();
   }

   public static string Labels(WrLabel label, WrNote note, WrTag tag) => label.ToString() + note.ToString() + tag.ToString();

   public static void Release(WrPoolBase poolBase, IDisposable resource, WrHandle handle)
   {
      poolBase.Dispose();
      using (resource) { }
      using (handle) { }
      ((IDisposable)handle).Dispose();
   }
}
