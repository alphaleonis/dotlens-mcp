namespace RecordEqualityTestProject;

internal sealed record EqualsOperatorKey(string Text);

internal sealed record NotEqualsOperatorKey(string Text);

internal sealed record EqualsCallKey(string Text);

internal sealed record HashCallKey(string Text);

internal record CalledBaseKey(string Text);

internal sealed record CalledDerivedKey(string Text, int At) : CalledBaseKey(Text);

internal record ComparedBaseKey(string Text);

internal sealed record ComparedDerivedKey(string Text, int At) : ComparedBaseKey(Text);

internal sealed record ObjectKey(string Text)
{
   private int Hidden { get; } = 1;
}

internal interface IKey;

internal sealed record InterfaceKey(string Text) : IKey
{
   private int Hidden { get; } = 1;
}

internal sealed record EquatableKey(string Text);

internal record UpcastBaseKey(string Text);

internal sealed record UpcastDerivedKey(string Text, int At) : UpcastBaseKey(Text)
{
   private int Hidden { get; } = 1;
}

internal sealed record DynamicKey(string Text)
{
   private int Hidden { get; } = 1;
}

internal sealed record TypeParameterKey(string Text)
{
   private int Hidden { get; } = 1;
}

internal sealed record CovariantKey(string Text)
{
   private int Hidden { get; } = 1;
}

internal sealed record GenericMethodKey(string Text)
{
   private int Hidden { get; } = 1;
}

internal sealed record DictionaryKey(string Text);

internal sealed record HashSetKey(string Text);

internal sealed record ListContainsKey(string Text);

internal sealed record TupleKeyedKey(string Text);

internal sealed record RegisteredKey(string Text);

internal sealed record RelayedKey(string Text);

internal sealed record MatchedKey(string Text);

internal sealed record ConstrainedKey(string Text);

internal sealed record HeldKey(string Text);

internal sealed record HolderKey(HeldKey Held);

internal sealed record TupleComparedKey(string Text);

internal readonly record struct StructKey(int Value);

internal sealed record MethodGroupKey(string Text);

internal sealed record ObjectGroupKey(string Text)
{
   private int Hidden { get; } = 1;
}

internal record LayerKey<T>(T Value);

internal record MiddleLayerKey<T>(int Depth, T Value) : LayerKey<T>(Value);

internal sealed record LayeredKey(string Text);

internal sealed record DeepLayeredKey(LayeredKey Value) : MiddleLayerKey<LayeredKey>(1, Value);

internal record WrapperKey<T>((T Item, int Count) Pair);

internal sealed record WrappedKey(string Text);

internal sealed record WrappingKey((WrappedKey Item, int Count) Pair) : WrapperKey<WrappedKey>(Pair);

internal sealed record HeldInStructKey(string Text);

internal readonly struct StructHolder(HeldInStructKey item)
{
   public HeldInStructKey Item { get; } = item;
}

internal sealed record FieldKey
{
   public int Count = 1;

   private readonly int _hidden = 2;

   public event Action? Changed;
}

internal sealed record OwnTypeOnlyKey(string Text);

internal sealed record ListStoredKey(string Text);

internal sealed record SourceBoxedKey(string Text);

internal sealed record HandEquatedKey(string Text, int Skipped)
{
   public bool Equals(HandEquatedKey? other) => other is not null && Text == other.Text;

   public override int GetHashCode() => Text.GetHashCode();
}

internal sealed class Caster<T>
   where T : class
{
   public T? Cast(TypeParameterKey key) => key as T;
}

internal sealed class Registry<T>
{
   private readonly HashSet<T> _items = [];

   public bool Add(T item) => _items.Add(item);
}

internal sealed class Relay<T>
{
   private readonly Registry<T> _registry = new();

   public bool Send(T item) => _registry.Add(item);
}

internal sealed class Matcher<T>
{
   public bool Same(T first, T second) => EqualityComparer<T>.Default.Equals(first, second);
}

internal sealed class ConstrainedMatcher<T>
   where T : IEquatable<T>
{
   public bool Same(T first, T second) => first.Equals(second);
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

internal static class RecordEqualityUses
{
   [System.Runtime.CompilerServices.ModuleInitializer]
   internal static void Run()
   {
      var count = 0;

      count += new EqualsOperatorKey("a") == new EqualsOperatorKey("a") ? 1 : 0;
      count += new NotEqualsOperatorKey("b") != new NotEqualsOperatorKey("b") ? 1 : 0;
      count += new EqualsCallKey("c").Equals(new EqualsCallKey("c")) ? 1 : 0;
      count += new HashCallKey("d").GetHashCode();
      count += new CalledDerivedKey("e", 1).Equals(new CalledDerivedKey("e", 1)) ? 1 : 0;
      var comparedFirst = (ComparedBaseKey?)Activator.CreateInstance(typeof(ComparedDerivedKey), "f", 2);
      var comparedSecond = (ComparedBaseKey?)Activator.CreateInstance(typeof(ComparedDerivedKey), "f", 2);
      count += comparedFirst == comparedSecond ? 1 : 0;
      count += Keep(new ObjectKey("g"));
      count += Keep(new InterfaceKey("h"));
      IEquatable<EquatableKey> equatable = new EquatableKey("i");
      count += Take(equatable);
      count += Keep(new UpcastDerivedKey("j", 3));
      dynamic dynamicKey = new DynamicKey("k");
      count += dynamicKey is null ? 0 : 1;
      count += new Caster<object>().Cast(new TypeParameterKey("l")) is null ? 0 : 1;
      IEnumerable<object> covariant = new List<CovariantKey> { new("m") };
      count += covariant is null ? 0 : 1;
      count += new[] { new GenericMethodKey("n"), new GenericMethodKey("n") }.Distinct().Count();
      var dictionary = new Dictionary<DictionaryKey, int>();
      dictionary[new DictionaryKey("o")] = 1;
      count += dictionary.Count;
      count += new HashSet<HashSetKey> { new("p") }.Count;
      count += new List<ListContainsKey> { new("q") }.Contains(new ListContainsKey("q")) ? 1 : 0;
      count += new Dictionary<(TupleKeyedKey, int), int> { [(new TupleKeyedKey("r"), 1)] = 1 }.Count;
      count += new Registry<RegisteredKey>().Add(new RegisteredKey("s")) ? 1 : 0;
      count += new Relay<RelayedKey>().Send(new RelayedKey("t")) ? 1 : 0;
      count += new Matcher<MatchedKey>().Same(new MatchedKey("u"), new MatchedKey("u")) ? 1 : 0;
      count += new ConstrainedMatcher<ConstrainedKey>().Same(new ConstrainedKey("v"), new ConstrainedKey("v")) ? 1 : 0;
      count += new HolderKey(new HeldKey("w")) == new HolderKey(new HeldKey("w")) ? 1 : 0;
      count += (new TupleComparedKey("x"), 1) == (new TupleComparedKey("x"), 1) ? 1 : 0;
      count += new StructKey(1) == new StructKey(1) ? 1 : 0;
      Func<MethodGroupKey?, MethodGroupKey?, bool> sameGroup = EqualityComparer<MethodGroupKey>.Default.Equals;
      count += sameGroup(new MethodGroupKey("y"), new MethodGroupKey("y")) ? 1 : 0;
      Func<ObjectGroupKey, ObjectGroupKey, bool> sameObjects = Equals;
      count += sameObjects(new ObjectGroupKey("z"), new ObjectGroupKey("z")) ? 1 : 0;
      count += new FieldKey() == new FieldKey() ? 1 : 0;
      count += new HandEquatedKey("a", 1) == new HandEquatedKey("a", 2) ? 1 : 0;
      count += new DeepLayeredKey(new LayeredKey("b")) == new DeepLayeredKey(new LayeredKey("b")) ? 1 : 0;
      count += new WrappingKey((new WrappedKey("c"), 1)) == new WrappingKey((new WrappedKey("c"), 1)) ? 1 : 0;
      count += new HashSet<StructHolder> { new(new HeldInStructKey("d")) }.Contains(new StructHolder(new HeldInStructKey("d"))) ? 1 : 0;

      Console.WriteLine(count);
   }

   private static int Keep(object value) => value is null ? 0 : 1;

   private static int Keep(IKey key) => key is null ? 0 : 1;

   private static int Keep(UpcastBaseKey key) => key is null ? 0 : 1;

   private static int Take(IEquatable<EquatableKey> equatable) => 1;
}

internal static class StoredOnlyUses
{
   [System.Runtime.CompilerServices.ModuleInitializer]
   internal static void Run()
   {
      var count = 0;

      var own = new OwnTypeOnlyKey("a");
      var copy = own with { };
      count += Pass(copy) is { } ? 1 : 0;
      count += own is null ? 0 : 1;

      var list = new List<ListStoredKey> { new("b") };
      list.Add(new ListStoredKey("c"));
      list[0] = list[1];
      count += list.Count;
      foreach (var key in list)
         count += key is null ? 0 : 1;
      List<ListStoredKey> fromExpression = [new("d")];
      count += fromExpression.Count;
      using (var listEnumerator = list.GetEnumerator())
         count += listEnumerator.MoveNext() && listEnumerator.Current is { } ? 1 : 0;
      IEnumerable<ListStoredKey> sequence = list;
      foreach (var key in sequence)
         count += key is null ? 0 : 1;
      using (var sequenceEnumerator = sequence.GetEnumerator())
         count += sequenceEnumerator.MoveNext() && sequenceEnumerator.Current is { } ? 1 : 0;

      count += new Box<SourceBoxedKey>().Put(new SourceBoxedKey("e")).Get() is null ? 0 : 1;

      Console.WriteLine(count);
   }

   private static OwnTypeOnlyKey Pass(OwnTypeOnlyKey key) => key;
}

internal sealed record UnreachedKey(string Text);

internal static class UnreachedEquality
{
   internal static bool Compare() => new UnreachedKey("a") == new UnreachedKey("a");
}
