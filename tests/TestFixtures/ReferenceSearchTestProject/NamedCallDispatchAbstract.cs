namespace ReferenceSearchTestProject;

public abstract class RoutedVehicle
{
   public abstract int Wheels();
}

public abstract class RoutedTruck : RoutedVehicle
{
   public abstract override int Wheels();
}

public class RoutedBike : RoutedVehicle
{
   public override int Wheels() => 2;
}

public interface IRoutedTool
{
   void Use();
}

public interface IRoutedSealedTool : IRoutedTool
{
   abstract void IRoutedTool.Use();
}

public class RoutedHammer : IRoutedTool
{
   public void Use()
   {
   }
}

public static class RoutedAbstractUses
{
   public static int Vehicles(RoutedVehicle vehicle) => vehicle.Wheels();

   public static void Tools(IRoutedTool tool) => tool.Use();
}
