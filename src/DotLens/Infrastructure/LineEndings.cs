namespace DotLens.Infrastructure;

/// <summary>
/// Finds and converts the CRLF and LF line endings of a text. Other line separators, such as U+2028, are content.
/// </summary>
internal static class LineEndings
{
   /// <summary>
   /// Returns the line ending of every line break in the text, or null when the text mixes CRLF and LF or has none.
   /// </summary>
   public static string? Of(string text)
   {
      var crlfCount = text.Split("\r\n").Length - 1;
      var lfCount = text.Count(c => c == '\n');
      if (lfCount == 0 || (crlfCount != 0 && crlfCount != lfCount))
         return null;

      return crlfCount == 0 ? "\n" : "\r\n";
   }

   /// <summary>
   /// Returns the text with each CRLF and LF line break in <paramref name="lineEnding"/>.
   /// </summary>
   public static string Convert(string text, string lineEnding)
   {
      var lf = text.Replace("\r\n", "\n", StringComparison.Ordinal);
      return lineEnding == "\n" ? lf : lf.Replace("\n", lineEnding, StringComparison.Ordinal);
   }
}
