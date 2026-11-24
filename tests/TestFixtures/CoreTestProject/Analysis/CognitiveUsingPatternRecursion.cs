using System.Collections;
using System.Runtime.CompilerServices;

namespace CoreTestProject.Analysis;

// Each comment gives the cognitive complexity increments of the constructs on its line.
public sealed class CognitiveUsingStatementResource : IDisposable
{
   public static void ReleaseStatement() // +1 for the cycle through the end of using
   {
      using (var resource = new CognitiveUsingStatementResource())
      {
      }
   }

   public void Dispose()
      => ReleaseStatement(); // +1 for the cycle through the end of using
}

public sealed class CognitiveUsingDeclarationResource : IDisposable
{
   public static void ReleaseDeclaration() // +1 for the cycle through the end of using
   {
      using var resource = new CognitiveUsingDeclarationResource();
   }

   void IDisposable.Dispose()
      => ReleaseDeclaration(); // +1 for the cycle through the end of using
}

public ref struct CognitiveRefStructResource
{
   public static void ReleaseRefStruct(CognitiveRefStructResource resource) // +1 for the cycle through the end of using
   {
      using (resource)
      {
      }
   }

   public void Dispose()
      => ReleaseRefStruct(this); // +1 for the cycle through the end of using
}

public struct CognitiveStructResource : IDisposable
{
   public static void ReleaseNullable(CognitiveStructResource? resource) // +1 for the cycle through the end of using
   {
      using (resource)
      {
      }
   }

   public void Dispose()
      => ReleaseNullable(this); // +1 for the cycle through the end of using
}

public class CognitiveDisposableBase : IDisposable
{
   public static void ReleaseConstrained<T>(T resource) // +1 for the cycle through the end of using
      where T : CognitiveDisposableBase
   {
      using (resource)
      {
      }
   }

   public static void ReleaseUnconstrained<T>(T resource)
      where T : IDisposable
   {
      using (resource)
      {
      }
   }

   public virtual void Dispose()
      => ReleaseConstrained(this); // +1 for the cycle through the end of using
}

public sealed class CognitiveDisposableDerived : CognitiveDisposableBase
{
   public override void Dispose()
      => ReleaseUnconstrained(this);
}

public sealed class CognitiveAsyncDisposableResource : IAsyncDisposable
{
   public static async Task ReleaseInterfaceAsync(CognitiveAsyncDisposableResource resource) // +1 for the cycle through the end of await using
   {
      await using (resource)
      {
      }
   }

   public ValueTask DisposeAsync()
      => new(ReleaseInterfaceAsync(this)); // +1 for the cycle through the end of await using
}

public sealed class CognitiveAsyncPatternResource
{
   public static async Task ReleasePatternAsync(CognitiveAsyncPatternResource resource) // +1 for the cycle through the await of await using
   {
      await using var held = resource;
   }

   public CognitiveDisposal DisposeAsync()
      => new();
}

public sealed class CognitiveDisposal
{
   public Awaiter GetAwaiter()
      => new();

   public sealed class Awaiter : INotifyCompletion
   {
      public bool IsCompleted
         => true;

      public void GetResult()
         => _ = CognitiveAsyncPatternResource.ReleasePatternAsync(new()); // +1 for the cycle through the await of await using

      public void OnCompleted(Action continuation)
      {
      }
   }
}

public sealed class CognitiveDisposingSource
{
   public Enumerator GetEnumerator()
      => new();

   public static int DrainDisposing() // +1 for the cycle through the end of foreach
   {
      foreach (var item in new CognitiveDisposingSource()) // +1
         return item;
      return 0;
   }

   public sealed class Enumerator : IDisposable
   {
      public int Current
         => 0;

      public bool MoveNext()
         => false;

      public void Dispose()
         => DrainDisposing(); // +1 for the cycle through the end of foreach
   }
}

public sealed class CognitiveFlagSource
{
   public Enumerator GetAsyncEnumerator()
      => new();

   public static async Task DrainFlagsAsync() // +1 for the cycle through the await of await foreach
   {
      await foreach (var item in new CognitiveFlagSource()) // +1
      {
      }
   }

   public sealed class Enumerator : IAsyncDisposable
   {
      public int Current
         => 0;

      public CognitiveMoveNextFlag MoveNextAsync()
         => new();

      public ValueTask DisposeAsync()
         => ValueTask.CompletedTask;
   }
}

public sealed class CognitiveMoveNextFlag
{
   public Awaiter GetAwaiter()
      => new();

   public sealed class Awaiter : INotifyCompletion
   {
      public bool IsCompleted
         => true;

      public bool GetResult()
      {
         _ = CognitiveFlagSource.DrainFlagsAsync(); // +1 for the cycle through the await of await foreach
         return false;
      }

      public void OnCompleted(Action continuation)
      {
      }
   }
}

public sealed class CognitiveSliceable
{
   public int Length
      => 2;

   public int this[int index]
      => index;

   public static bool MatchHead(CognitiveSliceable values) // +1 for the cycle through the list pattern
      => values is [1, .. var rest];

   public CognitiveSliceable Slice(int start, int length)
   {
      MatchHead(this); // +1 for the cycle through the list pattern
      return this;
   }
}

public sealed class CognitiveTupleElement
{
   public static bool CompareTuples(CognitiveTupleElement left, CognitiveTupleElement right) // +1 for the cycle through the tuple equality
      => (left, 1) == (right, 1);

   public static bool ContrastTuples(CognitiveTupleElement left, CognitiveTupleElement right) // +1 for the cycle through the tuple inequality
      => (left, 1) != (right, 1);

   public static bool operator ==(CognitiveTupleElement left, CognitiveTupleElement right)
      => CompareTuples(left, right); // +1 for the cycle through the tuple equality

   public static bool operator !=(CognitiveTupleElement left, CognitiveTupleElement right)
      => ContrastTuples(left, right); // +1 for the cycle through the tuple inequality

   public override bool Equals(object? obj)
      => ReferenceEquals(this, obj);

   public override int GetHashCode()
      => 0;
}

public abstract class CognitiveAddedCollectionBase : IEnumerable<int>
{
   public IEnumerator<int> GetEnumerator()
      => Enumerable.Empty<int>().GetEnumerator();

   IEnumerator IEnumerable.GetEnumerator()
      => GetEnumerator();
}

public sealed class CognitiveAddedCollection : CognitiveAddedCollectionBase
{
   public static CognitiveAddedCollection FillCollection() // +1 for the cycle through the Add of a collection expression
      => [1, 2];

   public void Add(int value)
      => FillCollection(); // +1 for the cycle through the Add of a collection expression
}

public sealed class CognitiveParamsCollection : CognitiveAddedCollectionBase
{
   public static void GatherParams() // +1 for the cycle through the Add of a params collection
      => TakeParams(1, 2);

   public static void TakeParams(params CognitiveParamsCollection values)
   {
   }

   public void Add(int value)
      => GatherParams(); // +1 for the cycle through the Add of a params collection
}

public sealed class CognitiveSpreadCollection : CognitiveAddedCollectionBase
{
   public static CognitiveSpreadCollection MergeSpread(int[] values) // +1 for the cycle through the Add of a spread
      => [.. values];

   public void Add(int value)
      => MergeSpread([]); // +1 for the cycle through the Add of a spread
}

public sealed class CognitivePinnable
{
   private int _value;

   public static unsafe void PinValue(CognitivePinnable pinnable) // +1 for the cycle through fixed
   {
      fixed (int* pointer = pinnable)
      {
      }
   }

   public ref int GetPinnableReference()
   {
      PinValue(this); // +1 for the cycle through fixed
      return ref _value;
   }
}

[AsyncMethodBuilder(typeof(CognitiveTaskBuilder))]
public sealed class CognitiveTask
{
   public static async CognitiveTask RunBuilt() // +1 for the cycle through the async method builder
      => await Task.Yield();
}

public sealed class CognitiveTaskBuilder
{
   public static CognitiveTaskBuilder Create()
      => new();

   public CognitiveTask Task
      => new();

   public void Start<TStateMachine>(ref TStateMachine stateMachine)
      where TStateMachine : IAsyncStateMachine
   {
      _ = CognitiveTask.RunBuilt(); // +1 for the cycle through the async method builder
      stateMachine.MoveNext();
   }

   public void SetStateMachine(IAsyncStateMachine stateMachine)
   {
   }

   public void SetResult()
   {
   }

   public void SetException(Exception exception)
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

public sealed class CognitiveQueuedItem
{
   public static Queue<CognitiveQueuedItem> FillQueue() // +1 for the cycle through an extension Add on a referenced collection type
      => [new CognitiveQueuedItem()];
}

public static class CognitiveQueuedItemExtensions
{
   public static void Add(this Queue<CognitiveQueuedItem> queue, CognitiveQueuedItem item)
      => CognitiveQueuedItem.FillQueue(); // +1 for the cycle through an extension Add on a referenced collection type
}
