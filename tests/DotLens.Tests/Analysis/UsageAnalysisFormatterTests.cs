using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers which formats of a value make find_unused_code count a hand-written ToString or IFormattable.ToString as
/// called, by the static type of the formatted value.
/// </summary>
public class UsageAnalysisFormatterTests
{
   // Nothing creates the Dead types, as when reflection creates them, so only a format of a value can run their
   // formatters. Live.Run is public, so it runs, while the internal Dead types are no roots.
   private const string Formatters = """
      using System;
      using System.Collections;
      using System.Collections.Generic;
      using System.Text;

      public class HandleBase { }
      public interface IHandle { }
      public interface IUnrelated { }
      public class OtherBase { }
      public record BaseNote(string Text);
      public record HolderNote(HandleBase Held);
      public record HolderBase(string Text);
      public interface IHandle2 { }
      public interface IOverridden { }

      internal sealed record HeldNote(string Text, HandleBase Held) : HolderBase(Text);

      internal abstract class HandleCore
      {
         public override string ToString() => CorePrinted();
         private string CorePrinted() => "core";
      }

      internal sealed class FileHandle : HandleCore, IHandle2 { }

      public interface IFLeaf { }
      public interface IFDeep { }
      public interface IALeaf { }
      public interface ISLeaf { }
      public interface IVLeaf { }

      internal class FCore : IFormattable
      {
         public virtual string ToString(string? format, IFormatProvider? provider) => CoreFormat();
         private string CoreFormat() => "core";
      }

      internal sealed class FLeaf : FCore, IFLeaf
      {
         public override string ToString(string? format, IFormatProvider? provider) => LeafFormat();
         private string LeafFormat() => "leaf";
      }

      internal class FMid : FCore
      {
         public override string ToString(string? format, IFormatProvider? provider) => MidFormat();
         private string MidFormat() => "mid";
      }

      internal class FDeep : FMid, IFDeep
      {
         public sealed override string ToString(string? format, IFormatProvider? provider) => DeepFormat();
         private string DeepFormat() => "deep";
      }

      internal abstract class ACore : IFormattable
      {
         public abstract string ToString(string? format, IFormatProvider? provider);
      }

      internal sealed class ALeaf : ACore, IALeaf
      {
         public override string ToString(string? format, IFormatProvider? provider) => ALeafFormat();
         private string ALeafFormat() => "leaf";
      }

      internal class SCore : ISpanFormattable
      {
         public string ToString(string? format, IFormatProvider? provider) => "core";
         public virtual bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
         {
            charsWritten = 0;
            return SpanCoreFormat();
         }
         private bool SpanCoreFormat() => true;
      }

      internal sealed class SLeaf : SCore, ISLeaf
      {
         public override bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
         {
            charsWritten = 0;
            return SpanLeafFormat();
         }
         private bool SpanLeafFormat() => true;
      }

      internal class VCore
      {
         public override string ToString() => VPrinted();
         private string VPrinted() => "core";
      }

      internal class VMid : VCore
      {
         public new virtual string ToString() => "mid";
      }

      internal sealed class VLeaf : VMid, IVLeaf
      {
         public override string ToString() => VLeafPrinted();
         private string VLeafPrinted() => "leaf";
      }

      internal class FormattableCore : IFormattable
      {
         public string ToString(string? format, IFormatProvider? provider) => CoreFormatted();
         private string CoreFormatted() => "core";
      }

      internal sealed class FileFormattable : FormattableCore, IHandle2 { }

      internal sealed class OwnFormattable : FormattableCore, IFormattable, IOverridden
      {
         string IFormattable.ToString(string? format, IFormatProvider? provider) => "own";
      }

      internal sealed class OwnHandle : HandleCore, IOverridden
      {
         public override string ToString() => "own";
      }

      internal sealed class Dead : HandleBase, IHandle
      {
         public override string ToString() => Printed();
         private string Printed() => "dead";
      }

      internal struct DeadValue : IHandle
      {
         public override string ToString() => PrintedValue();
         private string PrintedValue() => "dead";
      }

      internal sealed record DeadNote(string Text, int At) : BaseNote(Text)
      {
         public override string ToString() => PrintedNote();
         private string PrintedNote() => "dead";
      }

      internal sealed class DeadFormattable : IFormattable
      {
         public string ToString(string? format, IFormatProvider? provider) => Formatted();
         private string Formatted() => "dead";
      }

      public record ObjectHolderNote(object Value);
      public record OuterNote(ObjectHolderNote Inner);
      public record Handle2Note(IHandle2 Held);
      public record ObjectBaseNote(string Label);
      internal sealed record ObjectDerivedNote(object Value) : ObjectBaseNote("derived");

      internal sealed class GenericDead<T> : List<T>
      {
         public override string ToString() => GenericPrinted();
         private string GenericPrinted() => "dead";
      }

      internal sealed class EquatableDead<T> : IEquatable<T>
      {
         public bool Equals(T? other) => false;
         public override string ToString() => EquatablePrinted();
         private string EquatablePrinted() => "dead";
      }

      internal sealed class Registry<TValue> : Dictionary<string, TValue>
      {
         public override string ToString() => RegistryPrinted();
         private string RegistryPrinted() => "dead";
      }

      internal sealed class StringListDead : List<string>
      {
         public override string ToString() => StringListPrinted();
         private string StringListPrinted() => "dead";
      }

      internal sealed class DeadSpanFormattable : ISpanFormattable
      {
         public string ToString(string? format, IFormatProvider? provider) => "dead";
         public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
         {
            charsWritten = 0;
            return SpanFormatted();
         }
         private bool SpanFormatted() => true;
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run formats one value. See UsageAnalysis.GetFormattedTypes and UsageAnalysis.GetToStringReceiverTypes.
   /// </summary>
   [Theory]
   [InlineData("public static string Run(HandleBase h) => $\"{h}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(OtherBase o) => $\"{o}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run(IHandle h) => $\"{h}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(IHandle h) => $\"{h}\";", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string Run(IUnrelated u) => $\"{u}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run(object o) => $\"{o}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(object o) => $\"{o}\";", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string Run(object o) => $\"{o}\";", "DeadNote", "PrintedNote", true)]
   [InlineData("public static string Run(object o) => $\"{o}\";", "DeadFormattable", "Formatted", true)]
   [InlineData("public static string Run(dynamic d) => $\"{d}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(int n, string s) => $\"{n}{s}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run(ValueType v) => $\"{v}\";", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string Run(ValueType v) => $\"{v}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(IComparable c) => $\"{c}\";", "Dead", "Printed", true)]
   [InlineData("public static string? Run(System.Runtime.CompilerServices.ITuple t) => t.ToString();", "Dead", "Printed", true)]
   [InlineData("public static string Run(ValueType v) => $\"{v}\";", "DeadSpanFormattable", "SpanFormatted", true)]
   [InlineData("public static string Run(IComparable c) => $\"{c}\";", "DeadSpanFormattable", "SpanFormatted", true)]
   [InlineData("public static string Run(IComparable c) => $\"{c}\";", "DeadFormattable", "Formatted", true)]
   [InlineData("public static string? Run(System.Runtime.CompilerServices.ITuple t) => t.ToString();", "DeadSpanFormattable", "SpanFormatted", true)]
   [InlineData("public static string Run(IUnrelated u) => $\"{u}\";", "DeadSpanFormattable", "SpanFormatted", false)]
   [InlineData("public static string Run(BaseNote n) => $\"{n}\";", "DeadNote", "PrintedNote", true)]
   [InlineData("public static string Run(BaseNote n) => $\"{n}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run(HolderNote n) => $\"{n}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(HolderBase n) => $\"{n}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(IHandle2 h) => $\"{h}\";", "HandleCore", "CorePrinted", true)]
   [InlineData("public static string Run(IOverridden o) => $\"{o}\";", "HandleCore", "CorePrinted", false)]
   [InlineData("public static string Run(IUnrelated u) => $\"{u}\";", "HandleCore", "CorePrinted", false)]
   [InlineData("public static string Run(IHandle2 h) => $\"{h}\";", "FormattableCore", "CoreFormatted", true)]
   [InlineData("public static string Run(IOverridden o) => $\"{o}\";", "FormattableCore", "CoreFormatted", false)]
   [InlineData("public static string Run(IFLeaf f) => $\"{f}\";", "FLeaf", "LeafFormat", true)]
   [InlineData("public static string Run(object o) => $\"{o}\";", "FLeaf", "LeafFormat", true)]
   [InlineData("public static string Run(object o) => $\"{o}\";", "FCore", "CoreFormat", true)]
   [InlineData("public static string Run(IFormattable f) => $\"{f}\";", "FLeaf", "LeafFormat", true)]
   [InlineData("public static string Run(IUnrelated u) => $\"{u}\";", "FLeaf", "LeafFormat", false)]
   [InlineData("public static string Run(IFDeep f) => $\"{f}\";", "FDeep", "DeepFormat", true)]
   [InlineData("public static string Run(IFDeep f) => $\"{f}\";", "FMid", "MidFormat", false)]
   [InlineData("public static string Run(object o) => $\"{o}\";", "FMid", "MidFormat", true)]
   [InlineData("public static string Run(IALeaf a) => $\"{a}\";", "ALeaf", "ALeafFormat", true)]
   [InlineData("public static string Run(IUnrelated u) => $\"{u}\";", "ALeaf", "ALeafFormat", false)]
   [InlineData("public static string Run(ISLeaf s) => $\"{s}\";", "SLeaf", "SpanLeafFormat", true)]
   [InlineData("public static string Run(IVLeaf v) => $\"{v}\";", "VCore", "VPrinted", true)]
   [InlineData("public static string Run(IVLeaf v) => $\"{v}\";", "VLeaf", "VLeafPrinted", false)]
   [InlineData("public static object Run(dynamic d, HandleBase h) => d + h;", "Dead", "Printed", true)]
   [InlineData("public static void Run(dynamic d, HandleBase h) => d.Text += h;", "Dead", "Printed", true)]
   [InlineData("public static object Run(dynamic d, HandleBase h) => d - h;", "Dead", "Printed", false)]
   [InlineData("public static void Run(List<HandleBase> handles) => handles.ForEach(Console.WriteLine);", "Dead", "Printed", true)]
   [InlineData("public static void Run(HandleBase h) { Action<HandleBase> write = Console.WriteLine; write(h); }", "Dead", "Printed", true)]
   [InlineData("public static void Run(List<OtherBase> others) => others.ForEach(Console.WriteLine);", "Dead", "Printed", false)]
   [InlineData("public static void Run(List<HandleBase> handles) => handles.ForEach(Keep); private static void Keep(object o) { }", "Dead", "Printed", false)]
   [InlineData("public static void Run(List<string> texts) => texts.ForEach(Console.WriteLine);", "Dead", "Printed", false)]
   [InlineData("public static void Run(dynamic d, HandleBase h) => d.Value = h;", "Dead", "Printed", true)]
   [InlineData("public static void Run(dynamic d, HandleBase h) => d[0] = h;", "Dead", "Printed", true)]
   [InlineData("public static void Run(dynamic d, OtherBase o) => d.Value = o;", "Dead", "Printed", false)]
   [InlineData("public static string Run((HandleBase, int) pair) => $\"{pair}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(IFormattable f) => $\"{f}\";", "DeadFormattable", "Formatted", true)]
   [InlineData("public static string Run(OtherBase o) => $\"{o}\";", "DeadFormattable", "Formatted", false)]
   [InlineData("public static string? Run(object o) => o.ToString();", "DeadFormattable", "Formatted", true)]
   [InlineData("public static Func<string?> Run(object o) => o.ToString;", "DeadFormattable", "Formatted", true)]
   [InlineData("public static string Run(object o) => $\"{o}\";", "DeadSpanFormattable", "SpanFormatted", true)]
   [InlineData("public static string? Run(object o) => o.ToString();", "DeadSpanFormattable", "SpanFormatted", true)]
   [InlineData("public static string Run(KeyValuePair<string, object> p) => p.ToString();", "DeadSpanFormattable", "SpanFormatted", true)]
   [InlineData("public static string Run(KeyValuePair<string, object> p) => p.ToString();", "DeadFormattable", "Formatted", true)]
   [InlineData("public static string Run(KeyValuePair<string, OtherBase> p) => p.ToString();", "DeadFormattable", "Formatted", false)]
   [InlineData("public static string Run(KeyValuePair<string, IHandle2> p) => p.ToString();", "FormattableCore", "CoreFormatted", true)]
   [InlineData("public static string? Run(IHandle2 h) => h.ToString();", "FormattableCore", "CoreFormatted", false)]
   [InlineData("public static string? Run<T>(T value) where T : IHandle2 => value.ToString();", "FormattableCore", "CoreFormatted", false)]
   [InlineData("public static string? Run<T>(T value) => value?.ToString();", "DeadFormattable", "Formatted", true)]
   [InlineData("public static string Run(object[] values) => values.ToString();", "DeadFormattable", "Formatted", false)]
   [InlineData("public static string Run(List<int> l) => $\"{l}\";", "GenericDead`1", "GenericPrinted", true)]
   [InlineData("public static string Run(ObjectHolderNote n) => n.ToString();", "DeadFormattable", "Formatted", true)]
   [InlineData("public static string Run(OuterNote n) => n.ToString();", "DeadFormattable", "Formatted", true)]
   [InlineData("public static string Run(ObjectBaseNote n) => n.ToString();", "DeadFormattable", "Formatted", true)]
   [InlineData("public static string Run<T>(T n) where T : ObjectHolderNote => n.ToString();", "DeadFormattable", "Formatted", true)]
   [InlineData("public static string Run(Handle2Note n) => n.ToString();", "FormattableCore", "CoreFormatted", false)]
   [InlineData("public static string Run(HolderNote n) => n.ToString();", "Dead", "Printed", true)]
   [InlineData("public static string Run(HolderNote n) => n.ToString();", "DeadFormattable", "Formatted", false)]
   [InlineData("public static string Run(List<int> l) => Print(l); private static string Print<T>(T value) => $\"{value}\";", "GenericDead`1", "GenericPrinted", true)]
   [InlineData("public static string Run<T>(List<T> l) => $\"{l}\";", "GenericDead`1", "GenericPrinted", true)]
   [InlineData("public static string Run(List<int[]> l) => $\"{l}\";", "GenericDead`1", "GenericPrinted", true)]
   [InlineData("public static string Run(IList<int> l) => $\"{l}\";", "GenericDead`1", "GenericPrinted", true)]
   [InlineData("public static string Run(IEquatable<int> e) => $\"{e}\";", "EquatableDead`1", "EquatablePrinted", true)]
   [InlineData("public static string Run(IEquatable<int> e) => $\"{e}\";", "DeadNote", "PrintedNote", false)]
   [InlineData("public static void Run(Dictionary<string, int> d) => Console.WriteLine(d);", "Registry`1", "RegistryPrinted", true)]
   [InlineData("public static void Run(Dictionary<int, int> d) => Console.WriteLine(d);", "Registry`1", "RegistryPrinted", true)]
   [InlineData("public static string Run(List<string> l) => $\"{l}\";", "StringListDead", "StringListPrinted", true)]
   [InlineData("public static string Run(List<int> l) => $\"{l}\";", "StringListDead", "StringListPrinted", false)]
   [InlineData("public static string Run<T>(List<T> l) => $\"{l}\";", "StringListDead", "StringListPrinted", true)]
   [InlineData("public static string? Run(object o) => o.ToString();", "Dead", "Printed", true)]
   [InlineData("public static Func<string?> Run(object o) => o.ToString;", "Dead", "Printed", true)]
   [InlineData("public static string Run<T>(T value) => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run<T>(T value) where T : HandleBase => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run<T>(T value) where T : IUnrelated => $\"{value}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run<T>(T value) where T : struct => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run<T>(T value) where T : unmanaged => $\"{value}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run<T>(T value) where T : unmanaged => $\"{value}\";", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string Run<T>(T value) where T : unmanaged, IComparable => $\"{value}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run<T>(T value) where T : unmanaged, IComparable => $\"{value}\";", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string Run<T>(T value) where T : struct, IComparable => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run<T>(T value) where T : IEquatable<T> => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run<T>(T value) where T : struct, IEquatable<T> => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run<T>(T value) where T : IComparable<T> => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run<T>(T value) where T : IEquatable<T>, IComparable<T>, IComparable => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run<T>(T value) where T : unmanaged, IEquatable<T> => $\"{value}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run<T>(T value) where T : unmanaged, IEquatable<T> => $\"{value}\";", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string Run<T>(T value) where T : unmanaged, IComparable<T> => $\"{value}\";", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string Run<T>(T value) where T : class, IEquatable<T> => $\"{value}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run<T>(T value) where T : HandleBase, IEquatable<T> => $\"{value}\";", "DeadFormattable", "Formatted", false)]
   [InlineData("public static string Run<T>(T value) where T : IEquatable<T>, IUnrelated => $\"{value}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run<T>(T value) where T : IParsable<T> => $\"{value}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run<T>(T value) where T : IEquatable<int> => $\"{value}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run(int n) => Print(n); private static string Print<T>(T value) where T : IEquatable<T> => $\"{value}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run(int n) => Print(n); private static string Print<T>(T value) where T : IEquatable<T> => $\"{value}\";", "DeadValue", "PrintedValue", false)]
   [InlineData("public static string Run(object o) => Print(ValueTuple.Create(o)); private static string Print<T>(T value) where T : IEquatable<T> => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(int n) => Print(n); private static string Print<T>(T value) where T : IComparable => $\"{value}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run(int n) => Print(n); public static string Print<T>(T value) where T : IComparable => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(IComparable c) => Print(c); private static string Print<T>(T value) where T : IComparable => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(int n) => new Printer<int>().Print(n); private sealed class Printer<T> where T : IEquatable<T> { public string Print(T value) => $\"{value}\"; }", "Dead", "Printed", false)]
   [InlineData("public static string Run(int n) => new Printer<int>().Print(n); public sealed class Printer<T> where T : IEquatable<T> { public string Print(T value) => $\"{value}\"; }", "Dead", "Printed", true)]
   [InlineData("public static string? Run<T>(T value) where T : unmanaged => value.ToString();", "Dead", "Printed", false)]
   [InlineData("public static string Run(object o) => Print(ValueTuple.Create(o)); private static string Print<T>(T value) where T : struct => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(int n) => Print(n); private static string Print<T>(T value) where T : struct => $\"{value}\";", "Dead", "Printed", false)]
   [InlineData("public static string Run<T>(T value) where T : struct => $\"{value}\";", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string Run(HandleBase h) => Print(h); private static string Print<T>(T value) => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(OtherBase o) => Print(o); private static string Print<T>(T value) => $\"{value}\";", "Dead", "Printed", false)]
   [InlineData("public static bool Run(OtherBase o) => Same(o, o); private static bool Same<T>(T a, T b) => Equals(a, b);", "Dead", "Printed", false)]
   [InlineData("public static string Run(HandleBase h) => Outer(h); private static string Outer<T>(T v) => Inner(v); private static string Inner<U>(U v) => $\"{v}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(HandleBase h) => new Printer<HandleBase>().Print(h); private sealed class Printer<T> { public string Print(T value) => $\"{value}\"; }", "Dead", "Printed", true)]
   [InlineData("public static string Run(OtherBase o) => new Printer<OtherBase>().Print(o); private sealed class Printer<T> { public string Print(T value) => $\"{value}\"; }", "Dead", "Printed", false)]
   [InlineData("public static string Run(HandleBase h) => ((Sink<HandleBase>)Activator.CreateInstance(typeof(LogSink<>).MakeGenericType(typeof(HandleBase)))!).Write(h); private abstract class Sink<T> { public abstract string Write(T value); } private sealed class LogSink<T> : Sink<T> { public override string Write(T value) => $\"{value}\"; }", "Dead", "Printed", true)]
   [InlineData("public static string Run(HandleBase h) => ((Shaper)Activator.CreateInstance(typeof(TextShaper))!).Shape(h); private abstract class Shaper { public abstract string Shape<T>(T value); } private sealed class TextShaper : Shaper { public override string Shape<T>(T value) => $\"{value}\"; }", "Dead", "Printed", true)]
   [InlineData("public static string Run(HandleBase h) => \"handle \" + h;", "Dead", "Printed", true)]
   [InlineData("public static string Run(OtherBase o) => \"other \" + o;", "Dead", "Printed", false)]
   [InlineData("public static string Run(HandleBase h) { var s = \"\"; s += h; return s; }", "Dead", "Printed", true)]
   [InlineData("public static void Run(object o) => Console.WriteLine(o);", "Dead", "Printed", true)]
   [InlineData("public static void Run(HandleBase h) => Console.WriteLine(h);", "Dead", "Printed", true)]
   [InlineData("public static void Run(OtherBase o) => Console.WriteLine(o);", "Dead", "Printed", false)]
   [InlineData("public static string Run(object o) => string.Format(\"{0}\", o);", "Dead", "Printed", true)]
   [InlineData("public static string Run(List<HandleBase> handles) => string.Join(\", \", handles);", "Dead", "Printed", true)]
   [InlineData("public static string Run(HandleBase h, StringBuilder b) => b.Append(h).ToString();", "Dead", "Printed", true)]
   [InlineData("public static string Run(HandleBase h, StringBuilder b) => b.Append($\"{h}\").ToString();", "Dead", "Printed", true)]
   [InlineData("public static DictionaryEntry Run(HandleBase h) { var entry = new DictionaryEntry(); entry.Value = h; return entry; }", "Dead", "Printed", true)]
   [InlineData("public static void Run(List<object> values, object o) => values.Add(o);", "Dead", "Printed", false)]
   [InlineData("public static int Run(object o) => Keep(o); private static int Keep(object o) => 0;", "Dead", "Printed", false)]
   [InlineData("public static int Run(HandleBase h) => h.GetHashCode();", "Dead", "Printed", false)]
   public async Task IsUsed_FormatterOfValueFormattedThroughStaticType_CountsWhenTypeCanHoldItsInstance(
      string run, string typeName, string memberName, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(Formatters.Replace("{{run}}", run), typeName, memberName);

      Assert.Equal(expected, used);
   }

   /// <summary>
   /// Live.Run hands only int to a generic helper whose type parameter a ValueTuple can satisfy, so the helper formats
   /// a tuple only when code outside the analysis can call it. See UsageAnalysis.HeldValueKeys.
   /// </summary>
   [Theory]
   [InlineData("", "public", "internal", "IEquatable<T>", false)]
   [InlineData("", "public", "public", "IEquatable<T>", true)]
   [InlineData("", "internal", "public", "IEquatable<T>", false)]
   [InlineData("[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Outside\")]", "internal", "public", "IEquatable<T>", true)]
   [InlineData("", "public", "internal", "IComparable", false)]
   [InlineData("", "internal", "public", "IComparable", false)]
   [InlineData("[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Outside\")]", "internal", "public", "IComparable", true)]
   public async Task IsUsed_FormatterOfValueFormattedByHelperThatATupleCanSatisfy_CountsWhenOutsideCodeCanCallTheHelper(
      string attribute, string helperAccess, string methodAccess, string constraint, bool expected)
   {
      var source = $$"""
         using System;

         {{attribute}}

         public static class Live
         {
            public static string Run(int n) => Helper.Print(n);
         }

         {{helperAccess}} static class Helper
         {
            {{methodAccess}} static string Print<T>(T value) where T : {{constraint}} => $"{value}";
         }

         internal sealed class Dead
         {
            public override string ToString() => Printed();
            private string Printed() => "dead";
         }
         """;

      var printed = await UsageAnalysisSource.IsUsedAsync(source, "Dead", "Printed");

      Assert.Equal(expected, printed);
   }

   // A live MakeRef call uses DeadRef, which alone counts its ToString override as used.
   private const string RefStructFormatters = """
      using System;

      public interface IHandle { }
      public interface IUnrelated { }

      internal ref struct DeadRef : IHandle
      {
         public override string ToString() => RefPrinted();
         private string RefPrinted() => "dead";
      }

      internal ref struct DeadRefFormattable : IFormattable
      {
         public string ToString(string? format, IFormatProvider? provider) => RefFormatted();
         private string RefFormatted() => "dead";
      }

      public static class Live
      {
         {{run}}
         private static DeadRef MakeRef() => default;
      }
      """;

   /// <summary>
   /// Live.Run formats, calls or hands to string.Create one value. Only a value of DeadRef's own type or of a type
   /// parameter that allows ref structs holds DeadRef, see UsageAnalysis.GetRefStructKeys.
   /// </summary>
   [Theory]
   [InlineData("public static string Run() => MakeRef().ToString();", "DeadRef", "ToString", new string[] { "Live.Run()" })]
   [InlineData("public static string Run() => string.Create(1, MakeRef(), static (span, state) => { });", "DeadRef", "ToString", new string[] { "Live.Run()" })]
   [InlineData("public static string Run() => Hand(MakeRef()); private static string Hand<T>(T value) where T : allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRef", "ToString", new string[] { "Live.Hand<T>(T)" })]
   [InlineData("public static string Run() => Hand(5); private static string Hand<T>(T value) where T : allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRef", "ToString", new string[] { })]
   [InlineData("public static string Run<T>(T value) where T : allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRef", "ToString", new string[] { "Live.Run<T>(T)" })]
   [InlineData("public static string Run<T>(T value) where T : IHandle, allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRef", "ToString", new string[] { "Live.Run<T>(T)" })]
   [InlineData("public static string Run<T>(T value) where T : unmanaged, allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRef", "ToString", new string[] { "Live.Run<T>(T)" })]
   [InlineData("public static string Run<T>(T value) where T : IUnrelated, allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRef", "ToString", new string[] { })]
   [InlineData("public static string Run<T>(T value) => string.Create(1, value, static (span, state) => { });", "DeadRef", "ToString", new string[] { })]
   [InlineData("public static string Run(object o) => $\"{o}\";", "DeadRef", "ToString", new string[] { })]
   [InlineData("public static string? Run(IHandle h) => h.ToString();", "DeadRef", "ToString", new string[] { })]
   [InlineData("public static string Run<T>(T value) where T : unmanaged => $\"{value}\";", "DeadRef", "ToString", new string[] { })]
   [InlineData("public static string Run<T>(T value) where T : IFormattable, allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRefFormattable", "ToString", new string[] { "Live.Run<T>(T)" })]
   [InlineData("public static string Run(IFormattable f) => $\"{f}\";", "DeadRefFormattable", "ToString", new string[] { })]
   public async Task GetFormatterReferrers_FormatterOfRefStruct_ListsOnlyFormatsOfATypeThatCanHoldARefStruct(
      string run, string typeName, string memberName, string[] expected)
   {
      var referrers = await UsageAnalysisSource.GetFormatterReferrersAsync(RefStructFormatters.Replace("{{run}}", run), typeName, memberName);

      Assert.Equal(expected, referrers);
   }

   /// <summary>
   /// Acceptance checks of find_unused_code for the ref struct formatters. The rows that call MakeRef count through the
   /// use of DeadRef as well as through the formats. A written ToString call through object, IHandle or IFormattable
   /// counts on any receiver, as find_callers lists it for the formatter.
   /// </summary>
   [Theory]
   [InlineData("public static string Run(object o) => $\"{o}\";", "DeadRef", "RefPrinted", false)]
   [InlineData("public static string? Run(object o) => o.ToString();", "DeadRef", "RefPrinted", true)]
   [InlineData("public static string Run(IHandle h) => $\"{h}\";", "DeadRef", "RefPrinted", false)]
   [InlineData("public static string? Run(IHandle h) => h.ToString();", "DeadRef", "RefPrinted", true)]
   [InlineData("public static string Run(ValueType v) => $\"{v}\";", "DeadRef", "RefPrinted", false)]
   [InlineData("public static string Run(dynamic d) => $\"{d}\";", "DeadRef", "RefPrinted", false)]
   [InlineData("public static void Run(object o) => Console.WriteLine(o);", "DeadRef", "RefPrinted", false)]
   [InlineData("public static string Run<T>(T value) => $\"{value}\";", "DeadRef", "RefPrinted", false)]
   [InlineData("public static string Run<T>(T value) where T : IHandle => $\"{value}\";", "DeadRef", "RefPrinted", false)]
   [InlineData("public static string Run<T>(T value) where T : unmanaged => $\"{value}\";", "DeadRef", "RefPrinted", false)]
   [InlineData("public static string Run<T>(T value) => string.Create(1, value, static (span, state) => { });", "DeadRef", "RefPrinted", false)]
   [InlineData("public static string Run<T>(T value) where T : IUnrelated, allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRef", "RefPrinted", false)]
   [InlineData("public static string Run() => Hand(5); private static string Hand<T>(T value) where T : allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRef", "RefPrinted", false)]
   [InlineData("public static string Run() => MakeRef().ToString();", "DeadRef", "RefPrinted", true)]
   [InlineData("public static string Run<T>(T value) where T : allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRef", "RefPrinted", true)]
   [InlineData("public static string Run<T>(T value) where T : IHandle, allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRef", "RefPrinted", true)]
   [InlineData("public static string Run<T>(T value) where T : unmanaged, allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRef", "RefPrinted", true)]
   [InlineData("public static string Run() => Hand(MakeRef()); private static string Hand<T>(T value) where T : allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRef", "RefPrinted", true)]
   [InlineData("public static string Run() => string.Create(1, MakeRef(), static (span, state) => { });", "DeadRef", "RefPrinted", true)]
   [InlineData("public static string Run(object o) => $\"{o}\";", "DeadRefFormattable", "RefFormatted", false)]
   [InlineData("public static string Run(IFormattable f) => $\"{f}\";", "DeadRefFormattable", "RefFormatted", false)]
   [InlineData("public static string Run(IFormattable f) => f.ToString(null, null);", "DeadRefFormattable", "RefFormatted", true)]
   [InlineData("public static string Run<T>(T value) where T : IFormattable => value.ToString(null, null);", "DeadRefFormattable", "RefFormatted", true)]
   [InlineData("public static string Run<T>(T value) where T : IFormattable, allows ref struct => value.ToString(null, null);", "DeadRefFormattable", "RefFormatted", true)]
   [InlineData("public static string Run<T>(T value) where T : IFormattable, allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRefFormattable", "RefFormatted", true)]
   public async Task IsUsed_FormatterOfRefStruct_CountsFormatsOnlyThroughATypeThatCanHoldARefStruct(
      string run, string typeName, string memberName, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(RefStructFormatters.Replace("{{run}}", run), typeName, memberName);

      Assert.Equal(expected, used);
   }

   /// <summary>
   /// Live formats only object values, which never hold a ref struct.
   /// </summary>
   [Fact]
   public async Task FindUnused_FormatThroughObject_ReportsRefStructFormatters()
   {
      var unused = await UsageAnalysisSource.FindUnusedAsync(
         RefStructFormatters.Replace("{{run}}", "public static string Run(object o) => $\"{o}\";"),
         "DeadRef",
         "DeadRefFormattable");

      Assert.Equivalent(
         new[]
         {
            "DeadRef",
            "DeadRef.RefPrinted",
            "DeadRefFormattable",
            "DeadRefFormattable.ToString",
            "DeadRefFormattable.RefFormatted",
         },
         unused,
         strict: true);
   }

   /// <summary>
   /// Live formats only values typed as HandleBase, so of the types that nothing names only Dead's formatter runs.
   /// </summary>
   [Fact]
   public async Task FindUnused_FormatThroughBaseType_ReportsTypesAndOtherFormatters()
   {
      var unused = await UsageAnalysisSource.FindUnusedAsync(
         Formatters.Replace("{{run}}", "public static string Run(HandleBase h) => $\"{h}\";"),
         "Dead",
         "DeadValue",
         "DeadNote",
         "DeadFormattable");

      Assert.Equivalent(
         new[]
         {
            "Dead",
            "DeadValue",
            "DeadValue.PrintedValue",
            "DeadNote",
            "DeadNote.At",
            "DeadNote.PrintedNote",
            "DeadFormattable",
            "DeadFormattable.ToString",
            "DeadFormattable.Formatted",
         },
         unused,
         strict: true);
   }
}
