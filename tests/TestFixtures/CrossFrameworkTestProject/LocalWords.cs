using System.Collections;

namespace CrossFrameworkTestProject;

// Nothing in source creates LocalWords, so only a foreach through IEnumerable<string> can run it.
internal sealed class LocalWords : IEnumerable<string>
{
   public IEnumerator<string> GetEnumerator() => StartWords();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

   private static IEnumerator<string> StartWords() => throw new NotSupportedException();
}
