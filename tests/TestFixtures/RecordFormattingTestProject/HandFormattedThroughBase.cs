namespace RecordFormattingTestProject;

internal abstract record ReflectedBaseNote;

internal sealed record ReflectedDerivedNote(string Text) : ReflectedBaseNote
{
   public override string ToString() => DescribeDerived();

   private string DescribeDerived() => $"note {Text}";
}

internal interface IReflectedShape;

internal sealed class ReflectedShape : IReflectedShape
{
   public override string ToString() => DescribeShape();

   private static string DescribeShape() => "shape";
}

internal sealed class ReflectedValue
{
   public override string ToString() => DescribeValue();

   private static string DescribeValue() => "value";
}

internal static class HandFormattingUses
{
   [System.Runtime.CompilerServices.ModuleInitializer]
   internal static void Run()
   {
      var note = (ReflectedBaseNote?)Activator.CreateInstance(Create("ReflectedDerivedNote"), "a");
      var shape = (IReflectedShape?)Activator.CreateInstance(Create("ReflectedShape"));
      Console.WriteLine($"{note} {shape}");
      Console.WriteLine(Activator.CreateInstance(Create("ReflectedValue")));
   }

   private static Type Create(string name) =>
      Type.GetType($"RecordFormattingTestProject.{name}") ?? throw new InvalidOperationException(name);
}
