namespace CrossFrameworkLibrary;

public static class LibraryCalls
{
   public static int HashAny(object value) => value.GetHashCode();
}
