using System.Runtime.CompilerServices;

namespace ReferenceSearchTestProject;

// The tests assert every use of each member that they look up, so add no other uses.

public sealed class InsertedAwaitable
{
   public InsertedAwaiter GetAwaiter() => new();
}

public sealed class InsertedAwaiter : INotifyCompletion
{
   public bool IsCompleted => true;

   public int GetResult() => 1;

   public void OnCompleted(Action continuation) => continuation();
}

public sealed class InsertedCriticalAwaitable
{
   public InsertedCriticalAwaiter GetAwaiter() => new();
}

public sealed class InsertedCriticalAwaiter : ICriticalNotifyCompletion
{
   public bool IsCompleted => true;

   public void GetResult()
   {
   }

   public void OnCompleted(Action continuation) => continuation();

   public void UnsafeOnCompleted(Action continuation) => continuation();
}

public sealed class InsertedGenericAwaitable<T>
{
}

public static class InsertedGenericAwaitableExtensions
{
   extension<T>(InsertedGenericAwaitable<T> awaitable)
   {
      public InsertedAwaiter GetAwaiter() => new();
   }
}

public sealed class InsertedAsyncSequence
{
   public InsertedAsyncEnumerator GetAsyncEnumerator() => new();
}

public sealed class InsertedAsyncEnumerator
{
   public int Current => 1;

   public InsertedStepAwaitable MoveNextAsync() => new();

   public InsertedStepAwaitable DisposeAsync() => new();
}

public sealed class InsertedStepAwaitable
{
   public InsertedStepAwaiter GetAwaiter() => new();
}

public sealed class InsertedStepAwaiter : INotifyCompletion
{
   public bool IsCompleted => true;

   public bool GetResult() => false;

   public void OnCompleted(Action continuation) => continuation();
}

public sealed class InsertedExtendedSequence
{
}

public static class InsertedExtendedSequenceExtensions
{
   public static InsertedAsyncEnumerator GetAsyncEnumerator(this InsertedExtendedSequence sequence) => new();
}

public sealed class InsertedBlockSequence
{
}

public static class InsertedBlockSequenceExtensions
{
   extension(InsertedBlockSequence sequence)
   {
      public InsertedAsyncEnumerator GetAsyncEnumerator() => new();
   }
}

public sealed class InsertedSpanSequence
{
   public InsertedSpanEnumerator GetEnumerator() => new();
}

public ref struct InsertedSpanEnumerator
{
   public int Current => 1;

   public bool MoveNext() => false;

   public void Dispose()
   {
   }
}

public sealed class InsertedAsyncResource
{
   public ValueTask DisposeAsync() => default;
}

public sealed class InsertedHiddenAsyncResource : IAsyncDisposable
{
   ValueTask IAsyncDisposable.DisposeAsync() => default;
}

public sealed class InsertedConvertible
{
   public static implicit operator InsertedConvertible(int value) => new();

   public static explicit operator InsertedConvertible(string text) => new();

   public static InsertedConvertible operator +(InsertedConvertible left, InsertedConvertible right) => left;
}

public sealed class InsertedCondition
{
   public static bool operator true(InsertedCondition condition) => true;

   public static bool operator false(InsertedCondition condition) => false;

   public static InsertedCondition operator &(InsertedCondition left, InsertedCondition right) => left;

   public static InsertedCondition operator |(InsertedCondition left, InsertedCondition right) => left;
}

public sealed class InsertedBlockCondition
{
}

public static class InsertedBlockConditionExtensions
{
   extension(InsertedBlockCondition)
   {
      public static bool operator true(InsertedBlockCondition condition) => true;

      public static bool operator false(InsertedBlockCondition condition) => false;

      public static InsertedBlockCondition operator &(InsertedBlockCondition left, InsertedBlockCondition right) => left;
   }
}

public sealed class InsertedQuery<T>
{
   public InsertedQuery<TResult> Select<TResult>(Func<T, TResult> selector) => new();

   public InsertedQuery<TResult> SelectMany<TOther, TResult>(Func<T, InsertedQuery<TOther>> collection, Func<T, TOther, TResult> result) => new();

   public InsertedQuery<T> Where(Func<T, bool> predicate) => this;

   public InsertedQuery<T> OrderBy<TKey>(Func<T, TKey> key) => this;

   public InsertedQuery<T> ThenByDescending<TKey>(Func<T, TKey> key) => this;

   public InsertedQuery<TKey> GroupBy<TKey>(Func<T, TKey> key) => new();

   public InsertedQuery<TResult> Join<TInner, TKey, TResult>(
      InsertedQuery<TInner> inner, Func<T, TKey> outerKey, Func<TInner, TKey> innerKey, Func<T, TInner, TResult> result) => new();

   public InsertedQuery<TResult> GroupJoin<TInner, TKey, TResult>(
      InsertedQuery<TInner> inner, Func<T, TKey> outerKey, Func<TInner, TKey> innerKey, Func<T, InsertedQuery<TInner>, TResult> result) => new();

   public InsertedQuery<TResult> Cast<TResult>() => new();
}

public sealed class InsertedExtendedQuery
{
}

public static class InsertedExtendedQueryExtensions
{
   public static InsertedExtendedQuery Where(this InsertedExtendedQuery query, Func<int, bool> predicate) => query;
}

public sealed class InsertedGenericQuery<T>
{
}

public static class InsertedGenericQueryExtensions
{
   extension<T>(InsertedGenericQuery<T> query)
   {
      public InsertedGenericQuery<T> Where(Func<T, bool> predicate) => query;
   }
}

[InterpolatedStringHandler]
public ref struct InsertedHandler
{
   public InsertedHandler(int literalLength, int formattedCount)
   {
   }

   public void AppendLiteral(string text)
   {
   }

   public void AppendFormatted<T>(T value)
   {
   }
}

public sealed class InsertedPinned
{
   private int _value;

   public ref int GetPinnableReference() => ref _value;
}

public sealed class InsertedExtendedPinned
{
   public int Value;
}

public static class InsertedExtendedPinnedExtensions
{
   public static ref int GetPinnableReference(this InsertedExtendedPinned pinned) => ref pinned.Value;
}

public sealed class InsertedSliced
{
   public int Length => 2;

   public int this[int index] => index;

   public InsertedSliced Slice(int start, int length) => this;
}

public sealed class InsertedCounted
{
   public int Count => 2;

   public int this[int index] => index;
}

public delegate int InsertedDelegate(int value);

public static class InsertedCallUses
{
   public static async Task<int> Await(InsertedAwaitable awaitable, InsertedCriticalAwaitable critical, InsertedGenericAwaitable<string> generic)
   {
      var first = await awaitable;
      await critical;
      return first + await generic;
   }

   public static async Task Loop(InsertedAsyncSequence sequence, InsertedExtendedSequence extended, InsertedBlockSequence block)
   {
      await foreach (var item in sequence)
      {
      }

      await foreach (var item in extended)
      {
      }

      await foreach (var item in block)
      {
      }
   }

   public static void SpanLoop(InsertedSpanSequence sequence)
   {
      foreach (var item in sequence)
      {
      }
   }

   public static async Task Release(InsertedAsyncResource resource, InsertedHiddenAsyncResource hidden)
   {
      await using (resource)
      {
      }

      await using var declared = hidden;
   }

   public static InsertedConvertible Convert(InsertedConvertible value, string[] texts, (int, int) pair)
   {
      InsertedConvertible local = 1;
      var sum = value + 2;
      foreach (InsertedConvertible text in texts)
         sum += text;
      (InsertedConvertible first, var second) = pair;
      return (InsertedConvertible)3 + first;
   }

   public static InsertedConvertible Returned() => 4;

   public static int Test(InsertedCondition condition, InsertedBlockCondition block)
   {
      if (condition)
         return 1;
      var both = condition && condition;
      var either = condition || condition;
      var blocks = block && block;
      return condition ? 2 : 3;
   }

   public static InsertedQuery<int> Query(InsertedQuery<object> query, InsertedExtendedQuery extended, InsertedGenericQuery<int> generic)
   {
      var extendedResult = from item in extended where item > 0 select item;
      var genericResult = from item in generic where item > 0 select item;
      var joined = from int item in query
                   from other in query
                   join inner in query on item equals inner
                   join grouped in query on item equals grouped into matches
                   orderby item, other descending
                   select item;
      return from item in joined where item > 0 group item by item;
   }

   public static void Format(int value)
   {
      InsertedHandler handler = $"a{value}b";
   }

   public static unsafe int Pin(InsertedPinned pinned, InsertedExtendedPinned extended)
   {
      fixed (int* first = pinned, second = extended)
      {
         return *first + *second;
      }
   }

   public static int Ranges(InsertedSliced sliced, InsertedCounted counted)
   {
      var slice = sliced[1..2];
      var last = counted[^1];
      var matched = sliced is [_, .. var rest] && counted is [_, 2];
      return last + slice.Length;
   }

   public static int Call(InsertedDelegate callback) => callback(1) + callback.Invoke(2);
}
