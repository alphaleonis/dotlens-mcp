using System.Collections;
using System.Runtime.CompilerServices;
using DotLens.Tools.Analysis;
using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers which ToString implementations of the runtime format the values they hold, and how, which
/// UsageAnalysis.GetToStringReceiverTypes and UsageAnalysis.LibraryHolderKeys rely on.
/// </summary>
public class RuntimeFormattingTests
{
   [Fact]
   public void KeyValuePairToString_FormatsHeldValueThroughTryFormat()
   {
      var pair = new KeyValuePair<string, object>("k", new FormattingProbe());

      Assert.Equal("[k, span]", pair.ToString());
   }

   [Fact]
   public void GeneratedRecordToString_CallsToStringOfEachPrintedValue()
   {
      var holder = new PrintedProbes(new FormattingProbe(), new ValueFormattingProbe(), new KeyValuePair<string, object>("k", new FormattingProbe()));

      Assert.Equal("PrintedProbes { Reference = plain, Value = plain, Held = [k, span] }", holder.ToString());
   }

   private static readonly Dictionary<string, Func<FormattingProbe, object>> Holders = new()
   {
      ["ValueTuple`1"] = probe => ValueTuple.Create(probe),
      ["ValueTuple`8"] = probe => (1, 2, 3, 4, 5, 6, 7, probe),
      ["Tuple`1"] = probe => Tuple.Create(probe),
      ["Tuple`8"] = probe => Tuple.Create(1, 2, 3, 4, 5, 6, 7, probe),
      ["KeyValuePair`2"] = probe => new KeyValuePair<FormattingProbe, int>(probe, 1),
      ["ValueTask`1"] = probe => new ValueTask<FormattingProbe>(probe),
      ["Lazy`1"] = probe => Created(new Lazy<FormattingProbe>(() => probe)),
      ["ValueTuple`1 of KeyValuePair`2"] = probe => ValueTuple.Create(new KeyValuePair<FormattingProbe, int>(probe, 1)),
      ["Tuple`1 of KeyValuePair`2"] = probe => Tuple.Create(new KeyValuePair<FormattingProbe, int>(probe, 1)),
   };

   /// <summary>
   /// Each holder holds a probe whose ToString, IFormattable.ToString and TryFormat each write a different text.
   /// </summary>
   [Theory]
   [InlineData("ValueTuple`1", "(plain)")]
   [InlineData("ValueTuple`8", "(1, 2, 3, 4, 5, 6, 7, plain)")]
   [InlineData("Tuple`1", "(plain)")]
   [InlineData("Tuple`8", "(1, 2, 3, 4, 5, 6, 7, plain)")]
   [InlineData("KeyValuePair`2", "[span, 1]")]
   [InlineData("ValueTask`1", "plain")]
   [InlineData("Lazy`1", "plain")]
   [InlineData("ValueTuple`1 of KeyValuePair`2", "([span, 1])")]
   [InlineData("Tuple`1 of KeyValuePair`2", "([span, 1])")]
   public void LibraryHolderToString_FormatsHeldValue(string holder, string expected)
   {
      var value = Holders[holder](new FormattingProbe());

      Assert.Equal(expected, $"{value}");
   }

   [Fact]
   public void LibraryHolders_AreSeenThroughTheTypesOfLibraryHolderKeys()
   {
      Type[] holders =
      [
         typeof(ValueTuple<>), typeof(ValueTuple<,>), typeof(ValueTuple<,,>), typeof(ValueTuple<,,,>), typeof(ValueTuple<,,,,>),
         typeof(ValueTuple<,,,,,>), typeof(ValueTuple<,,,,,,>), typeof(ValueTuple<,,,,,,,>),
         typeof(Tuple<>), typeof(Tuple<,>), typeof(Tuple<,,>), typeof(Tuple<,,,>), typeof(Tuple<,,,,>), typeof(Tuple<,,,,,>),
         typeof(Tuple<,,,,,,>), typeof(Tuple<,,,,,,,>),
         typeof(KeyValuePair<,>), typeof(ValueTask<>), typeof(Lazy<>),
      ];

      var seenAs = holders
         .SelectMany(holder => holder.GetInterfaces().Where(implemented => implemented.IsPublic).Concat(BaseTypes(holder)))
         .Where(type => !type.ContainsGenericParameters && type != typeof(object))
         .Select(type => $"T:{type.FullName}")
         .ToHashSet();

      Assert.Equivalent(
         new[] { typeof(ValueType), typeof(IComparable), typeof(IStructuralEquatable), typeof(IStructuralComparable), typeof(ITuple) }.Select(type => $"T:{type.FullName}"),
         seenAs,
         strict: true);
      Assert.Equivalent(seenAs, UsageAnalysis.LibraryHolderKeys, strict: true);
   }

   /// <summary>
   /// The holders that implement a generic interface over themselves, such as IEquatable of the holder, satisfy a type
   /// parameter constraint of that interface over the type parameter.
   /// </summary>
   [Fact]
   public void LibraryHolders_ImplementTheInterfacesOfSelfConstrainedHolderInterfaces()
   {
      Type[] holders =
      [
         typeof(ValueTuple<>), typeof(ValueTuple<,>), typeof(ValueTuple<,,>), typeof(ValueTuple<,,,>), typeof(ValueTuple<,,,,>),
         typeof(ValueTuple<,,,,,>), typeof(ValueTuple<,,,,,,>), typeof(ValueTuple<,,,,,,,>),
         typeof(Tuple<>), typeof(Tuple<,>), typeof(Tuple<,,>), typeof(Tuple<,,,>), typeof(Tuple<,,,,>), typeof(Tuple<,,,,,>),
         typeof(Tuple<,,,,,,>), typeof(Tuple<,,,,,,,>),
         typeof(KeyValuePair<,>), typeof(ValueTask<>), typeof(Lazy<>),
      ];

      var selfImplemented = holders
         .SelectMany(holder => holder.GetInterfaces()
            .Where(implemented => implemented.IsPublic && implemented.IsGenericType && implemented.GetGenericArguments().Contains(holder))
            .Select(implemented => (Holder: holder, Interface: $"T:{implemented.GetGenericTypeDefinition().FullName}")))
         .ToList();
      var tupleInterfaces = typeof(ValueTuple<>).GetInterfaces()
         .Where(implemented => implemented.IsPublic)
         .Select(implemented => $"T:{(implemented.IsGenericType ? implemented.GetGenericTypeDefinition() : implemented).FullName}")
         .ToHashSet();

      Assert.Equivalent(new[] { "T:System.IEquatable`1", "T:System.IComparable`1" }, selfImplemented.Select(pair => pair.Interface).ToHashSet(), strict: true);
      Assert.Equivalent(UsageAnalysis.SelfConstrainedHolderInterfaces, selfImplemented.Select(pair => pair.Interface).ToHashSet(), strict: true);
      Assert.All(selfImplemented, pair => Assert.True(pair.Holder.IsValueType));
      Assert.Superset(UsageAnalysis.SelfConstrainedHolderInterfaces.Concat(UsageAnalysis.LibraryHolderKeys.Where(key => key != "T:System.ValueType")).ToHashSet(), tupleInterfaces);
   }

   [Fact]
   public void SelfConstrainedTypeParameter_CanBeATupleThatFormatsHeldValue()
   {
      var held = Formatted(ValueTuple.Create(new FormattingProbe()));
      var unmanaged = FormattedUnmanaged(ValueTuple.Create(new ValueFormattingProbe()));

      Assert.Equal(("(plain)", "(plain)"), (held, unmanaged));
   }

   private static string Formatted<T>(T value)
      where T : IEquatable<T> => $"{value}";

   private static string FormattedUnmanaged<T>(T value)
      where T : unmanaged, IComparable<T> => $"{value}";

   /// <summary>
   /// Boxing a Nullable boxes the value it holds, so no static type sees a Nullable as a holder.
   /// </summary>
   [Fact]
   public void BoxedNullable_IsTheValueItHolds()
   {
      ValueFormattingProbe? held = new ValueFormattingProbe();

      object boxed = held;

      Assert.IsType<ValueFormattingProbe>(boxed);
   }

   private static Lazy<FormattingProbe> Created(Lazy<FormattingProbe> lazy)
   {
      _ = lazy.Value;
      return lazy;
   }

   private static IEnumerable<Type> BaseTypes(Type type)
   {
      for (var current = type.BaseType; current is not null; current = current.BaseType)
         yield return current;
   }

   [Fact]
   public void ArrayToString_FormatsNoElement()
   {
      object[] values = [new FormattingProbe()];

      Assert.Equal("System.Object[]", values.ToString());
   }
}

internal sealed record PrintedProbes(FormattingProbe Reference, ValueFormattingProbe Value, object Held);

internal readonly struct ValueFormattingProbe : ISpanFormattable
{
   public override string ToString() => "plain";

   public string ToString(string? format, IFormatProvider? formatProvider) => "formatted";

   public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
   {
      charsWritten = 0;
      return false;
   }
}

internal sealed class FormattingProbe : ISpanFormattable
{
   public override string ToString() => "plain";

   public string ToString(string? format, IFormatProvider? formatProvider) => "formatted";

   public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
   {
      if (!"span".AsSpan().TryCopyTo(destination))
      {
         charsWritten = 0;
         return false;
      }

      charsWritten = 4;
      return true;
   }
}
