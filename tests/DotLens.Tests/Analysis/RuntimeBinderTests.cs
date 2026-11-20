using Microsoft.CSharp.RuntimeBinder;
using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers which members the runtime binder binds to a dynamic receiver, which UsageAnalysis.GetDynamicReferrersAsync
/// relies on.
/// </summary>
public class RuntimeBinderTests
{
   [Fact]
   public void InstanceMethod_OnDynamicReceiver_Binds()
   {
      dynamic probe = new BinderProbe();

      string result = probe.Instance();

      Assert.Equal("instance", result);
   }

   [Fact]
   public void ExtensionMembers_OnStaticReceiver_Bind()
   {
      var probe = new BinderProbe();

      Assert.Equal(("extension", "block", "block"), (probe.Extended(), probe.BlockExtended(), probe.BlockValue));
   }

   [Fact]
   public void StaticMethod_OnDynamicReceiver_Throws()
   {
      dynamic probe = new BinderProbe();

      Assert.Throws<RuntimeBinderException>(() => probe.Static());
   }

   [Fact]
   public void StaticProperty_OnDynamicReceiver_Throws()
   {
      dynamic probe = new BinderProbe();

      Assert.Throws<RuntimeBinderException>(() => probe.StaticValue);
   }

   [Fact]
   public void ExtensionMethod_OnDynamicReceiver_Throws()
   {
      dynamic probe = new BinderProbe();

      Assert.Throws<RuntimeBinderException>(() => probe.Extended());
   }

   [Fact]
   public void ExtensionBlockMethod_OnDynamicReceiver_Throws()
   {
      dynamic probe = new BinderProbe();

      Assert.Throws<RuntimeBinderException>(() => probe.BlockExtended());
   }

   [Fact]
   public void ExtensionBlockProperty_OnDynamicReceiver_Throws()
   {
      dynamic probe = new BinderProbe();

      Assert.Throws<RuntimeBinderException>(() => probe.BlockValue);
   }
}

internal sealed class BinderProbe
{
   public static string StaticValue => "static";

   public string Instance() => "instance";

   public static string Static() => "static";
}

internal static class BinderProbeExtensions
{
   public static string Extended(this BinderProbe probe) => "extension";

   extension(BinderProbe probe)
   {
      public string BlockExtended() => "block";

      public string BlockValue => "block";
   }
}
