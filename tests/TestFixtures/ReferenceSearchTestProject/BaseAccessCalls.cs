namespace ReferenceSearchTestProject;

public class BaseCallAnimal
{
   public virtual string Move() => "walk";

   public virtual int Legs { get; set; }

   public virtual int this[int index]
   {
      get => index;
      set { }
   }

   public virtual event Action? Moved;

   public void Raise() => Moved?.Invoke();
}

public class BaseCallBird : BaseCallAnimal
{
   public override string Move() => base.Move() + " and fly";

   public override int Legs
   {
      get => base.Legs;
      set => base.Legs = value;
   }

   public override int this[int index]
   {
      get => base[index];
      set => base[index] = value;
   }

   public override event Action? Moved
   {
      add => base.Moved += value;
      remove => base.Moved -= value;
   }
}

public class BaseCallPenguin : BaseCallBird
{
   public override string Move() => base.Move() + " and swim";
}

public struct BaseCallSpot
{
   public override string ToString() => base.ToString() ?? "";
}

public record BaseCallNote
{
   public virtual string Tag() => "note";
}

public record BaseCallLoudNote : BaseCallNote
{
   public override string Tag() => base.Tag() + "!";
}

public static class BaseCallUses
{
   public static string Run(BaseCallAnimal animal, BaseCallNote note) => animal.Move() + animal.Legs + animal[0] + note.Tag();
}
