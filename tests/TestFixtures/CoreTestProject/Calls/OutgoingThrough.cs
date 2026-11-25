namespace CoreTestProject.Calls;

public interface IOutboundGreeter
{
   string Greet();

   string Name { get; }
}

public class OutboundPlainGreeter : IOutboundGreeter
{
   public string Greet() => "plain";

   public string Name => "plain";
}

public class OutboundLoudGreeter : IOutboundGreeter
{
   public virtual string Greet() => "loud";

   public virtual string Name => "loud";
}

public class OutboundLouderGreeter : OutboundLoudGreeter
{
   public override string Greet() => base.Greet() + "!";

   public override string Name => "louder";
}

public class OutboundLabel
{
   public virtual string Text() => "label";
}

public class OutboundHidingLabel : OutboundLabel
{
   public new virtual string Text() => "hiding";
}

public static class OutboundText
{
   public static string Shout(string text) => text;
}

public static class OutboundCalls
{
   public static string GreetThroughInterface(IOutboundGreeter greeter) => greeter.Greet();

   public static string NameThroughInterface(IOutboundGreeter greeter) => greeter.Name;

   public static string GreetDirectly(OutboundPlainGreeter greeter) => OutboundText.Shout(greeter.Greet());

   public static string TextOfLabels(OutboundLabel label, OutboundHidingLabel hiding) => label.Text() + hiding.Text();

   public static Func<string> GreetingOfLoud(OutboundLoudGreeter greeter) => greeter.Greet;
}
