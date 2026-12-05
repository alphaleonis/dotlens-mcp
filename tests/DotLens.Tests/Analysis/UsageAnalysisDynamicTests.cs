using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers which uses of members on a dynamic value make find_unused_code count a member as used, by name and by the
/// counts of arguments.
/// </summary>
public class UsageAnalysisDynamicTests
{
   // Nothing creates the internal types, so only a use on a dynamic value can run their members. Live.Run is public,
   // so it runs.
   private const string DynamicUses = """
      using System;
      using System.Collections;
      using System.Runtime.CompilerServices;
      using System.Threading.Tasks;

      internal sealed class Shape : IDisposable, IAsyncDisposable
      {
         public string Area() => "";
         public string Scaled(int scale, int offset = 0) => "";
         public string Joined(params string[] parts) => "";
         public T Converted<T>() => default!;
         public int Sides => 0;
         public int Count;
         public Action? Changed;
         public event Action? Moved;
         public int this[int i] => i;
         public void Dispose() { }
         public ValueTask DisposeAsync() => default;
         public static string Make() => "";
         public override bool Equals(object? obj) => Compared();
         public override int GetHashCode() => 0;
         private bool Compared() => true;
      }

      internal static class ShapeExtensions
      {
         public static string Outline(this Shape shape) => "";
      }

      internal sealed class Lease : IDisposable
      {
         void IDisposable.Dispose() => Released();
         private void Released() { }
      }

      internal sealed class Bag : IEnumerable
      {
         public IEnumerator GetEnumerator() => Enumerate();
         private IEnumerator Enumerate() => Array.Empty<int>().GetEnumerator();
      }

      internal sealed class Awaitable
      {
         public Awaiter GetAwaiter() => new();
      }

      internal sealed class Awaiter : INotifyCompletion
      {
         public bool IsCompleted => true;
         public void GetResult() { }
         public void OnCompleted(Action continuation) { }
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run makes one use on a dynamic value. See UsageAnalysis.GetDynamicUses.
   /// </summary>
   [Theory]
   [InlineData("public static object Run(dynamic d) => d.Area();", "Shape", "Area", true)]
   [InlineData("public static object Run(dynamic d) => d.Area(1);", "Shape", "Area", false)]
   [InlineData("public static object Run(dynamic d) => d.Area<int>();", "Shape", "Area", false)]
   [InlineData("public static object Run(dynamic d) => d.Area;", "Shape", "Area", false)]
   [InlineData("public static object Run(dynamic d) => d.Scaled(2);", "Shape", "Scaled", true)]
   [InlineData("public static object Run(dynamic d) => d.Scaled(2, 1);", "Shape", "Scaled", true)]
   [InlineData("public static object Run(dynamic d) => d.Scaled();", "Shape", "Scaled", false)]
   [InlineData("public static object Run(dynamic d) => d.Scaled(1, 2, 3);", "Shape", "Scaled", false)]
   [InlineData("public static object Run(dynamic d) => d.Joined();", "Shape", "Joined", true)]
   [InlineData("public static object Run(dynamic d) => d.Joined(\"a\", \"b\", \"c\");", "Shape", "Joined", true)]
   [InlineData("public static object Run(dynamic d) => d.Converted<int>();", "Shape", "Converted", true)]
   [InlineData("public static object Run(dynamic d) => d.Converted<int, int>();", "Shape", "Converted", false)]
   [InlineData("public static object Run(dynamic d) => d.Sides;", "Shape", "Sides", true)]
   [InlineData("public static void Run(dynamic d) => d.Count = 1;", "Shape", "Count", true)]
   [InlineData("public static void Run(dynamic d) => d.Changed();", "Shape", "Changed", true)]
   [InlineData("public static void Run(dynamic d, Action handler) => d.Moved += handler;", "Shape", "Moved", true)]
   [InlineData("public static object Run(dynamic d) => d[0];", "Shape", "this[]", true)]
   [InlineData("public static object Run(dynamic d) => d[0, 1];", "Shape", "this[]", false)]
   [InlineData("public static object Run(dynamic d) => d.Make();", "Shape", "Make", false)]
   [InlineData("public static object Run(dynamic d) => d.Outline();", "ShapeExtensions", "Outline", false)]
   [InlineData("public static object Run(dynamic d) => d.Equals(1);", "Shape", "Compared", true)]
   [InlineData("public static void Run(dynamic d) { using (d) { } }", "Shape", "Dispose", true)]
   [InlineData("public static void Run(dynamic d) { using dynamic resource = d; }", "Shape", "Dispose", true)]
   [InlineData("public static async Task Run(dynamic d) { await using (d) { } }", "Shape", "DisposeAsync", true)]
   [InlineData("public static void Run(dynamic d) { using (d) { } }", "Lease", "Released", true)]
   [InlineData("public static void Run(dynamic d) { foreach (var item in d) { } }", "Bag", "Enumerate", true)]
   [InlineData("public static async Task Run(dynamic d) => await d;", "Awaitable", "GetAwaiter", true)]
   [InlineData("public static async Task Run(dynamic d) => await d;", "Awaiter", "IsCompleted", true)]
   [InlineData("public static async Task Run(dynamic d) => await d;", "Awaiter", "GetResult", true)]
   [InlineData("public static async Task Run(dynamic d) => await d;", "Awaiter", "OnCompleted", true)]
   [InlineData("public static object Run(object o) => o.ToString();", "Shape", "Area", false)]
   public async Task IsUsed_MemberUsedOnDynamicValue_CountsWhenNameAndArgumentsMatch(
      string run, string typeName, string memberName, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(DynamicUses.Replace("{{run}}", run), typeName, memberName);

      Assert.Equal(expected, used);
   }

   /// <summary>
   /// A source copy of System.IAsyncDisposable, as a polyfill declares it, is the interface that the compilation's
   /// await using converts to, and Polyfilled implements it. Deferred implements an interface of another name.
   /// </summary>
   [Theory]
   [InlineData("await using (d) { }", "Polyfilled", true)]
   [InlineData("await using (d) { }", "Deferred", false)]
   [InlineData("await Task.Yield();", "Polyfilled", false)]
   public async Task IsUsed_DisposeAsyncOfASourceAsyncDisposable_CountsForADynamicAwaitUsing(string run, string typeName, bool expected)
   {
      const string Source = """
         using System.Threading.Tasks;

         namespace System
         {
            public interface IAsyncDisposable
            {
               ValueTask DisposeAsync();
            }
         }

         public interface IDeferredDisposable
         {
            ValueTask DisposeAsync();
         }

         internal sealed class Polyfilled : System.IAsyncDisposable
         {
            public ValueTask DisposeAsync() => Freed();
            private ValueTask Freed() => default;
         }

         internal sealed class Deferred : IDeferredDisposable
         {
            public ValueTask DisposeAsync() => Freed();
            private ValueTask Freed() => default;
         }

         public static class Live
         {
            public static async Task Run(dynamic d) { {{run}} }
         }
         """;

      var used = await UsageAnalysisSource.IsUsedAsync(Source.Replace("{{run}}", run), typeName, "Freed");

      Assert.Equal(expected, used);
   }

   /// <summary>
   /// A source copy of INotifyCompletion, as a polyfill declares it, is the interface that the compilation's await
   /// calls OnCompleted through, and PolyfilledAwaiter implements it. OtherAwaiter implements an interface of another
   /// name.
   /// </summary>
   [Theory]
   [InlineData("async Task Run(dynamic d) => await d;", "PolyfilledAwaiter", true)]
   [InlineData("async Task Run(dynamic d) => await d;", "OtherAwaiter", false)]
   [InlineData("object Run(dynamic d) => d;", "PolyfilledAwaiter", false)]
   public async Task IsUsed_OnCompletedOfASourceNotifyCompletion_CountsForADynamicAwait(string run, string typeName, bool expected)
   {
      const string Source = """
         using System;
         using System.Threading.Tasks;

         namespace System.Runtime.CompilerServices
         {
            public interface INotifyCompletion
            {
               void OnCompleted(Action continuation);
            }
         }

         public interface IOtherCompletion
         {
            void OnCompleted(Action continuation);
         }

         internal sealed class PolyfilledAwaiter : System.Runtime.CompilerServices.INotifyCompletion
         {
            public void OnCompleted(Action continuation) => Scheduled();
            private void Scheduled() { }
         }

         internal sealed class OtherAwaiter : IOtherCompletion
         {
            public void OnCompleted(Action continuation) => Scheduled();
            private void Scheduled() { }
         }

         public static class Live
         {
            public static {{run}}
         }
         """;

      var used = await UsageAnalysisSource.IsUsedAsync(Source.Replace("{{run}}", run), typeName, "Scheduled");

      Assert.Equal(expected, used);
   }

   /// <summary>
   /// Live calls Area and reads Sides on a dynamic value, and nothing names the internal types.
   /// </summary>
   [Fact]
   public async Task FindUnused_UsesOnDynamicValue_ReportsOnlyMembersThatNoUseMatches()
   {
      var unused = await UsageAnalysisSource.FindUnusedAsync(
         DynamicUses.Replace("{{run}}", "public static object Run(dynamic d) => d.Area() + d.Sides;"),
         "Shape",
         "ShapeExtensions",
         "Lease",
         "Bag",
         "Awaitable",
         "Awaiter");

      Assert.Equivalent(
         new[]
         {
            "Shape",
            "Shape.Scaled",
            "Shape.Joined",
            "Shape.Converted",
            "Shape.Count",
            "Shape.Changed",
            "Shape.Moved",
            "Shape.this[]",
            "Shape.Dispose",
            "Shape.DisposeAsync",
            "Shape.Make",
            "Shape.Compared",
            "ShapeExtensions",
            "ShapeExtensions.Outline",
            "Lease",
            "Lease.System.IDisposable.Dispose",
            "Lease.Released",
            "Bag",
            "Bag.GetEnumerator",
            "Bag.Enumerate",
            "Awaitable",
            "Awaitable.GetAwaiter",
            "Awaiter",
            "Awaiter.IsCompleted",
            "Awaiter.GetResult",
            "Awaiter.OnCompleted",
         },
         unused,
         strict: true);
   }
}
