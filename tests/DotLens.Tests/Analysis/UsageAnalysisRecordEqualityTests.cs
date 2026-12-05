using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers which comparisons and hashes of a value make find_unused_code count the fields that a record's generated
/// equality, or ValueType.Equals of a struct, reads, by the static type of the compared value.
/// </summary>
public class UsageAnalysisRecordEqualityTests
{
   // Nothing creates the internal record and struct, as when reflection creates them, so only a comparison of a value
   // can read their fields. The generated ToString skips a private field, so no format reads _code. Live.Run is public,
   // so it runs.
   private const string Compared = """
      using System;
      using System.Collections;
      using System.Collections.Generic;
      using System.Text;
      using System.Threading.Tasks;

      public record BaseKey(string Label);
      public interface IKey { }
      public interface IUnrelated { }

      internal sealed record DeadKey(string Text) : BaseKey("dead"), IKey
      {
         private readonly int _code = 1;
      }

      internal struct DeadStruct : IKey
      {
         private int _code;
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run compares or hashes one value. See UsageAnalysis.GetEqualityReferrersAsync.
   /// </summary>
   [Theory]
   [InlineData("public static bool Run(object a, object b) => a.Equals(b);", true, true)]
   [InlineData("public static int Run(object o) => o.GetHashCode();", true, true)]
   [InlineData("public static Func<int> Run(object o) => o.GetHashCode;", true, true)]
   [InlineData("public static dynamic Run(dynamic d) => d.GetHashCode();", true, true)]
   [InlineData("public static bool Run(object a, object b) => Equals(a, b);", true, true)]
   [InlineData("public static bool Run(object a, object b) => EqualityComparer<object>.Default.Equals(a, b);", true, true)]
   [InlineData("public static void Run(Dictionary<object, int> map, object o) => map[o] = 1;", true, true)]
   [InlineData("public static bool Run(HashSet<object> set, object o) => set.Add(o);", true, true)]
   [InlineData("public static bool Run(List<object> list, object o) => list.Contains(o);", true, true)]
   [InlineData("public static int Run(List<object> list, object o) => list.IndexOf(o);", true, true)]
   [InlineData("public static int Run(object[] values, object o) => Array.IndexOf(values, o);", true, true)]
   [InlineData("public static bool Run(Hashtable table, object o) => table.ContainsKey(o);", true, true)]
   [InlineData("public static bool Run(ValueTuple<object> a, ValueTuple<object> b) => a.Equals(b);", true, true)]
   [InlineData("public static bool Run(KeyValuePair<object, int> a, KeyValuePair<object, int> b) => a.Equals(b);", true, true)]
   [InlineData("public static bool Run(object a, object b) => new { Value = a }.Equals(new { Value = b });", true, true)]
   [InlineData("public static bool Run(Tuple<object> a, Tuple<object> b) => a.Equals(b);", true, true)]
   [InlineData("public static bool Run(object[] a, object[] b) => a.Equals(b);", false, false)]
   [InlineData("public static int Run(object[] a) => a.GetHashCode();", false, false)]
   [InlineData("public static bool Run(List<object> a, List<object> b) => a.Equals(b);", false, false)]
   [InlineData("public static int Run(Func<object> f) => f.GetHashCode();", false, false)]
   [InlineData("public static bool Run(ArraySegment<object> a, ArraySegment<object> b) => a.Equals(b);", false, false)]
   [InlineData("public static bool Run(ValueTuple<object>? a, ValueTuple<object>? b) => a.Equals(b);", true, true)]
   [InlineData("public static bool Run(ValueTask<object> a, ValueTask<object> b) => a.Equals(b);", true, true)]
   [InlineData("public static int Run(ValueTask<object> a) => a.GetHashCode();", true, true)]
   [InlineData("public static bool Run(Memory<object> a, Memory<object> b) => a.Equals(b);", false, false)]
   [InlineData("public static bool Run(ReadOnlyMemory<object> a, ReadOnlyMemory<object> b) => a.Equals(b);", false, false)]
   [InlineData("public static bool Run(System.Collections.Immutable.ImmutableArray<object> a, System.Collections.Immutable.ImmutableArray<object> b) => a.Equals(b);", false, false)]
   [InlineData("public static bool Run() => Find() is { } box && box.Equals(Find()); private static Box<object>? Find() => null; private sealed class Box<T> : Tuple<T> { public Box(T item) : base(item) { } }", true, true)]
   [InlineData("public static bool Run() => Find() is { } box && box.Equals(Find()); private static Box<object>? Find() => null; private sealed class Box<T>() : Tuple<int>(0) { public T? Item { get; set; } }", false, false)]
   [InlineData("public static bool Run(Box<object> a, Box<object> b) => a.Equals(b); public sealed class Box<T>() : Tuple<int>(0) { public T? Item { get; set; } }", false, false)]
   [InlineData("public static bool Run(Outer<object>.Kind a, Outer<object>.Kind b) => a.Equals(b); public sealed class Outer<T> { public enum Kind { A } }", false, false)]
   [InlineData("public static int Run(Outer<object>.Kind a) => a.GetHashCode(); public sealed class Outer<T> { public enum Kind { A } }", false, false)]
   [InlineData("public static bool Run(Outer<object>.Inner a, Outer<object>.Inner b) => a.Equals(b); public sealed class Outer<T> { public sealed class Inner() : Tuple<int>(0); }", false, false)]
   [InlineData("public static bool Run(Outer<object>.Pair a, Outer<object>.Pair b) => a.Equals(b); public sealed class Outer<T> { public struct Pair { public T Item; } }", true, true)]
   [InlineData("public static bool Run(Only<object> a, Only<object> b) => a.Equals(b); public sealed class Only<T> { public T? Item { get; set; } public static bool operator ==(Only<T>? x, Only<T>? y) => true; public static bool operator !=(Only<T>? x, Only<T>? y) => false; }", false, false)]
   [InlineData("public static bool Run(Equatable<object> a, object b) => a.Equals(b); public struct Equatable<T> : IEquatable<Equatable<T>> { public T Item; public bool Equals(Equatable<T> other) => true; }", true, true)]
   [InlineData("public static bool Run(Equatable<object> a, Equatable<object> b) => a.Equals(b); public struct Equatable<T> : IEquatable<Equatable<T>> { public T Item; public bool Equals(Equatable<T> other) => true; }", true, true)]
   [InlineData("public static bool Run(Shown<object> a, Shown<object> b) => a.Equals(b); public sealed class Shown<T> { public T? Item { get; set; } public override bool Equals(object? obj) => obj is Shown<T>; public override int GetHashCode() => 0; }", false, false)]
   [InlineData("public static bool Run(IEnumerable<object> a, IEnumerable<object> b) => a.Equals(b);", true, true)]
   [InlineData("public static bool Run(Pair<object> a, Pair<object> b) => a.Equals(b); public sealed record Pair<T>(T Item);", true, true)]
   [InlineData("public static bool Run(Cell<object> a, Cell<object> b) => a.Equals(b); public sealed class Cell<T> { public T? Item { get; set; } }", false, false)]
   [InlineData("public static bool Run(List<object>.Enumerator a, List<object>.Enumerator b) => a.Equals(b);", true, true)]
   [InlineData("public static bool Run(string a, object[] b) => a.Equals(b);", false, false)]
   [InlineData("public static bool Run(string a, object b) => a.Equals(b);", true, true)]
   [InlineData("public static bool Run<T>(T a, T b) => a is not null && a.Equals(b);", true, true)]
   [InlineData("public static bool Run<T>(T a, T b) where T : struct => a.Equals(b);", true, true)]
   [InlineData("public static bool Run<T>(T a, T b) where T : unmanaged => a.Equals(b);", false, true)]
   [InlineData("public static bool Run(object a, object b) => Same(a, b); private static bool Same<T>(T x, T y) => x is not null && x.Equals(y);", true, true)]
   [InlineData("public static bool Run(string a, string b) => Same(a, b); private static bool Same<T>(T x, T y) => x is not null && x.Equals(y);", false, false)]
   [InlineData("public static bool Run(object a, object b) => new Matcher<object>().Same(a, b); private sealed class Matcher<T> { public bool Same(T x, T y) => x is not null && x.Equals(y); }", true, true)]
   [InlineData("public static bool Run(string a, string b) => new Matcher<string>().Same(a, b); private sealed class Matcher<T> { public bool Same(T x, T y) => x is not null && x.Equals(y); }", false, false)]
   [InlineData("public static bool Run(string a, string b) => new Matcher<string>().Same(a, b); private sealed class Matcher<T> where T : IEquatable<T> { public bool Same(T x, T y) => x.Equals(y); }", false, false)]
   [InlineData("public static bool Run(ValueType a, ValueType b) => a.Equals(b);", true, true)]
   [InlineData("public static bool Run(IComparable a, IComparable b) => a.Equals(b);", true, true)]
   [InlineData("public static int Run(System.Runtime.CompilerServices.ITuple t) => t.GetHashCode();", true, true)]
   [InlineData("public static bool Run(IStructuralEquatable a, IStructuralEquatable b) => a.Equals(b);", true, true)]
   [InlineData("public static int Run(IStructuralComparable a) => a.GetHashCode();", true, true)]
   [InlineData("public static bool Run<T>(T a, T b) where T : IComparable => a.Equals(b);", true, true)]
   [InlineData("public static bool Run<T>(T a, T b) where T : struct, IComparable => a.Equals(b);", true, true)]
   [InlineData("public static bool Run<T>(T a, T b) where T : IEquatable<T> => a.Equals(b);", true, true)]
   [InlineData("public static bool Run<T>(T a, T b) where T : struct, IComparable<T> => a.Equals(b);", true, true)]
   [InlineData("public static bool Run<T>(T a, T b) where T : unmanaged, IComparable<T> => a.Equals(b);", false, true)]
   [InlineData("public static bool Run<T>(T a, T b) where T : class, IComparable<T> => a.Equals(b);", false, false)]
   [InlineData("public static bool Run<T>(T a, T b) where T : IParsable<T> => a.Equals(b);", false, false)]
   [InlineData("public static bool Run<T>(T a, T b) where T : unmanaged, IComparable => a.Equals(b);", false, true)]
   [InlineData("public static bool Run<T>(T a, T b) where T : unmanaged, System.Runtime.CompilerServices.ITuple => a.Equals(b);", false, true)]
   [InlineData("public static int Run(IStructuralEquatable a, IEqualityComparer c) => a.GetHashCode(c);", true, true)]
   [InlineData("public static bool Run(IStructuralEquatable a, IEqualityComparer c) => a.Equals(null, c);", true, true)]
   [InlineData("public static int Run(object[] a, IEqualityComparer c) => ((IStructuralEquatable)a).GetHashCode(c);", true, true)]
   [InlineData("public static int Run(int[] a, IEqualityComparer c) => ((IStructuralEquatable)a).GetHashCode(c);", false, false)]
   [InlineData("public static int Run(IStructuralComparable a, IComparer c) => a.CompareTo(null, c);", false, false)]
   [InlineData("public static bool Run(BaseKey a, BaseKey b) => a.Equals(b);", true, false)]
   [InlineData("public static bool Run(IKey a, IKey b) => a.Equals(b);", true, true)]
   [InlineData("public static bool Run(IUnrelated a, IUnrelated b) => a.Equals(b);", false, false)]
   [InlineData("public static bool Run(IEquatable<int> a, int b) => a.Equals(b);", false, false)]
   [InlineData("public static bool Run(string a, string b) => a.Equals(b);", false, false)]
   [InlineData("public static bool Run(object a, object b) => ReferenceEquals(a, b);", false, false)]
   [InlineData("public static Func<object, object, bool> Run() => ReferenceEquals;", false, false)]
   [InlineData("public static void Run(object o) => Console.WriteLine(o);", false, false)]
   [InlineData("public static void Run(object o) => Console.Write(o);", false, false)]
   [InlineData("public static Action<object> Run() => Console.WriteLine;", false, false)]
   [InlineData("public static string Run(object o) => string.Format(\"{0}\", o);", false, false)]
   [InlineData("public static string Run(object a, object b) => string.Concat(a, b);", false, false)]
   [InlineData("public static string Run(object a, object b) => string.Join(\",\", a, b);", false, false)]
   [InlineData("public static string Run(List<object> values) => string.Join(\",\", values);", false, false)]
   [InlineData("public static StringBuilder Run(StringBuilder b, object o) => b.Append(o);", false, false)]
   [InlineData("public static StringBuilder Run(StringBuilder b, object o) => b.AppendFormat(\"{0}\", o);", false, false)]
   [InlineData("public static StringBuilder Run(StringBuilder b, object a, object c) => b.AppendJoin(\",\", a, c);", false, false)]
   [InlineData("public static StringBuilder Run(StringBuilder b, object o) => b.Append($\"{o}\");", false, false)]
   [InlineData("public static string Run(object o) => string.Create(null, $\"{o}\");", false, false)]
   [InlineData("public static void Run(object o) => Console.Out.WriteLine(o);", true, true)]
   [InlineData("public static int Run(object o) { ReadOnlySpan<object> span = [o]; return 0; }", false, false)]
   [InlineData("public static object Run(object o) { HashSet<object> set = [o]; return set; }", true, true)]
   [InlineData("public static bool Run(object a, object b) => string.Equals(a, b);", true, true)]
   [InlineData("public static bool Run(object a, object b) => a == b;", false, false)]
   [InlineData("public static bool Run((object, int) a, (object, int) b) => a == b;", false, false)]
   [InlineData("public static string? Run(object o) => o.ToString();", false, false)]
   [InlineData("public static int Run(object o) => Keep(o); private static int Keep(object o) => 0;", false, false)]
   [InlineData("public static void Run(List<object> values, object o) => values.Add(o);", false, false)]
   [InlineData("public static int Run(Dictionary<string, int> map) => map[\"k\"];", false, false)]
   public async Task IsUsed_EquatedFieldOfValueComparedThroughStaticType_CountsWhereTheTypeCanHoldTheValue(string run, bool record, bool @struct)
   {
      var source = Compared.Replace("{{run}}", run);

      var recordRead = await UsageAnalysisSource.IsUsedAsync(source, "DeadKey", "_code");
      var structRead = await UsageAnalysisSource.IsUsedAsync(source, "DeadStruct", "_code");

      Assert.Equal((record, @struct), (recordRead, structRead));
   }

   // Only HeldStruct implements IFormattable, and no library holder does, so only a comparison that reaches an
   // IFormattable value reads its field.
   private const string Held = """
      using System;
      using System.Collections.Generic;
      using System.Threading.Tasks;

      public interface IKey { }

      internal struct HeldStruct : IFormattable
      {
         private int _code;

         public string ToString(string? format, IFormatProvider? provider) => "";
      }

      internal struct LooseStruct
      {
         private int _code;
      }

      internal sealed record Holder(IFormattable Payload);

      internal sealed record KeyedHolder(IFormattable Payload) : IKey;

      internal sealed record GenericHolder<T>(T Payload);

      internal sealed record TupleHolder(ValueTuple<IFormattable> Payload);

      internal sealed record TaskHolder(ValueTask<IFormattable> Payload);

      internal sealed record ListHolder(List<IFormattable>? Payload);

      internal sealed record ArrayHolder(IFormattable[]? Payload);

      internal struct StructHolder
      {
         public IFormattable Payload;
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run compares a record or struct whose member holds an IFormattable value, so the equality of the holder
   /// compares the held value. See UsageAnalysis.GetEqualityReferrersAsync.
   /// </summary>
   [Theory]
   [InlineData("public static bool Run(IFormattable a, IFormattable b) => new Holder(a) == new Holder(b);", true)]
   [InlineData("public static bool Run(IFormattable a) => new HashSet<StructHolder> { new() { Payload = a } }.Count > 0;", true)]
   [InlineData("public static bool Run(IKey a, IKey b) => a.Equals(b);", true)]
   [InlineData("public static bool Run(IFormattable a, IFormattable b) => new GenericHolder<IFormattable>(a) == new GenericHolder<IFormattable>(b);", true)]
   [InlineData("public static bool Run(IFormattable a, IFormattable b) => a.Equals(b);", true)]
   [InlineData("public static bool Run() => new TupleHolder(default) == new TupleHolder(default);", true)]
   [InlineData("public static bool Run() => new TaskHolder(default) == new TaskHolder(default);", true)]
   [InlineData("public static bool Run() => new ListHolder(null) == new ListHolder(null);", false)]
   [InlineData("public static bool Run() => new ArrayHolder(null) == new ArrayHolder(null);", false)]
   [InlineData("public static bool Run(IFormattable a) => new Holder(a).Payload is null;", false)]
   [InlineData("public static bool Run(string a, string b) => new GenericHolder<string>(a) == new GenericHolder<string>(b);", false)]
   public async Task IsUsed_FieldOfValueHeldByComparedRecordOrStruct_CountsWhereTheMemberTypeCanHoldTheValue(string run, bool expected)
   {
      var source = Held.Replace("{{run}}", run);

      var held = await UsageAnalysisSource.IsUsedAsync(source, "HeldStruct", "_code");
      var loose = await UsageAnalysisSource.IsUsedAsync(source, "LooseStruct", "_code");

      Assert.Equal((expected, false), (held, loose));
   }

   /// <summary>
   /// Live.Run compares a record whose member has the type of the payload. A ValueTuple of any struct is an IComparable
   /// and compares the struct, see UsageAnalysis.LibraryHolderKeys.
   /// </summary>
   [Theory]
   [InlineData("IComparable", true)]
   [InlineData("System.Runtime.CompilerServices.ITuple", true)]
   [InlineData("IUnrelated", false)]
   public async Task IsUsed_FieldOfStructInLibraryHolderOfComparedMember_CountsWhereAHolderCanBeTheMember(string payload, bool expected)
   {
      var source = $$"""
         using System;

         public interface IUnrelated { }

         internal struct LooseStruct
         {
            private int _code;
         }

         internal sealed record PayloadHolder({{payload}} Payload);

         public static class Live
         {
            public static bool Run({{payload}} a, {{payload}} b) => new PayloadHolder(a) == new PayloadHolder(b);
         }
         """;

      var loose = await UsageAnalysisSource.IsUsedAsync(source, "LooseStruct", "_code");

      Assert.Equal(expected, loose);
   }

   // Nothing creates the internal types, as when reflection creates them. Only DeadRef's own Equals reads Compared, and
   // no code reads Hidden.
   private const string RefStructCompared = """
      using System;
      using System.Collections.Generic;

      public interface IFoo { }

      internal ref struct DeadRef : IFoo, IEquatable<DeadRef>
      {
         public int Compared;
         public int Hidden;
         public bool Equals(DeadRef other) => Compared == other.Compared;
      }

      internal struct DeadStruct : IFoo
      {
         public int Hidden;
      }

      internal record struct DeadRecordStruct(int Hidden) : IFoo;

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run compares or hashes a value that a struct or record struct can be, but a ref struct cannot. See
   /// UsageAnalysis.IsComparedByFields.
   /// </summary>
   [Theory]
   [InlineData("public static bool Run(object a, object b) => a.Equals(b);", "Live.Run(object, object)")]
   [InlineData("public static bool Run(IFoo a, IFoo b) => a.Equals(b);", "Live.Run(IFoo, IFoo)")]
   [InlineData("public static int Run(ValueType v) => v.GetHashCode();", "Live.Run(System.ValueType)")]
   [InlineData("public static int Run<T>(T a) where T : IFoo => a.GetHashCode();", "Live.Run<T>(T)")]
   [InlineData("public static bool Run(List<object> values, object o) => values.Contains(o);", "Live.Run(System.Collections.Generic.List<object>, object)")]
   [InlineData("public static bool Run(dynamic a) => a.Equals(null);", "Live.Run(dynamic)")]
   public async Task GetEqualityReferrers_FieldOfStructComparedThroughAHolderType_ListsTheSiteForAllButARefStruct(string run, string site)
   {
      var source = RefStructCompared.Replace("{{run}}", run);

      var refStruct = await UsageAnalysisSource.GetEqualityReferrersAsync(source, "DeadRef", "Hidden");
      var plainStruct = await UsageAnalysisSource.GetEqualityReferrersAsync(source, "DeadStruct", "Hidden");
      var recordStruct = await UsageAnalysisSource.GetEqualityReferrersAsync(source, "DeadRecordStruct", "Hidden");

      Assert.Empty(refStruct);
      Assert.Equal([site], plainStruct.Distinct());
      Assert.Equal([site], recordStruct.Distinct());
   }

   /// <summary>
   /// Acceptance checks of find_unused_code for the fields of a ref struct. A ref struct cannot be boxed, so
   /// ValueType.Equals never reads its fields, and only its own Equals reads Compared. A call of IEquatable.Equals
   /// counts for that Equals whatever its receiver, as find_callers lists it.
   /// </summary>
   [Theory]
   [InlineData("public static bool Run(object a, object b) => a.Equals(b);", "Hidden", false)]
   [InlineData("public static bool Run(IFoo a, IFoo b) => a.Equals(b);", "Hidden", false)]
   [InlineData("public static int Run(ValueType v) => v.GetHashCode();", "Hidden", false)]
   [InlineData("public static int Run<T>(T a) where T : IFoo => a.GetHashCode();", "Hidden", false)]
   [InlineData("public static bool Run(List<object> values, object o) => values.Contains(o);", "Hidden", false)]
   [InlineData("public static bool Run<T>(T a, T b) where T : IEquatable<T>, allows ref struct => a.Equals(b);", "Compared", true)]
   [InlineData("public static bool Run<T>(T a, T b) where T : IEquatable<T>, allows ref struct => a.Equals(b);", "Hidden", false)]
   [InlineData("public static bool Run<T>(T a, T b) where T : IEquatable<T> => a.Equals(b);", "Compared", true)]
   [InlineData("public static bool Run() => Make().Equals(Make()); private static DeadRef Make() => default;", "Compared", true)]
   [InlineData("public static bool Run() => Make().Equals(Make()); private static DeadRef Make() => default;", "Hidden", false)]
   public async Task IsUsed_FieldOfRefStruct_CountsOnlyWhereItsOwnCodeReadsIt(string run, string memberName, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(RefStructCompared.Replace("{{run}}", run), "DeadRef", memberName);

      Assert.Equal(expected, used);
   }

   /// <summary>
   /// Live.Run compares a value that only a struct holding a HeldKey implements, so the comparison reaches HeldKey only
   /// when that struct can be compared by its fields. See UsageAnalysis.IsComparedByFields.
   /// </summary>
   [Theory]
   [InlineData("internal ref struct Holder : IHolder { public HeldKey Key; }", false)]
   [InlineData("internal struct Holder : IHolder { public HeldKey Key; }", true)]
   public async Task IsUsed_FieldOfRecordHeldByComparedStruct_CountsOnlyWhenTheStructIsNoRefStruct(string holder, bool expected)
   {
      var source = $$"""
         public interface IHolder { }

         internal sealed record HeldKey(string Text)
         {
            private readonly int _code = 1;
         }

         {{holder}}

         public static class Live
         {
            public static bool Run(IHolder a, IHolder b) => a.Equals(b);
         }
         """;

      var used = await UsageAnalysisSource.IsUsedAsync(source, "HeldKey", "_code");

      Assert.Equal(expected, used);
   }

   /// <summary>
   /// Reflection creates the record and the struct, and code keys a dictionary and a set of object with them.
   /// </summary>
   [Fact]
   public async Task FindUnused_ReflectedValuesKeyedAsObject_ReportsNoEquatedMember()
   {
      var unused = await UsageAnalysisSource.FindUnusedAsync(
         """
         using System;
         using System.Collections.Generic;

         internal sealed record ReflectedKey(string Text)
         {
            private readonly int _code = 1;
         }

         internal struct ReflectedStruct
         {
            private int _code;
         }

         public static class Live
         {
            public static int Run()
            {
               var key = Activator.CreateInstance(typeof(ReflectedKey), "a") ?? throw new InvalidOperationException();
               var counts = new Dictionary<object, int> { [key] = 1 };
               var seen = new HashSet<object> { Activator.CreateInstance(typeof(ReflectedStruct)) ?? throw new InvalidOperationException() };
               return counts.Count + seen.Count;
            }
         }
         """,
         "ReflectedKey",
         "ReflectedStruct");

      Assert.Equal([], unused);
   }
}
