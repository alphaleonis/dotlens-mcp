using System.Text;

namespace UnusedCodeTestProject;

public sealed class GeneratedRecordUses
{
   [Xunit.Fact]
   public void Creates()
   {
      object[] records =
      [
         new UsedNote("a"),
         new UsedValue(1),
         new UsedHandEquated(1),
         new UsedHandPrinted(1),
         new UsedContract(1),
         new UsedDerivedNote("b", 2),
         new UsedHandFormatted(1),
         new UsedGenericNote<int>(1),
      ];
      GC.KeepAlive(records);
   }
}

internal sealed record UsedNote(string Text)
{
   public int PublicField = 1;

   private readonly int _hidden = 1;

   public int Computed => 1;

   private int Private => 1;

   public static int Shared => 1;

   internal int InternalAuto { get; init; }

   public int SetOnly { set { } }

   public event Action? Raised;

   public int this[int index] => index;
}

internal sealed record UnusedNote(string Text)
{
   public int PublicField = 1;

   private readonly int _hidden = 1;

   public int Computed => 1;
}

internal readonly record struct UsedValue(int Amount)
{
   private readonly int _code = 1;
}

internal sealed record UsedHandEquated(int Key)
{
   private readonly int _skipped = 1;

   public bool Equals(UsedHandEquated? other) => other?.Key == Key;

   public override int GetHashCode() => Key;
}

internal sealed record UsedHandPrinted(int Key)
{
   public int Computed => 1;

   private bool PrintMembers(StringBuilder builder) => builder.Length >= 0;
}

internal sealed record UsedContract(int Key)
{
   private Type EqualityContract => typeof(UsedContract);
}

internal record UsedBaseNote(string Label)
{
   public int BaseComputed => 1;
}

internal sealed record UsedDerivedNote(string Label, int At) : UsedBaseNote(Label)
{
   public int DerivedComputed => 1;
}

internal sealed record UsedHandFormatted(int Key)
{
   public int Computed => 1;

   public override string ToString() => "hand";
}

internal sealed record UsedGenericNote<T>(T Value);
