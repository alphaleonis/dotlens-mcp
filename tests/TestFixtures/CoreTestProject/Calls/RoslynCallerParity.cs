using System.Collections;
using System.Runtime.CompilerServices;

namespace CoreTestProject.CallerParity;

// RoslynCallerParityTests searches for the callers of every method and accessor in this file. RcpCalls holds most calls.

public interface IRcpShape
{
   double Area();

   string Label { get; set; }
}

public sealed class RcpSquare : IRcpShape
{
   public double Area() => 4;

   public string Label { get => "square"; set { } }
}

// The explicit implementations map IRcpShape, so the public Area implements no interface member.
public sealed class RcpCircle : IRcpShape
{
   double IRcpShape.Area() => 3;

   string IRcpShape.Label { get => "circle"; set { } }

   public double Area() => 3.14;
}

public abstract class RcpAnimal
{
   protected RcpAnimal(string name) { }

   public abstract string Sound();

   public virtual int Legs() => 4;

   public virtual string Describe() => Sound();
}

public class RcpBird : RcpAnimal
{
   public RcpBird() : base("bird") { }

   public override string Sound() => "tweet";

   public override int Legs() => 2;

   public override string Describe() => base.Describe() + "!";
}

public sealed class RcpParrot : RcpBird
{
   public override string Sound() => "hello " + base.Sound();

   public override int Legs() => base.Legs();
}

public interface IRcpCloser
{
   void Close();
}

public class RcpConnectionBase
{
   public void Close() { }
}

// RcpConnection maps IRcpCloser.Close to the Close it inherits.
public sealed class RcpConnection : RcpConnectionBase, IRcpCloser
{
}

public class RcpPrinter
{
   public virtual string Print() => "printer";

   public string Header() => "header";
}

public sealed class RcpFancyPrinter : RcpPrinter
{
   public new string Print() => "fancy";

   public new string Header() => "fancy header";
}

public interface IRcpReader
{
   string Read();
}

public class RcpReaderBase : IRcpReader
{
   public string Read() => "base";
}

public sealed class RcpReimplementingReader : RcpReaderBase, IRcpReader
{
   public new string Read() => "reimplemented";
}

public sealed class RcpHidingReader : RcpReaderBase
{
   public new string Read() => "hidden";
}

public class RcpCounter
{
   private int _count;

   public virtual int Count { get => _count; set => _count = value; }

   public int this[int index] { get => index; set { } }

   public event Action? Changed { add { } remove { } }
}

public sealed class RcpLoggingCounter : RcpCounter
{
   public override int Count { get => base.Count; set => base.Count = value; }
}

public static class RcpGeneric
{
   public static T Echo<T>(T value) => value;
}

public sealed class RcpBox<T>
{
   public T Take(T value) => value;
}

public static class RcpMath
{
   public static int Twice(int value) => value * 2;

   public static int Scale { get; set; }
}

public interface IRcpZero<TSelf> where TSelf : IRcpZero<TSelf>
{
   static abstract TSelf Zero();
}

public readonly struct RcpNumber : IRcpZero<RcpNumber>
{
   public static RcpNumber Zero() => default;
}

public static class RcpExtensions
{
   public static string Shout(this string text) => text.ToUpperInvariant();
}

public interface IRcpPair
{
   void Deconstruct(out int first, out int second);
}

public sealed class RcpPair : IRcpPair
{
   public void Deconstruct(out int first, out int second) => (first, second) = (1, 2);
}

public interface IRcpAdder
{
   void Add(int item);
}

public sealed class RcpBag : IRcpAdder, IEnumerable<int>
{
   public void Add(int item) { }

   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class RcpCursor
{
   public int Current { get => 0; }

   public bool MoveNext() => false;
}

public interface IRcpItems
{
   RcpCursor GetEnumerator();
}

public sealed class RcpItems : IRcpItems
{
   public RcpCursor GetEnumerator() => new();
}

public interface IRcpAwaiter : INotifyCompletion
{
   bool IsCompleted { get; }

   int GetResult();
}

public sealed class RcpAwaiter : IRcpAwaiter
{
   public bool IsCompleted { get => true; }

   public int GetResult() => 1;

   public void OnCompleted(Action continuation) { }
}

public sealed class RcpAwaitable
{
   public IRcpAwaiter GetAwaiter() => new RcpAwaiter();
}

public sealed class RcpResource : IDisposable
{
   public void Dispose() { }
}

public static class RcpCalls
{
   public static double ShapeAreas(IRcpShape shape, RcpSquare square, RcpCircle circle) =>
      shape.Area() + square.Area() + circle.Area() + ((IRcpShape)circle).Area();

   public static string ShapeLabels(IRcpShape shape, RcpSquare square)
   {
      shape.Label = square.Label;
      square.Label = shape.Label;
      return shape.Label;
   }

   public static string Animals(RcpAnimal animal, RcpBird bird, RcpParrot parrot) =>
      animal.Sound() + bird.Sound() + parrot.Sound() + animal.Legs() + bird.Legs() + parrot.Legs() + animal.Describe() + parrot.Describe();

   public static RcpAnimal NewBird() => new RcpBird();

   public static void Closers(IRcpCloser closer, RcpConnectionBase connectionBase, RcpConnection connection)
   {
      closer.Close();
      connectionBase.Close();
      connection.Close();
   }

   public static string Printers(RcpPrinter printer, RcpFancyPrinter fancy) =>
      printer.Print() + fancy.Print() + printer.Header() + fancy.Header();

   public static string Readers(IRcpReader reader, RcpReaderBase readerBase, RcpReimplementingReader reimplementing, RcpHidingReader hiding) =>
      reader.Read() + readerBase.Read() + reimplementing.Read() + hiding.Read();

   public static int Counters(RcpCounter counter, RcpLoggingCounter logging, Action handler)
   {
      counter.Count = 1;
      logging.Count += counter.Count;
      counter[0] = counter[1];
      logging[2]++;
      counter.Changed += handler;
      counter.Changed -= handler;
      return logging.Count;
   }

   public static string Generics(RcpBox<int> numbers, RcpBox<string> texts) =>
      RcpGeneric.Echo(1) + RcpGeneric.Echo("one") + numbers.Take(1) + texts.Take("one");

   public static int Statics()
   {
      RcpMath.Scale = RcpMath.Twice(RcpMath.Scale);
      return RcpMath.Scale;
   }

   public static T ZeroOf<T>() where T : IRcpZero<T> => T.Zero();

   public static RcpNumber NumberZero() => RcpNumber.Zero();

   public static string Shouts(string text) => text.Shout() + RcpExtensions.Shout(text);

   public static bool PairPatterns(IRcpPair pair, RcpPair concrete)
   {
      pair.Deconstruct(out _, out _);
      var (first, second) = concrete;
      return pair is (1, 2) || (concrete is (1, 2) && first == second);
   }

   public static string PairSwitch(IRcpPair pair) => pair switch
   {
      (1, 2) => "first",
      _ => "other",
   };

   public static RcpBag Collect(IRcpAdder adder)
   {
      adder.Add(0);
      RcpBag bag = [1, 2];
      _ = new RcpBag { 3 };
      bag.Add(4);
      return bag;
   }

   public static int[] Spread(IRcpItems items, RcpItems concrete) => [.. items, .. concrete];

   public static int Loops(IRcpItems items, RcpItems concrete, RcpBag bag, IEnumerable<int> sequence)
   {
      var total = 0;
      foreach (var item in items)
         total += item;
      foreach (var item in concrete)
         total += item;
      foreach (var item in bag)
         total += item;
      foreach (var item in sequence)
         total += item;
      return total;
   }

   public static async Task<int> Await(RcpAwaitable awaitable)
   {
      var awaiter = awaitable.GetAwaiter();
      _ = awaiter.IsCompleted;
      _ = awaiter.GetResult();
      return await awaitable;
   }

   public static void Usings(RcpResource resource)
   {
      using (var owned = new RcpResource())
      {
      }

      using (IDisposable disposable = new RcpResource())
      {
      }

      resource.Dispose();
   }

   public static void Release<T>(T resource)
      where T : IDisposable
   {
      using (resource)
      {
      }
   }
}

public class RcpCaptionBase
{
   public virtual string Caption() => "base";
}

public class RcpCaptionDerived : RcpCaptionBase
{
   public new virtual string Caption() => "derived";
}

public sealed class RcpCaptionLeaf : RcpCaptionDerived
{
   public override string Caption() => "leaf";
}

public interface IRcpTitle
{
   string Title();
}

public class RcpTitleBase
{
   public virtual string Title() => "base";
}

// RcpTitled.Title hides RcpTitleBase.Title and implements IRcpTitle.Title.
public class RcpTitled : RcpTitleBase, IRcpTitle
{
   public new virtual string Title() => "titled";
}

public sealed class RcpTitledLeaf : RcpTitled
{
   public override string Title() => "leaf";
}

public interface IRcpStore<T>
{
   void Put(T item);
}

public sealed class RcpStore<T> : IRcpStore<T>
{
   public void Put(T item) { }
}

public sealed class RcpNumberStore : IRcpStore<int>
{
   public void Put(int item) { }
}

public static class RcpMoreCalls
{
   public static bool PairInitializer = RcpMath.Twice(0) == 0 && new RcpPair() is (1, 2);

   public static bool PairProperty { get; } = RcpMath.Twice(0) == 0 && new RcpPair() is (1, 2);

   public static bool PairGetter => RcpMath.Twice(0) == 0 && new RcpPair() is (1, 2);

   public static string Captions(RcpCaptionBase captionBase, RcpCaptionDerived derived, RcpCaptionLeaf leaf) =>
      captionBase.Caption() + derived.Caption() + leaf.Caption();

   public static string Titles(IRcpTitle title, RcpTitleBase titleBase, RcpTitled titled, RcpTitledLeaf leaf) =>
      title.Title() + titleBase.Title() + titled.Title() + leaf.Title();

   public static void Stores(IRcpStore<int> numbers, IRcpStore<string> texts, RcpStore<int> store, RcpNumberStore numberStore)
   {
      numbers.Put(1);
      texts.Put("one");
      store.Put(2);
      numberStore.Put(3);
   }

   public static Func<IRcpPair, bool> PairLambda() => pair =>
   {
      pair.Deconstruct(out _, out _);
      return pair is (1, 2);
   };

   public static bool PairLocal(IRcpPair pair)
   {
      return Matches(pair);

      static bool Matches(IRcpPair value)
      {
         value.Deconstruct(out _, out _);
         return value is (1, 2);
      }
   }

   public static int Grids(IRcpGrid grid, RcpGrid concrete)
   {
      grid[0] = concrete[1];
      concrete[2] = grid[3];
      _ = grid?[5] + concrete?[6];
      grid?[7] = concrete[8];
      return grid[4]++;
   }
}

public interface IRcpGrid
{
   int this[int index] { get; set; }
}

public sealed class RcpGrid : IRcpGrid
{
   public int this[int index] { get => index; set { } }
}
