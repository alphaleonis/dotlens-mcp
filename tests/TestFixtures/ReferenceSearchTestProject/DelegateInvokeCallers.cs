namespace ReferenceSearchTestProject;

// The tests assert every use of each delegate's Invoke, so add no other uses of these delegates or of Func<TResult>.

public delegate int InvokedCallback(int value);

public delegate T InvokedFactory<T>(T seed);

public class InvokedNotifier
{
   public event InvokedCallback? Changed;

   public InvokedCallback? Handler;

   public int Raise(int value) => Changed?.Invoke(value) ?? 0;

   public int RaiseDirectly(int value) => Changed is null ? 0 : Changed(value);
}

public static class InvokedCallbackUses
{
   public static int Types(InvokedCallback callback, Func<int> read)
   {
      InvokedCallback copy = callback;
      Func<int> again = (Func<int>)read;
      var types = new[] { typeof(InvokedCallback), typeof(Func<int>) };
      var reads = new List<Func<int>>();
      return types.Length + reads.Count + copy.GetHashCode() + again.GetHashCode();
   }

   public static int Calls(InvokedCallback callback, Func<int> read, InvokedCallback? maybe, Func<int>? maybeRead) =>
      callback(1) + callback.Invoke(2) + (maybe?.Invoke(3) ?? 0) + read() + read.Invoke() + (maybeRead?.Invoke() ?? 0);

   public static int Field(InvokedNotifier notifier) => notifier.Handler?.Invoke(4) ?? 0;

   public static int Generic(InvokedFactory<string> words, InvokedFactory<int> numbers) =>
      words("a").Length + numbers.Invoke(5);

   public static int Converted()
   {
      InvokedCallback converted = Twice;
      Func<int> group = Zero;
      var created = new InvokedCallback(Twice);
      return converted.GetHashCode() + group.GetHashCode() + created.GetHashCode();
   }

   private static int Twice(int value) => value * 2;

   private static int Zero() => 0;

   public static int GenericTypes(InvokedFactory<int> numbers)
   {
      InvokedFactory<int> copy = numbers;
      return copy.GetHashCode();
   }
}
