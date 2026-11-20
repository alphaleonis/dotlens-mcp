namespace UnusedCodeTestProject;

public static class UnrelatedToStringUses
{
   public static string Run() => new UnrelatedNote("b").ToString() + new UnrelatedLabel().ToString();
}

internal sealed record UnrelatedNote(string Text);

internal sealed class UnrelatedLabel
{
}
