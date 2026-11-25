namespace CoreTestProject.Types;

// Only a ref struct implements the interface, so no value of the interface type can hold a ThroughRefGreeter.

public interface IThroughRefGreeter
{
   string RefGreet();
}

public ref struct ThroughRefGreeter : IThroughRefGreeter
{
   public string RefGreet() => "ref";
}

public static class ThroughRefGreeterCalls
{
   public static string RefGreetDirectly() => new ThroughRefGreeter().RefGreet();

   public static string RefGreetThroughInterface(IThroughRefGreeter greeter) => greeter.RefGreet();
}

public class ThroughShape
{
   public virtual string ShapeOutline() => "shape";
}

public class ThroughCircle : ThroughShape
{
   public override string ShapeOutline() => base.ShapeOutline() + " circle";
}

public static class ThroughShapeCalls
{
   public static string OutlineOfShape(ThroughShape shape) => shape.ShapeOutline();

   public static string OutlineOfCircle(ThroughCircle circle) => circle.ShapeOutline();
}

// Roslyn's caller search lists CaptionOfDerived for ThroughCaptionBase.HiddenCaption, see FindCallersToolTests.

public class ThroughCaptionBase
{
   public virtual string HiddenCaption() => "base";
}

public class ThroughCaptionDerived : ThroughCaptionBase
{
   public new virtual string HiddenCaption() => "derived";
}

public static class ThroughCaptionCalls
{
   public static string CaptionOfBase(ThroughCaptionBase caption) => caption.HiddenCaption();

   public static string CaptionOfDerived(ThroughCaptionDerived caption) => caption.HiddenCaption();
}
