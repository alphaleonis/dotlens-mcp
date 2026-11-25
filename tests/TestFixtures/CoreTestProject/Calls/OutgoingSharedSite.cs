namespace CoreTestProject.Calls;

public class SharedSiteNode
{
   public virtual void Deconstruct(out SharedSiteNode left, out SharedSiteNode right)
   {
      left = this;
      right = this;
   }
}

public class SharedSiteLeaf : SharedSiteNode
{
   public override void Deconstruct(out SharedSiteNode left, out SharedSiteNode right)
   {
      left = this;
      right = this;
   }
}

public class SharedSiteBranch
{
   public virtual void Deconstruct(out SharedSiteTwig left, out SharedSiteTwig right)
   {
      left = new SharedSiteTwig();
      right = left;
   }
}

public class SharedSiteTwig : SharedSiteBranch
{
   public override void Deconstruct(out SharedSiteTwig left, out SharedSiteTwig right)
   {
      left = this;
      right = this;
   }
}

public class SharedSitePair
{
   public void Deconstruct(out SharedSiteNode left, out SharedSiteNode right)
   {
      left = new SharedSiteNode();
      right = left;
   }
}

public class SharedSiteRoot
{
   public virtual void Deconstruct(out SharedSiteRoot left, out SharedSiteRoot right)
   {
      left = this;
      right = this;
   }
}

public class SharedSiteMiddle : SharedSiteRoot
{
   public override void Deconstruct(out SharedSiteRoot left, out SharedSiteRoot right)
   {
      left = this;
      right = this;
   }
}

public class SharedSiteTop : SharedSiteMiddle
{
   public override void Deconstruct(out SharedSiteRoot left, out SharedSiteRoot right)
   {
      left = this;
      right = this;
   }
}

public class SharedSiteBase
{
   public virtual void Deconstruct(out SharedSiteLowest left, out SharedSiteLowest right)
   {
      left = new SharedSiteLowest();
      right = left;
   }
}

public class SharedSiteLower : SharedSiteBase
{
   public override void Deconstruct(out SharedSiteLowest left, out SharedSiteLowest right)
   {
      left = new SharedSiteLowest();
      right = left;
   }
}

public class SharedSiteLowest : SharedSiteLower
{
   public override void Deconstruct(out SharedSiteLowest left, out SharedSiteLowest right)
   {
      left = this;
      right = this;
   }
}

public static class SharedSiteMark
{
   public static void Touch()
   {
   }
}

// Each nested deconstruction makes two Deconstruct calls at one site, the outer and the inner.
public static class SharedSiteCalls
{
   public static SharedSiteNode SplitLeaf(SharedSiteLeaf leaf)
   {
      var ((a, b), c) = leaf;
      return c;
   }

   public static SharedSiteTwig SplitBranch(SharedSiteBranch branch)
   {
      var ((a, b), c) = branch;
      SharedSiteMark.Touch();
      return c;
   }

   public static SharedSiteNode SplitNode(SharedSiteNode node)
   {
      var ((a, b), c) = node;
      return c;
   }

   public static SharedSiteNode SplitPair(SharedSitePair pair)
   {
      var ((a, b), c) = pair;
      return c;
   }

   public static SharedSiteRoot SplitTop(SharedSiteTop top)
   {
      var ((a, b), c) = top;
      return c;
   }

   public static SharedSiteLowest SplitBase(SharedSiteBase value)
   {
      var ((a, b), c) = value;
      return c;
   }
}
