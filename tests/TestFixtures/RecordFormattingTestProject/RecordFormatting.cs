using System.Text;

namespace RecordFormattingTestProject;

internal sealed record InterpolatedNote(string Text);

internal sealed record ToStringNote(string Text);

internal sealed record ConcatenatedNote(string Text);

internal sealed record ObjectArgumentNote(string Text);

internal sealed record GenericArgumentNote(string Text);

internal sealed record ExplicitTypeArgumentNote(string Text);

internal interface INote;

internal sealed record InterfaceNote(string Text) : INote;

internal record BaseNote(string Text);

internal sealed record DerivedNote(string Text, int At) : BaseNote(Text);

internal record UpcastBaseNote(string Text);

internal sealed record UpcastDerivedNote(string Text, int At) : UpcastBaseNote(Text);

internal record BaseOnlyNote(string Text);

internal sealed record DerivedOnlyNote(string Text, int At) : BaseOnlyNote(Text);

internal readonly record struct BoxedNote(string Text);

internal sealed record DynamicNote(string Text);

internal sealed record CovariantNote(string Text);

internal sealed record HeldNote(string Text);

internal sealed record HolderNote(HeldNote Held);

internal record SelfDescribedNote(string Text)
{
   public string Describe() => $"{this}";
}

internal sealed record InheritedDescribedNote(string Text, int At) : SelfDescribedNote(Text);

internal sealed record FieldNote
{
   public int Count;
}

internal sealed record UnprintedMembersNote(string Text)
{
   public static int Shared => 0;

   internal int Hidden => 0;
}

internal sealed record StoredNote(string Text);

internal sealed record HandFormattedNote(string Text)
{
   public override string ToString() => "note";
}

internal sealed record HandPrintedNote(string Text, int At)
{
   private bool PrintMembers(StringBuilder builder)
   {
      builder.Append(Text);
      return true;
   }
}

internal static class RecordFormattingUses
{
   [System.Runtime.CompilerServices.ModuleInitializer]
   internal static void Run()
   {
      var count = 0;

      count += $"{new InterpolatedNote("a")}".Length;
      count += new ToStringNote("b").ToString().Length;
      count += ("c: " + new ConcatenatedNote("c")).Length;
      count += string.Format("{0}", new ObjectArgumentNote("d")).Length;
      count += Echo(new GenericArgumentNote("e")) is null ? 0 : 1;
      count += Echo<ExplicitTypeArgumentNote>(new ExplicitTypeArgumentNote("f")) is null ? 0 : 1;
      count += Keep(new InterfaceNote("g"));
      count += $"{new DerivedNote("h", 1)}".Length;
      count += Keep(new UpcastDerivedNote("i", 2));
      count += $"{new BaseOnlyNote("j")}".Length + Read(new DerivedOnlyNote("k", 3));
      object boxed = new BoxedNote("l");
      count += boxed.GetHashCode();
      dynamic dynamicNote = new DynamicNote("m");
      count += dynamicNote.GetHashCode();
      IEnumerable<object> covariant = new List<CovariantNote> { new("n") };
      count += covariant.Count();
      count += $"{new HolderNote(new HeldNote("o"))}".Length;
      count += new InheritedDescribedNote("p", 4).Describe().Length;
      count += $"{new FieldNote()}".Length;
      count += $"{new UnprintedMembersNote("q")}".Length;

      var stored = new List<StoredNote> { new("r") };
      count += Read(stored[0]);

      count += $"{new HandFormattedNote("s")}".Length;
      count += $"{new HandPrintedNote("t", 5)}".Length;
      count += $"{new ChainedNote("u", null)}".Length;

      Console.WriteLine(count);
   }

   private static T Echo<T>(T value) => value;

   private static int Keep(INote note) => note.GetHashCode();

   private static int Keep(UpcastBaseNote note) => note.GetHashCode();

   private static int Read(StoredNote note) => note is null ? 0 : 1;

   private static int Read(DerivedOnlyNote note) => note.GetHashCode();
}

internal sealed record ChainedNote(string Text, ChainedNote? Next);

internal sealed record UnreachedNote(string Text);

internal static class UnreachedFormatting
{
   internal static string Format() => $"{new UnreachedNote("v")}";
}

internal sealed record MethodGroupNote(string Text);

internal sealed record UserGroupNote(string Text);

internal sealed record ContravariantNote(string Text);

internal sealed record CovariantReturnNote(string Text);

internal sealed record ExtensionGroupNote(string Text);

internal sealed record TypedGroupNote(string Text);

internal sealed record PrinterNote(string Text);

internal sealed record RelayedNote(string Text);

internal sealed record NestedPrinterNote(string Text);

internal sealed record BoxedOnlyNote(string Text);

internal record PolymorphicBaseNote(string Text);

internal sealed record PolymorphicDerivedNote(string Text, int At) : PolymorphicBaseNote(Text);

internal sealed class Printer<T>
{
   public string Print(T value) => $"{value}";
}

internal sealed class Relay<T>
{
   public string Send(T value) => new Printer<T>().Print(value);
}

internal sealed class Outer<T>
{
   internal sealed class Inner
   {
      public string Print(T value) => $"{value}";
   }
}

internal sealed class Box<T>
{
   private T? _value;

   public Box<T> Put(T value)
   {
      _value = value;
      return this;
   }

   public T? Get() => _value;
}

internal static class NoteExtensions
{
   public static void Show(this object value) => Console.WriteLine(value);
}

internal static class DelegateAndGenericUses
{
   [System.Runtime.CompilerServices.ModuleInitializer]
   internal static void Run()
   {
      var count = 0;

      new List<MethodGroupNote> { new("a") }.ForEach(Console.WriteLine);
      Action<UserGroupNote> userGroup = Log;
      userGroup(new UserGroupNote("b"));
      Action<object> logObject = Log;
      Action<ContravariantNote> contravariant = logObject;
      contravariant(new ContravariantNote("c"));
      Func<object> covariantReturn = MakeCovariantReturnNote;
      count += covariantReturn().GetHashCode();
      Action extension = new ExtensionGroupNote("d").Show;
      extension();
      Action<TypedGroupNote> typedGroup = Take;
      typedGroup(new TypedGroupNote("e"));

      count += new Printer<PrinterNote>().Print(new PrinterNote("f")).Length;
      count += new Relay<RelayedNote>().Send(new RelayedNote("g")).Length;
      count += new Outer<NestedPrinterNote>.Inner().Print(new NestedPrinterNote("h")).Length;
      count += new Box<BoxedOnlyNote>().Put(new BoxedOnlyNote("i")).Get() is null ? 0 : 1;

      var polymorphic = (PolymorphicBaseNote?)Activator.CreateInstance(typeof(PolymorphicDerivedNote), "j", 6);
      count += $"{polymorphic}".Length;

      Console.WriteLine(count);
   }

   private static void Log(object value) => Console.WriteLine(value);

   private static CovariantReturnNote MakeCovariantReturnNote() => new("k");

   private static void Take(TypedGroupNote note) => Console.WriteLine(note is null ? 0 : 1);
}

internal sealed record EnumeratedOnlyNote(string Text);

internal static class EnumeratedOnlyUses
{
   [System.Runtime.CompilerServices.ModuleInitializer]
   internal static void Run()
   {
      IEnumerable<EnumeratedOnlyNote> notes = new List<EnumeratedOnlyNote> { new("a") };
      Action<EnumeratedOnlyNote> take = Take;
      foreach (var note in notes)
         take(note);
   }

   private static void Take(EnumeratedOnlyNote note) => Console.WriteLine(note is null ? 0 : 1);
}

internal sealed record InjectedHandlerNote(string Text);

internal sealed record AbstractSinkNote(string Text);

internal sealed record InjectedStoreNote(string Text);

internal interface IReflectedNote;

internal sealed record ReflectedInterfaceNote(string Text) : IReflectedNote;

internal interface IKeptNote;

internal sealed record KeptInterfaceNote(string Text) : IKeptNote;

internal sealed record ExtensionBlockGroupNote(string Text);

internal interface IHandler<T>
{
   string Handle(T value);
}

internal sealed class LoggingHandler<T> : IHandler<T>
{
   public string Handle(T value) => $"{value}";
}

internal abstract class Sink<T>
{
   public abstract string Write(T value);
}

internal sealed class LogSink<T> : Sink<T>
{
   public override string Write(T value) => $"{value}";
}

internal interface IStore<T>
{
   void Put(T value);

   T? Get();
}

internal sealed class MemoryStore<T> : IStore<T>
{
   private T? _value;

   public void Put(T value) => _value = value;

   public T? Get() => _value;
}

internal sealed class HandlerConsumer(IHandler<InjectedHandlerNote> handler)
{
   public int Run() => handler.Handle(new("a")).Length;
}

internal sealed class SinkConsumer(Sink<AbstractSinkNote> sink)
{
   public int Run() => sink.Write(new("b")).Length;
}

internal sealed class StoreConsumer(IStore<InjectedStoreNote> store)
{
   public int Run()
   {
      store.Put(new("c"));
      return store.Get() is null ? 0 : 1;
   }
}

internal static class NoteBlockExtensions
{
   extension(object value)
   {
      public void ShowBlock() => Console.WriteLine(value);
   }
}

internal static class ReflectionAndBlockUses
{
   [System.Runtime.CompilerServices.ModuleInitializer]
   internal static void Run()
   {
      var count = 0;

      var handler = Activator.CreateInstance(typeof(LoggingHandler<>).MakeGenericType(typeof(InjectedHandlerNote)));
      count += ((HandlerConsumer?)Activator.CreateInstance(typeof(HandlerConsumer), handler))?.Run() ?? 0;
      var sink = Activator.CreateInstance(typeof(LogSink<>).MakeGenericType(typeof(AbstractSinkNote)));
      count += ((SinkConsumer?)Activator.CreateInstance(typeof(SinkConsumer), sink))?.Run() ?? 0;
      var store = Activator.CreateInstance(typeof(MemoryStore<>).MakeGenericType(typeof(InjectedStoreNote)));
      count += ((StoreConsumer?)Activator.CreateInstance(typeof(StoreConsumer), store))?.Run() ?? 0;

      var reflected = (IReflectedNote?)Activator.CreateInstance(typeof(ReflectedInterfaceNote), "d");
      count += $"{reflected}".Length;
      var kept = (IKeptNote?)Activator.CreateInstance(typeof(KeptInterfaceNote), "e");
      count += kept is null ? 0 : 1;

      Action blockGroup = new ExtensionBlockGroupNote("f").ShowBlock;
      blockGroup();

      Console.WriteLine(count);
   }
}
