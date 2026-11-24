namespace ReferenceSearchTestProject;

public interface IBasedWorker
{
   int Labor();
}

public class BasedWorker : IBasedWorker
{
   public virtual int Labor() => 1;

   public virtual int Capacity => 1;

   public virtual event EventHandler? Shifted;
}

public class BasedLeadWorker : BasedWorker
{
   public override int Labor() => 2;

   public override int Capacity => 2;

   public override event EventHandler? Shifted;

   public Func<int> Group() => Labor;

   public Func<int> ThisGroup() => this.Labor;

   public Func<int> BaseGroup() => base.Labor;
}

public sealed class BasedFault : Exception
{
   public override string Message => "fault";
}

public static class BasedUses
{
   public static int Read(BasedLeadWorker lead) => lead.Capacity;

   public static void Subscribe(BasedLeadWorker lead, EventHandler handler) => lead.Shifted += handler;

   public static string Text(BasedFault fault) => fault.Message;
}

public interface IBasedRanked
{
   int Rank();
}

public class RankedBase
{
   public virtual int Rank() => 1;
}

public class BasedRanker : RankedBase, IBasedRanked
{
   public override int Rank() => 2;
}

public static class BasedRankUses
{
   public static int Ranked(BasedRanker ranker) => ranker.Rank();
}
