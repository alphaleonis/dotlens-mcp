using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CrossFrameworkLibrary;

// Nothing in source creates these types, so only calls through the framework interfaces they implement can run them.
internal sealed class ReflectedResource : IDisposable
{
   public void Dispose() => FreeResource();

   private static void FreeResource()
   {
   }
}

internal sealed class ReflectedExplicitResource : IDisposable
{
   void IDisposable.Dispose() => FreeExplicitResource();

   private static void FreeExplicitResource()
   {
   }
}

internal sealed class ReflectedAsyncResource : IAsyncDisposable
{
   public ValueTask DisposeAsync() => FreeAsyncResource();

   private static ValueTask FreeAsyncResource() => default;
}

internal sealed class ReflectedSequence : IEnumerable<int>
{
   public IEnumerator<int> GetEnumerator() => StartSequence();

   IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

   private static IEnumerator<int> StartSequence() => throw new NotSupportedException();
}

internal sealed class ReflectedCursor : IEnumerator<int>
{
   public int Current => ReadCursor();

   object IEnumerator.Current => Current;

   public bool MoveNext() => StepCursor();

   public void Reset()
   {
   }

   public void Dispose() => CloseCursor();

   private static int ReadCursor() => 0;

   private static bool StepCursor() => false;

   private static void CloseCursor()
   {
   }
}

internal sealed class ReflectedProvider : IServiceProvider
{
   public object GetService(Type serviceType) => FindService(serviceType);

   private static object FindService(Type serviceType) => serviceType;
}

internal sealed class ReflectedExplicitProvider : IServiceProvider
{
   object IServiceProvider.GetService(Type serviceType) => FindExplicitService(serviceType);

   private static object FindExplicitService(Type serviceType) => serviceType;
}

internal sealed class ReflectedOrderKey : IEquatable<ReflectedOrderKey>, IComparable<ReflectedOrderKey>
{
   public bool Equals(ReflectedOrderKey? other) => MatchKey(other);

   public int CompareTo(ReflectedOrderKey? other) => OrderKey(other);

   private static bool MatchKey(ReflectedOrderKey? other) => other is null;

   private static int OrderKey(ReflectedOrderKey? other) => 0;
}
