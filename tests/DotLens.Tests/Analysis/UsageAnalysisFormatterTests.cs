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

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run formats one value. See UsageAnalysis.GetFormattedTypes.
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
   [InlineData("public static string Run(ValueType v) => $\"{v}\";", "Dead", "Printed", false)]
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
   [InlineData("public static string Run<T>(T value) => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run<T>(T value) where T : HandleBase => $\"{value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run<T>(T value) where T : IUnrelated => $\"{value}\";", "Dead", "Printed", false)]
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
