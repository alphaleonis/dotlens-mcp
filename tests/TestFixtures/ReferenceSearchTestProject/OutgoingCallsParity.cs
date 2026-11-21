using System.Collections;
using System.Runtime.CompilerServices;

namespace ReferenceSearchTestProject;

// The outgoing-call tests assert every call of each ParityUses method, so add no other uses of these members there.

public sealed class ParitySequence
{
   public ParityEnumerator GetEnumerator() => new();
}

public ref struct ParityEnumerator
{
   public int Current => 1;

   public bool MoveNext() => false;

   public void Dispose()
   {
   }
}

public sealed class ParityAwaitable
{
   public ParityAwaiter GetAwaiter() => new();
}

public sealed class ParityAwaiter : INotifyCompletion
{
   public bool IsCompleted => true;

   public int GetResult() => 1;

   public void OnCompleted(Action continuation) => continuation();
}

public sealed class ParityAsyncSequence
{
   public ParityAsyncEnumerator GetAsyncEnumerator() => new();
}

public sealed class ParityAsyncEnumerator
{
   public int Current => 1;

   public ParityStep MoveNextAsync() => new();

   public ParityStep DisposeAsync() => new();
}

public sealed class ParityStep
{
   public ParityStepAwaiter GetAwaiter() => new();
}

public sealed class ParityStepAwaiter : INotifyCompletion
{
   public bool IsCompleted => true;

   public bool GetResult() => false;

   public void OnCompleted(Action continuation) => continuation();
}

public sealed class ParityAsyncResource
{
   public ValueTask DisposeAsync() => default;
}

public class ParityResource : IDisposable
{
   public void Dispose()
   {
   }
}

public sealed class ParityQuery
{
   public ParityQuery Select(Func<int, int> selector) => this;

   public ParityQuery Where(Func<int, bool> predicate) => this;
}

[InterpolatedStringHandler]
public ref struct ParityHandler
{
   public ParityHandler(int literalLength, int formattedCount)
   {
   }

   public void AppendLiteral(string text)
   {
   }

   public void AppendFormatted<T>(T value)
   {
   }
}

public static class ParityLog
{
   public static void Write(ParityHandler handler)
   {
   }
}

public sealed class ParityPinned
{
   private int _value;

   public ref int GetPinnableReference() => ref _value;
}

public sealed class ParitySliced
{
   public int Length => 2;

   public int this[int index] => index;

   public ParitySliced Slice(int start, int length) => this;
}

public sealed class ParityListed
{
   public int Count => 2;

   public int this[int index] => index;

   public ParityListed Slice(int start, int length) => this;
}

public delegate int ParityCallback(int value);

public sealed class ParityValue
{
   public static implicit operator ParityValue(int value) => new();

   public static explicit operator int(ParityValue value) => 0;

   public static ParityValue operator +(ParityValue left, ParityValue right) => left;

   public static ParityValue operator -(ParityValue value) => value;
}

public sealed class ParityCondition
{
   public static bool operator true(ParityCondition condition) => true;

   public static bool operator false(ParityCondition condition) => false;

   public static ParityCondition operator &(ParityCondition left, ParityCondition right) => left;
}

public sealed class ParityPoint
{
   public static bool operator ==(ParityPoint? left, ParityPoint? right) => true;

   public static bool operator !=(ParityPoint? left, ParityPoint? right) => false;

   public override bool Equals(object? obj) => ReferenceEquals(this, obj);

   public override int GetHashCode() => 0;
}

public sealed class ParityBag : IEnumerable<int>
{
   public ParityBag()
   {
   }

   public void Add(int item)
   {
   }

   public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class ParitySpreadSource
{
   public int Count => 1;

   public ParitySpreadEnumerator GetEnumerator() => new();
}

public sealed class ParitySpreadEnumerator
{
   public int Current => 1;

   public bool MoveNext() => false;
}

[AsyncMethodBuilder(typeof(ParityTaskBuilder))]
public sealed class ParityTask
{
}

public sealed class ParityTaskBuilder
{
   public static ParityTaskBuilder Create() => new();

   public ParityTask Task => new();

   public void Start<TStateMachine>(ref TStateMachine stateMachine)
      where TStateMachine : IAsyncStateMachine
   {
   }

   public void SetStateMachine(IAsyncStateMachine stateMachine)
   {
   }

   public void SetException(Exception exception)
   {
   }

   public void SetResult()
   {
   }

   public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
      where TAwaiter : INotifyCompletion
      where TStateMachine : IAsyncStateMachine
   {
   }

   public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
      where TAwaiter : ICriticalNotifyCompletion
      where TStateMachine : IAsyncStateMachine
   {
   }
}

public sealed class ParityCounter
{
   public int Value;

   public void operator +=(int amount) => Value += amount;

   public void operator ++() => Value++;
}

public sealed class ParityPair
{
   public void Deconstruct(out int first, out int second)
   {
      first = 1;
      second = 2;
   }
}

public sealed record ParityRecord(int Value);

public class ParityBase
{
   public ParityBase(int value)
   {
   }
}

public sealed class ParityDerived : ParityBase
{
   public ParityDerived()
      : base(1)
   {
   }

   public ParityDerived(int value)
      : this()
   {
   }

   public int Size => 1;

   public ParityDerived? Next => null;

   public int Read() => Size + (Next?.Size ?? 0);
}

public sealed partial class ParityPartial
{
   public partial int Run();

   public partial int Run() => Helper();

   private int Helper() => 1;
}

public static class ParityUses
{
   public static int Loop(ParitySequence sequence)
   {
      var sum = 0;
      foreach (var item in sequence)
         sum += item;
      return sum;
   }

   public static async Task<int> Await(ParityAwaitable awaitable) => await awaitable;

   public static async Task<int> AsyncLoop(ParityAsyncSequence sequence)
   {
      var sum = 0;
      await foreach (var item in sequence)
         sum += item;
      return sum;
   }

   public static async Task AsyncRelease(ParityAsyncResource resource)
   {
      await using (resource)
      {
      }
   }

   public static void Release(ParityResource resource)
   {
      using (resource)
      {
      }
   }

   public static void GenericRelease<T>(T resource)
      where T : ParityResource
   {
      using (resource)
      {
      }
   }

   public static ParityQuery Query(ParityQuery source) => from item in source where item > 0 select item + 1;

   public static void Interpolate(int value) => ParityLog.Write($"value {value}");

   public static unsafe int Pin(ParityPinned pinned)
   {
      fixed (int* pointer = pinned)
      {
         return *pointer;
      }
   }

   public static int IndexAndRange(ParitySliced sliced)
   {
      var last = sliced[^1];
      var head = sliced[..1];
      return last + head[0];
   }

   public static bool ListPattern(ParityListed list) => list is [1, .. var rest] && rest[0] == 2;

   public static int Callback(ParityCallback callback) => callback(1);

   public static int Convert()
   {
      ParityValue value = 1;
      return (int)value;
   }

   public static ParityValue Operators(ParityValue left, ParityValue right) => -(left + right);

   public static int Condition(ParityCondition left, ParityCondition right) => left && right ? 1 : 0;

   public static bool TupleEquals(ParityPoint left, ParityPoint right) => (left, 1) == (right, 1);

   public static ParityBag Collect() => [1, 2];

   public static ParityBag Initialize() => new ParityBag { 1, 2 };

   public static void Params() => Gather(3, 4);

   public static void Gather(params ParityBag items)
   {
   }

   public static int[] Spread(ParitySpreadSource source) => [.. source];

   public static async ParityTask Built()
   {
      await new ParityAwaitable();
   }

   public static void Accumulate(ParityCounter counter)
   {
      counter += 2;
      counter++;
   }

   public static int Positional(object value) => value is ParityPair (var first, _) ? first : 0;

   public static int Deconstruct(ParityPair pair)
   {
      var (first, second) = pair;
      return first + second;
   }

   public static ParityRecord With(ParityRecord record) => record with { Value = 2 };

   public static int Nested(ParityDerived derived)
   {
      Func<int> read = () => derived.Size;
      return read() + Local();

      int Local() => derived.Read();
   }

   public static async Task Library(Task task, List<int> numbers, int value)
   {
      await task;
      foreach (var number in numbers)
         Console.WriteLine($"{number} {value}");
      Trace(value);
   }

   public static void Trace(int value)
   {
   }

   public static int Mixed(ParityPair pair, ParitySequence sequence)
   {
      pair.Deconstruct(out var first, out _);
      var (second, _) = pair;
      foreach (var item in sequence)
         first += item;
      return first + second + sequence.GetEnumerator().Current;
   }
}

// Each loop below enumerates a cursor interface of its own element type, so it can reach only the cursors declared here.

public interface IParityCursor<T> : IEnumerator<T>
{
}

public sealed class ParityNoneItem
{
}

public sealed class ParityNoneItems
{
   public IParityCursor<ParityNoneItem> GetEnumerator() => throw new InvalidOperationException();
}

public sealed class ParityOneItem
{
}

public sealed class ParityOneItems
{
   public IParityCursor<ParityOneItem> GetEnumerator() => new ParityOneCursor();
}

public sealed class ParityOneCursor : IParityCursor<ParityOneItem>
{
   public ParityOneItem Current => new();

   object IEnumerator.Current => Current;

   public bool MoveNext() => false;

   public void Reset()
   {
   }

   public void Dispose()
   {
   }
}

public sealed class ParityTwoItem
{
}

public sealed class ParityTwoItems
{
   public IParityCursor<ParityTwoItem> GetEnumerator() => new ParityTwoCursor();
}

public sealed class ParityTwoCursor : IParityCursor<ParityTwoItem>
{
   public ParityTwoItem Current => new();

   object IEnumerator.Current => Current;

   public bool MoveNext() => false;

   public void Reset()
   {
   }

   public void Dispose()
   {
   }
}

public sealed class ParityOtherTwoCursor : IParityCursor<ParityTwoItem>
{
   public ParityTwoItem Current => new();

   object IEnumerator.Current => Current;

   public bool MoveNext() => false;

   public void Reset()
   {
   }

   public void Dispose()
   {
   }
}

public class ParityBaseResource : IDisposable
{
   public virtual void Dispose()
   {
   }
}

public class ParityDerivedResource : ParityBaseResource
{
   public override void Dispose()
   {
   }
}

public sealed class ParitySealedResource : ParityBaseResource
{
}

public static class ParityDispatchUses
{
   public static void NoEnumerator(ParityNoneItems items)
   {
      foreach (var item in items)
      {
      }
   }

   public static void OneEnumerator(ParityOneItems items)
   {
      foreach (var item in items)
      {
      }
   }

   public static void TwoEnumerators(ParityTwoItems items)
   {
      foreach (var item in items)
      {
      }
   }

   public static void Unsealed(ParityBaseResource resource)
   {
      using (resource)
      {
      }
   }

   public static void Derived(ParityDerivedResource resource)
   {
      using (resource)
      {
      }
   }

   public static void Sealed(ParitySealedResource resource)
   {
      using (resource)
      {
      }
   }
}

public sealed class ParitySequenceCursor
{
   public int Current => 1;

   public bool MoveNext() => false;
}

public class ParityBaseCollection
{
   public virtual ParitySequenceCursor GetEnumerator() => new();
}

public sealed class ParitySealedCollection : ParityBaseCollection
{
}

public sealed class ParitySiblingCollection : ParityBaseCollection
{
   public override ParitySequenceCursor GetEnumerator() => new();
}

public class ParityBasePoint
{
   public virtual void Deconstruct(out int x, out int y)
   {
      x = 0;
      y = 0;
   }
}

public sealed class ParitySealedPoint : ParityBasePoint
{
}

public sealed class ParitySiblingPoint : ParityBasePoint
{
   public override void Deconstruct(out int x, out int y)
   {
      x = 1;
      y = 1;
   }
}

public class ParityBaseHandle : IDisposable
{
   public virtual void Dispose()
   {
   }
}

public class ParityMiddleHandle : ParityBaseHandle
{
   public override void Dispose()
   {
   }
}

public sealed class ParityLeafHandle : ParityMiddleHandle
{
   public override void Dispose()
   {
   }
}

public sealed class ParityOtherHandle : ParityBaseHandle
{
   public override void Dispose()
   {
   }
}

public static class ParityReachUses
{
   public static int SealedLoop(ParitySealedCollection items)
   {
      var sum = 0;
      foreach (var item in items)
         sum += item;
      return sum;
   }

   public static int SealedDeconstruct(ParitySealedPoint point)
   {
      var (x, y) = point;
      return x + y;
   }

   public static void LeafRelease(ParityLeafHandle handle)
   {
      using (handle)
      {
      }
   }

   public static void MiddleRelease(ParityMiddleHandle handle)
   {
      using (handle)
      {
      }
   }

   public static void BaseRelease(ParityBaseHandle handle)
   {
      using (handle)
      {
      }
   }
}

public interface IParityDefaultPair
{
   void Deconstruct(out int first, out int second)
   {
      first = 0;
      second = 0;
   }
}

public sealed class ParityDefaultPair : IParityDefaultPair
{
}

public sealed class ParityOwnPair : IParityDefaultPair
{
   public void Deconstruct(out int first, out int second)
   {
      first = 1;
      second = 1;
   }
}

public interface IParityReabstractPair : IParityDefaultPair
{
   abstract void IParityDefaultPair.Deconstruct(out int first, out int second);
}

public sealed class ParityReabstractPair : IParityReabstractPair
{
   public void Deconstruct(out int first, out int second)
   {
      first = 2;
      second = 2;
   }
}

public interface IParityOverridePair : IParityDefaultPair
{
   void IParityDefaultPair.Deconstruct(out int first, out int second)
   {
      first = 3;
      second = 3;
   }
}

public sealed class ParityOverridePair : IParityOverridePair
{
}

public interface IParitySealedPair
{
   sealed void Deconstruct(out int first, out int second)
   {
      first = 4;
      second = 4;
   }
}

public sealed class ParitySealedPairValue : IParitySealedPair
{
}

public interface IParityGuard : IDisposable
{
}

public class ParityGuardBase
{
}

public sealed class ParityGuardDerived : ParityGuardBase, IParityGuard
{
   public void Dispose()
   {
   }
}

public sealed class ParityGuardOther : IParityGuard
{
   public void Dispose()
   {
   }
}

public struct ParityGuardStruct : IParityGuard
{
   public void Dispose()
   {
   }
}

public interface IParityFeed<T>
{
   IParityCursor<T> GetEnumerator();
}

public sealed class ParityMultiFeed : IParityFeed<int>, IParityFeed<string>
{
   IParityCursor<int> IParityFeed<int>.GetEnumerator() => throw new InvalidOperationException();

   IParityCursor<string> IParityFeed<string>.GetEnumerator() => throw new InvalidOperationException();
}

[InterpolatedStringHandler]
public class ParityOpenHandler
{
   public ParityOpenHandler(int literalLength, int formattedCount)
   {
   }

   public virtual void AppendLiteral(string text)
   {
   }

   public void AppendFormatted<T>(T value)
   {
   }
}

public sealed class ParityDerivedHandler : ParityOpenHandler
{
   public ParityDerivedHandler(int literalLength, int formattedCount)
      : base(literalLength, formattedCount)
   {
   }

   public override void AppendLiteral(string text)
   {
   }
}

public static class ParityOpenLog
{
   public static void Write(ParityOpenHandler handler)
   {
   }
}

public static class ParityEdgeUses
{
   public static int DefaultDeconstruct(IParityDefaultPair pair)
   {
      var (first, second) = pair;
      return first + second;
   }

   public static int OverrideDeconstruct(IParityOverridePair pair)
   {
      var (first, second) = pair;
      return first + second;
   }

   public static int SealedDeconstruct(IParitySealedPair pair)
   {
      var (first, second) = pair;
      return first + second;
   }

   public static void ClassAndInterface<T>(T value)
      where T : ParityGuardBase, IParityGuard
   {
      using (value)
      {
      }
   }

   public static void StructAndInterface<T>(T value)
      where T : struct, IParityGuard
   {
      using (value)
      {
      }
   }

   public static void InterfaceOnly<T>(T value)
      where T : IParityGuard
   {
      using (value)
      {
      }
   }

   public static void StructRelease(ParityGuardStruct value)
   {
      using (value)
      {
      }
   }

   public static void IntFeed(IParityFeed<int> feed)
   {
      foreach (var item in feed)
      {
      }
   }

   public static void StringFeed(IParityFeed<string> feed)
   {
      foreach (var item in feed)
      {
      }
   }

   public static void OpenInterpolate(int value) => ParityOpenLog.Write($"value {value}");
}
