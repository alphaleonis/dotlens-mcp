namespace CrossFrameworkLibrary;

// Nothing in source creates ReflectedNote, so only a call through object can run its overrides.
internal sealed class ReflectedNote
{
   public override string ToString() => Print();

   public override bool Equals(object? obj) => Match(obj);

   public override int GetHashCode() => 0;

   private static string Print() => "reflected";

   private static bool Match(object? obj) => obj is null;
}
