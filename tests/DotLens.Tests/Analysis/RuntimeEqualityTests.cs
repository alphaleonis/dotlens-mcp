using System.Collections;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers which runtime calls on values of type object run the Equals or GetHashCode of the value, which
/// UsageAnalysis.NoValueComparers and UsageAnalysis.FindHeldValueComparer rely on.
/// </summary>
public class RuntimeEqualityTests
{
   private static readonly Dictionary<string, Func<object, object, object>> Calls = new()
   {
      ["a.Equals(b)"] = (a, b) => a.Equals(b),
      ["a.GetHashCode()"] = (a, _) => a.GetHashCode(),
      ["object.Equals(a, b)"] = (a, b) => Equals(a, b),
      ["EqualityComparer<object>.Default.Equals(a, b)"] = (a, b) => EqualityComparer<object>.Default.Equals(a, b),
      ["Dictionary<object, int> key"] = (a, _) => new Dictionary<object, int> { [a] = 1 },
      ["HashSet<object>.Add"] = (a, _) => new HashSet<object> { a },
      ["List<object>.Contains"] = (a, b) => new List<object> { a }.Contains(b),
      ["List<object>.IndexOf"] = (a, b) => new List<object> { a }.IndexOf(b),
      ["Array.IndexOf"] = (a, b) => Array.IndexOf([a], b),
      ["Hashtable key"] = (a, _) => new Hashtable { [a] = 1 },
      ["ValueTuple<object>.Equals"] = (a, b) => ValueTuple.Create(a).Equals(ValueTuple.Create(b)),
      ["KeyValuePair<object, int>.Equals"] = (a, b) => new KeyValuePair<object, int>(a, 1).Equals(new KeyValuePair<object, int>(b, 1)),
      ["anonymous type Equals"] = (a, b) => new { Value = a }.Equals(new { Value = b }),
      ["Tuple<object>.Equals"] = (a, b) => Tuple.Create(a).Equals(Tuple.Create(b)),
      ["open T.Equals"] = (a, b) => Same(a, b),
      ["struct-constrained T.Equals"] = (a, b) => SameValues(ValueTuple.Create(a), ValueTuple.Create(b)),
      ["record with an object member"] = (a, b) => new ObjectHolder(a) == new ObjectHolder(b),
      ["struct with an object field"] = (a, b) => new ObjectFieldHolder(a).Equals(new ObjectFieldHolder(b)),
      ["object.ReferenceEquals(a, b)"] = (a, b) => ReferenceEquals(a, b),
      ["Console.Write"] = (a, _) => Written(() => Console.Write(a)),
      ["Console.WriteLine"] = (a, _) => Written(() => Console.WriteLine(a)),
      ["string.Format"] = (a, b) => string.Format("{0}{1}", a, b),
      ["string.Concat"] = (a, b) => string.Concat(a, b),
      ["string.Join"] = (a, b) => string.Join(",", a, b),
      ["string.Join<object>"] = (a, b) => string.Join(",", new List<object> { a, b }),
      ["StringBuilder.Append"] = (a, b) => new StringBuilder().Append(a).Append(b),
      ["StringBuilder.AppendFormat"] = (a, b) => new StringBuilder().AppendFormat("{0}{1}", a, b),
      ["StringBuilder.AppendJoin"] = (a, b) => new StringBuilder().AppendJoin(",", a, b),
      ["StringBuilder.AppendInterpolatedStringHandler.AppendFormatted"] = (a, b) => new StringBuilder().Append($"{a}{b}"),
      ["DefaultInterpolatedStringHandler.AppendFormatted"] = (a, b) => string.Create(null, $"{a}{b}"),
      ["a == b"] = (a, b) => a == b,
      ["tuple =="] = (a, b) => (a, 1) == (b, 1),
      ["object[].Equals"] = (a, b) => new[] { a }.Equals(new[] { b }),
      ["List<object>.Equals"] = (a, b) => new List<object> { a }.Equals(new List<object> { b }),
      ["ValueTask<object>.Equals"] = (a, b) => new ValueTask<object>(a).Equals(new ValueTask<object>(b)),
      ["ValueTask<object>.GetHashCode"] = (a, _) => new ValueTask<object>(a).GetHashCode(),
      ["Memory<object>.Equals"] = (a, b) => new Memory<object>([a]).Equals(new Memory<object>([b])),
      ["ReadOnlyMemory<object>.Equals"] = (a, b) => new ReadOnlyMemory<object>([a]).Equals(new ReadOnlyMemory<object>([b])),
      ["ImmutableArray<object>.Equals"] = (a, b) => ImmutableArray.Create(a).Equals(ImmutableArray.Create(b)),
      ["class that inherits object.Equals"] = (a, b) => new Holder<object>(a).Equals(new Holder<object>(b)),
      ["ArraySegment<object>.Equals"] = (a, b) => new ArraySegment<object>([a]).Equals(new ArraySegment<object>([b])),
      ["Nullable<ValueTuple<object>>.Equals"] = (a, b) => ((ValueTuple<object>?)ValueTuple.Create(a)).Equals(ValueTuple.Create(b)),
      ["delegate Equals"] = (a, b) => new Func<string?>(a.ToString).Equals(new Func<string?>(b.ToString)),
      ["delegate GetHashCode"] = (a, _) => new Func<string?>(a.ToString).GetHashCode(),
      ["ValueTuple<object> as ValueType Equals"] = (a, b) => ((ValueType)ValueTuple.Create(a)).Equals(ValueTuple.Create(b)),
      ["ValueTuple<object> as IComparable GetHashCode"] = (a, _) => ((IComparable)ValueTuple.Create(a)).GetHashCode(),
      ["ValueTuple<object> as ITuple Equals"] = (a, b) => ((ITuple)ValueTuple.Create(a)).Equals(ValueTuple.Create(b)),
      ["ValueTuple<object> as IStructuralComparable Equals"] = (a, b) => ((IStructuralComparable)ValueTuple.Create(a)).Equals(ValueTuple.Create(b)),
      ["Tuple<object> as IStructuralEquatable GetHashCode"] = (a, _) => ((IStructuralEquatable)Tuple.Create(a)).GetHashCode(),
      ["Tuple<object> as IComparable Equals"] = (a, b) => ((IComparable)Tuple.Create(a)).Equals(Tuple.Create(b)),
      ["KeyValuePair<object, int> as ValueType GetHashCode"] = (a, _) => ((ValueType)new KeyValuePair<object, int>(a, 1)).GetHashCode(),
      ["ValueTask<object> as ValueType GetHashCode"] = (a, _) => ((ValueType)new ValueTask<object>(a)).GetHashCode(),
      ["IStructuralEquatable.Equals with a library comparer"] = (a, b) => ((IStructuralEquatable)ValueTuple.Create(a)).Equals(ValueTuple.Create(b), EqualityComparer<object>.Default),
      ["IStructuralEquatable.GetHashCode with a library comparer"] = (a, _) => ((IStructuralEquatable)ValueTuple.Create(a)).GetHashCode(EqualityComparer<object>.Default),
      ["object[] as IStructuralEquatable.GetHashCode"] = (a, _) => ((IStructuralEquatable)new[] { a }).GetHashCode(EqualityComparer<object>.Default),
   };

   public static TheoryData<string, bool> Cases => new()
   {
      { "a.Equals(b)", true },
      { "a.GetHashCode()", true },
      { "object.Equals(a, b)", true },
      { "EqualityComparer<object>.Default.Equals(a, b)", true },
      { "Dictionary<object, int> key", true },
      { "HashSet<object>.Add", true },
      { "List<object>.Contains", true },
      { "List<object>.IndexOf", true },
      { "Array.IndexOf", true },
      { "Hashtable key", true },
      { "ValueTuple<object>.Equals", true },
      { "KeyValuePair<object, int>.Equals", true },
      { "anonymous type Equals", true },
      { "Tuple<object>.Equals", true },
      { "open T.Equals", true },
      { "struct-constrained T.Equals", true },
      { "record with an object member", true },
      { "struct with an object field", true },
      { "object.ReferenceEquals(a, b)", false },
      { "Console.Write", false },
      { "Console.WriteLine", false },
      { "string.Format", false },
      { "string.Concat", false },
      { "string.Join", false },
      { "string.Join<object>", false },
      { "StringBuilder.Append", false },
      { "StringBuilder.AppendFormat", false },
      { "StringBuilder.AppendJoin", false },
      { "StringBuilder.AppendInterpolatedStringHandler.AppendFormatted", false },
      { "DefaultInterpolatedStringHandler.AppendFormatted", false },
      { "a == b", false },
      { "tuple ==", false },
      { "object[].Equals", false },
      { "List<object>.Equals", false },
      { "ValueTask<object>.Equals", true },
      { "ValueTask<object>.GetHashCode", true },
      { "Memory<object>.Equals", false },
      { "ReadOnlyMemory<object>.Equals", false },
      { "ImmutableArray<object>.Equals", false },
      { "class that inherits object.Equals", false },
      { "ArraySegment<object>.Equals", false },
      { "Nullable<ValueTuple<object>>.Equals", true },
      { "delegate Equals", false },
      { "delegate GetHashCode", false },
      { "ValueTuple<object> as ValueType Equals", true },
      { "ValueTuple<object> as IComparable GetHashCode", true },
      { "ValueTuple<object> as ITuple Equals", true },
      { "ValueTuple<object> as IStructuralComparable Equals", true },
      { "Tuple<object> as IStructuralEquatable GetHashCode", true },
      { "Tuple<object> as IComparable Equals", true },
      { "KeyValuePair<object, int> as ValueType GetHashCode", true },
      { "ValueTask<object> as ValueType GetHashCode", true },
      { "IStructuralEquatable.Equals with a library comparer", true },
      { "IStructuralEquatable.GetHashCode with a library comparer", true },
      { "object[] as IStructuralEquatable.GetHashCode", true },
   };

   [Theory]
   [MemberData(nameof(Cases))]
   public void Call_OnObjectValues_RunsTheirEqualityAsExpected(string call, bool runs)
   {
      var first = new EqualityProbe();
      var second = new EqualityProbe();

      var result = Calls[call](first, second);

      Assert.NotNull(result);
      Assert.Equal(runs, first.Calls + second.Calls > 0);
   }

   /// <summary>
   /// A tuple's CompareTo compares the values it holds through their IComparable, so it runs no Equals or GetHashCode.
   /// </summary>
   [Fact]
   public void TupleCompareTo_OnComparableValues_RunsNoEquality()
   {
      var first = new ComparableEqualityProbe();
      var second = new ComparableEqualityProbe();

      var compared = ((IComparable)ValueTuple.Create(first)).CompareTo(ValueTuple.Create(second));
      var structural = ((IStructuralComparable)Tuple.Create(first)).CompareTo(Tuple.Create(second), Comparer<object>.Default);

      Assert.Equal((0, 0, 0), (compared, structural, first.Calls + second.Calls));
   }

   // Console is global, so the write goes to a writer that only this call uses.
   private static string Written(Action write)
   {
      lock (ConsoleLock)
      {
         var original = Console.Out;
         using var writer = new StringWriter();
         Console.SetOut(writer);
         try
         {
            write();
         }
         finally
         {
            Console.SetOut(original);
         }

         return writer.ToString();
      }
   }

   private static readonly Lock ConsoleLock = new();

   private static bool Same<T>(T first, T second) => first is not null && first.Equals(second);

   private static bool SameValues<T>(T first, T second)
      where T : struct => first.Equals(second);
}

internal sealed record ObjectHolder(object Value);

internal sealed class Holder<T>(T value)
{
   public T Value { get; } = value;
}

internal readonly struct ObjectFieldHolder(object value)
{
   private readonly object _value = value;
}

internal sealed class ComparableEqualityProbe : IComparable
{
   public int Calls { get; private set; }

   public int CompareTo(object? obj) => 0;

   public override bool Equals(object? obj)
   {
      Calls++;
      return ReferenceEquals(this, obj);
   }

   public override int GetHashCode()
   {
      Calls++;
      return 1;
   }
}

internal sealed class EqualityProbe
{
   public int Calls { get; private set; }

   public override bool Equals(object? obj)
   {
      Calls++;
      return ReferenceEquals(this, obj);
   }

   public override int GetHashCode()
   {
      Calls++;
      return 1;
   }
}
