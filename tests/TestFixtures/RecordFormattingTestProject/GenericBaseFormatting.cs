namespace RecordFormattingTestProject;

internal record FormatWrapperNote<T>(T Value);

internal sealed record WrappedFormatNote(string Text);

internal sealed record WrappingFormatNote(WrappedFormatNote Value) : FormatWrapperNote<WrappedFormatNote>(Value);

internal static class GenericBaseUses
{
   [System.Runtime.CompilerServices.ModuleInitializer]
   internal static void Run() => Console.WriteLine($"{new WrappingFormatNote(new WrappedFormatNote("a"))}".Length);
}
