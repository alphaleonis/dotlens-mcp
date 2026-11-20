using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers which ToString implementations of the runtime format the values they hold through TryFormat, which
/// UsageAnalysis.GetToStringReceiverTypes relies on.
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
