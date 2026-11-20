using System.Runtime.CompilerServices;

namespace ReferenceSearchTestProject;

// The tests assert every use of each member that they look up, so add no other uses.

[AsyncMethodBuilder(typeof(BuiltTaskBuilder))]
public sealed class BuiltTask
{
}

public sealed class BuiltTaskBuilder
{
   public static BuiltTaskBuilder Create() => new();

   public BuiltTask Task => new();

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

[AsyncMethodBuilder(typeof(BuiltValueTaskBuilder<>))]
public sealed class BuiltValueTask<T>
{
}

public sealed class BuiltValueTaskBuilder<T>
{
   public static BuiltValueTaskBuilder<T> Create() => new();

   public BuiltValueTask<T> Task => new();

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

   public void SetResult(T result)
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

public sealed class OverrideTaskBuilder
{
   public static OverrideTaskBuilder Create() => new();

   public BuiltTask Task => new();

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

public sealed class BuilderAwaitable
{
   public BuilderAwaiter GetAwaiter() => new();
}

public sealed class BuilderAwaiter : INotifyCompletion
{
   public bool IsCompleted => true;

   public void GetResult()
   {
   }

   public void OnCompleted(Action continuation) => continuation();
}

public static class BuilderUses
{
   public static async BuiltTask Plain()
   {
      await new BuilderAwaitable();
      await Task.Yield();
   }

   public static async BuiltValueTask<int> Generic()
   {
      await Task.Yield();
      return 1;
   }

   [AsyncMethodBuilder(typeof(OverrideTaskBuilder))]
   public static async BuiltTask Overridden()
   {
      await Task.Yield();
   }

   public static void Nested()
   {
      Func<BuiltTask> lambda = async () => await new BuilderAwaitable();
      Func<BuiltTask> attributed = [AsyncMethodBuilder(typeof(OverrideTaskBuilder))] async BuiltTask () => await new BuilderAwaitable();
      lambda();
      attributed();
      _ = Local();

      async BuiltTask Local() => await Task.Yield();
   }

   public static async BuiltTask Enclosing()
   {
      Func<Task> inner = async () => await new BuilderAwaitable();
      await Task.Yield();
   }

   public static async BuiltTask Dynamic(dynamic awaitable)
   {
      await awaitable;
   }
}
