using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers that a format of a value makes find_unused_code count no hand-written ToString or IFormattable.ToString as
/// called, whatever the static type of the formatted value.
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
   /// Live.Run formats a value that can hold a Dead, then calls the ToString of HolderNote or StringBuilder. Neither
   /// call is one that find_callers lists for Dead.ToString.
   /// </summary>
   [Theory]
   [InlineData("public static string Run(HolderNote n) => n.ToString();")]
   [InlineData("public static string Run(HandleBase h, StringBuilder b) => b.Append(h).ToString();")]
   [InlineData("public static string Run(HandleBase h, StringBuilder b) => b.Append($\"{h}\").ToString();")]
   public async Task IsUsed_FormatterOfTypeNothingCreates_DoesNotCountAFormatOrAnotherTypesToString(string run)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(Formatters.Replace("{{run}}", run), "Dead", "Printed");

      Assert.False(used);
   }

   /// <summary>
   /// Live formats only values typed as HandleBase. A format makes no call that find_callers lists, so no formatter of
   /// the types that nothing names counts.
   /// </summary>
   [Fact]
   public async Task FindUnused_FormatThroughBaseType_ReportsTypesAndTheirFormatters()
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
            "Dead.Printed",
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
