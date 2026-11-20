namespace RecordFormattingTestProject;

internal sealed record ReflectedObjectNote(string Text);

internal static class ReflectedObjectFormatting
{
   [System.Runtime.CompilerServices.ModuleInitializer]
   internal static void Run()
   {
      var type = Type.GetType("RecordFormattingTestProject.ReflectedObjectNote") ?? throw new InvalidOperationException("ReflectedObjectNote");
      Console.WriteLine(Activator.CreateInstance(type, "a"));
   }
}
