namespace ReferenceSearchTestProject;

// The tests assert every use of each constructor here, so add no other uses of these types.

public delegate void CreatedCallback();

public class CreatedThing
{
   public CreatedThing()
   {
   }
}

public static class CreatedCallbackUses
{
   public static void Target()
   {
   }

   public static int Create(CreatedCallback other)
   {
      var created = new CreatedCallback(Target);
      CreatedCallback converted = Target;
      var copied = new CreatedCallback(other);
      CreatedCallback typed = new(Target);
      var lambda = new CreatedCallback(() => { });
      var cast = (CreatedCallback)Target;
      return created.GetHashCode() + converted.GetHashCode() + copied.GetHashCode() + typed.GetHashCode()
         + lambda.GetHashCode() + cast.GetHashCode();
   }

   public static int Things()
   {
      var thing = new CreatedThing();
      CreatedThing typed = new();
      return thing.GetHashCode() + typed.GetHashCode();
   }
}
