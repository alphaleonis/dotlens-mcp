using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers that a format of a value makes find_unused_code count neither the members that a record's generated ToString
/// reads nor those that a hand-written ToString reads, when nothing creates the record.
/// </summary>
public class UsageAnalysisRecordFormattingTests
{
   // Nothing creates the internal records, as when reflection creates them, so only a format of a value can run their
   // printing. Live.Run is public, so it runs.
   private const string Records = """
      using System;
      using System.Collections.Generic;
      using System.Text;

      public record BaseNote(string Label);
      public record OtherNote(string Label);
      public interface INote { }
      public interface IUnrelated { }

      internal sealed record DeadNote(string Text) : BaseNote("dead"), INote;

      internal sealed record HandNote(string Text) : BaseNote("hand"), INote
      {
         public override string ToString() => Printed();
         private string Printed() => "hand";
      }

      internal sealed record HandPrintedNote(string Text, int At)
      {
         private bool PrintMembers(StringBuilder builder)
         {
            builder.Append(Text);
            return true;
         }
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run formats an object, then calls StringBuilder.ToString. The generated ToString reads DeadNote.Text, and a
   /// hand-written one reads HandNote.Printed.
   /// </summary>
   [Fact]
   public async Task IsUsed_PrintedMemberOfRecordNothingCreates_DoesNotCountAFormatOfObject()
   {
      var source = Records.Replace("{{run}}", "public static string Run(object o, StringBuilder b) => b.Append(o).ToString();");

      var printed = await UsageAnalysisSource.IsUsedAsync(source, "DeadNote", "Text");
      var handWritten = await UsageAnalysisSource.IsUsedAsync(source, "HandNote", "Printed");

      Assert.Equal((false, false), (printed, handWritten));
   }
}
