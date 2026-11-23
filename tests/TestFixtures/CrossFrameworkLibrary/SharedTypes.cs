namespace CrossFrameworkLibrary;

public class SharedNote
{
   public override string ToString() => "note";

   public override bool Equals(object? obj) => false;

   public override int GetHashCode() => 0;
}

public interface ISharedTask
{
   void Run();
}

public class LibraryTask : ISharedTask
{
   public void Run()
   {
   }
}
