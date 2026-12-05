using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers which calls through a base or interface member make find_unused_code count an override or an interface
/// implementation as called: each call that find_callers lists for it, whatever value the call is made on. See
/// ReferenceSearch.FindCallersAsync.
/// </summary>
public class UsageAnalysisDispatchTests
{
   // Nothing creates Dead or DeadValue, so only a call through a base or interface member can run their overrides.
   // Live.Run is public, so it runs, while the internal Dead and DeadValue are no roots.
   private const string ObjectOverrides = """
      using System;

      public interface IHandle { }
      public interface IUnrelated { }
      public class HandleBase { }

      internal sealed class Dead : HandleBase, IHandle, IDisposable
      {
         public void Dispose() => Released();
         public override string ToString() => Printed();
         public override bool Equals(object? obj) => Compared();
         public override int GetHashCode() => Hashed();
         private string Printed() => "dead";
         private bool Compared() => false;
         private int Hashed() => 0;
         private void Released() { }
      }

      internal struct DeadValue : IHandle
      {
         public override string ToString() => PrintedValue();
         private string PrintedValue() => "dead";
      }

      public sealed class SealedOther
      {
         public override string ToString() => "";
         public override bool Equals(object? obj) => false;
         public override int GetHashCode() => 0;
      }

      public class OpenOther
      {
         public override string ToString() => "";
         public override bool Equals(object? obj) => false;
         public override int GetHashCode() => 0;
      }

      public class PlainOther { }

      public struct OtherValue { }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run makes one call. SealedOther and OpenOther override the members that Dead overrides, so their calls bind
   /// to no member of Dead's hierarchy. A type parameter constrained to struct can never be the class Dead.
   /// </summary>
   [Theory]
   [InlineData("public static string Run(SealedOther other) => other.ToString();", "Dead", "Printed", false)]
   [InlineData("public static bool Run(SealedOther other) => other.Equals(null);", "Dead", "Compared", false)]
   [InlineData("public static int Run(SealedOther other) => other.GetHashCode();", "Dead", "Hashed", false)]
   [InlineData("public static string Run(OpenOther other) => other.ToString();", "Dead", "Printed", false)]
   [InlineData("public static bool Run(OpenOther other) => other.Equals(null);", "Dead", "Compared", false)]
   [InlineData("public static int Run(OpenOther other) => other.GetHashCode();", "Dead", "Hashed", false)]
   [InlineData("public static string? Run(PlainOther other) => other.ToString();", "Dead", "Printed", true)]
   [InlineData("public static string? Run(int[] values) => values.ToString();", "Dead", "Printed", true)]
   [InlineData("public static string? Run(object value) => value.ToString();", "Dead", "Printed", true)]
   [InlineData("public static bool Run(object value) => value.Equals(null);", "Dead", "Compared", true)]
   [InlineData("public static int Run(object value) => value.GetHashCode();", "Dead", "Hashed", true)]
   [InlineData("public static string? Run(IHandle handle) => handle.ToString();", "Dead", "Printed", true)]
   [InlineData("public static bool Run(IHandle handle) => handle.Equals(null);", "Dead", "Compared", true)]
   [InlineData("public static string? Run(IUnrelated value) => value.ToString();", "Dead", "Printed", true)]
   [InlineData("public static int Run(IUnrelated value) => value.GetHashCode();", "Dead", "Hashed", true)]
   [InlineData("public static string? Run(HandleBase handle) => handle.ToString();", "Dead", "Printed", true)]
   [InlineData("public static bool Run(HandleBase handle) => handle.Equals(null);", "Dead", "Compared", true)]
   [InlineData("public static int Run(HandleBase handle) => handle.GetHashCode();", "Dead", "Hashed", true)]
   [InlineData("public static string? Run(HandleBase? handle) => handle?.ToString();", "Dead", "Printed", true)]
   [InlineData("public static Func<string?> Run(HandleBase handle) => handle.ToString;", "Dead", "Printed", true)]
   [InlineData("public static Func<string?> Run(PlainOther other) => other.ToString;", "Dead", "Printed", true)]
   [InlineData("public static string? Run<T>(T value) => value?.ToString();", "Dead", "Printed", true)]
   [InlineData("public static int Run<T>(T value) where T : notnull => value.GetHashCode();", "Dead", "Hashed", true)]
   [InlineData("public static string? Run<T>(T value) where T : IHandle => value.ToString();", "Dead", "Printed", true)]
   [InlineData("public static string? Run<T>(T value) where T : HandleBase => value.ToString();", "Dead", "Printed", true)]
   [InlineData("public static string? Run<T>(T value) where T : IUnrelated => value.ToString();", "Dead", "Printed", true)]
   [InlineData("public static string? Run<T>(T value) where T : OpenOther => value.ToString();", "Dead", "Printed", false)]
   [InlineData("public static string? Run<T>(T value) where T : struct => value.ToString();", "Dead", "Printed", false)]
   [InlineData("public static string? Run<T>(T value) where T : struct => value.ToString();", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string? Run(object value) => value.ToString();", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string? Run(ValueType value) => value.ToString();", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string? Run(IHandle handle) => handle.ToString();", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string? Run(IUnrelated value) => value.ToString();", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string? Run(OtherValue value) => value.ToString();", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string? Run(HandleBase handle) => handle.ToString();", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string Run(object value) => $\"{(Dead)value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(object value) => \"handle \" + (Dead)value;", "Dead", "Printed", true)]
   [InlineData("public static void Run(IDisposable value) { using (value) { } }", "Dead", "Released", true)]
   [InlineData("public static void Run(dynamic value) { using (value) { } }", "Dead", "Released", true)]
   [InlineData("public static string Run(dynamic value) => value.ToString();", "Dead", "Printed", true)]
   public async Task IsUsed_ObjectOverrideCalledThroughBaseMember_CountsWhenFindCallersListsTheCall(
      string run, string typeName, string memberName, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(ObjectOverrides.Replace("{{run}}", run), typeName, memberName);

      Assert.Equal(expected, used);
   }

   // Nothing creates Circle, so only a call through a base or interface member can run its members. Live.Run is
   // public, so it runs, while the internal Circle is no root.
   private const string DeclaredMembers = """
      using System;

      public abstract class Shape
      {
         public abstract string Area();
         public virtual string Name() => "shape";
         public abstract int Sides { get; }
         internal string Describe() => Name();
      }

      public interface IMeasured { string Size(); }
      public interface IOtherMeasured { string Size(); }

      internal sealed class Circle : Shape, IMeasured
      {
         public override string Area() => CircleArea();
         public override string Name() => CircleName();
         public override int Sides => CircleSides();
         public string Size() => CircleSize();
         private string CircleArea() => "";
         private string CircleName() => "";
         private int CircleSides() => 0;
         private string CircleSize() => "";
      }

      public sealed class Square : Shape, IMeasured, IOtherMeasured
      {
         public override string Area() => "";
         public override string Name() => "";
         public override int Sides => 4;
         public string Size() => "";
      }

      public sealed class Triangle : Shape
      {
         public override string Area() => "";
         public override int Sides => 3;
      }

      public sealed class Ellipse : Shape
      {
         public override string Area() => "";
         public override string Name() => base.Name();
         public override int Sides => 0;
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run makes one call. The members that Square, Triangle and Ellipse declare, and IOtherMeasured.Size, are no
   /// members of Circle's hierarchy, so only a call that binds to a member of Shape or IMeasured counts.
   /// </summary>
   [Theory]
   [InlineData("public static string Run(Square square) => square.Area();", "CircleArea", false)]
   [InlineData("public static string Run(Shape shape) => shape.Area();", "CircleArea", true)]
   [InlineData("public static string Run(Square square) => square.Name();", "CircleName", false)]
   [InlineData("public static string Run(Triangle triangle) => triangle.Name();", "CircleName", true)]
   [InlineData("public static string Run(Shape shape) => shape.Name();", "CircleName", true)]
   [InlineData("public static string Run() => new Ellipse().Name();", "CircleName", false)]
   [InlineData("public static string Run(Shape shape) => shape.Describe();", "CircleName", true)]
   [InlineData("public static int Run(Square square) => square.Sides;", "CircleSides", false)]
   [InlineData("public static int Run(Shape shape) => shape.Sides;", "CircleSides", true)]
   [InlineData("public static string Run(IMeasured measured) => measured.Size();", "CircleSize", true)]
   [InlineData("public static string Run(IOtherMeasured measured) => measured.Size();", "CircleSize", false)]
   [InlineData("public static string Run(Square square) => square.Size();", "CircleSize", false)]
   [InlineData("public static Func<string> Run(Shape shape) => shape.Area;", "CircleArea", true)]
   [InlineData("public static Func<string> Run(Square square) => square.Area;", "CircleArea", false)]
   [InlineData("public static string Run<T>(T shape) where T : Shape => shape.Area();", "CircleArea", true)]
   [InlineData("public static string Run<T>(T measured) where T : IMeasured => measured.Size();", "CircleSize", true)]
   [InlineData("public static string Run<T>(T measured) where T : IOtherMeasured => measured.Size();", "CircleSize", false)]
   [InlineData("public static string Run(dynamic shape) => shape.Area();", "CircleArea", true)]
   public async Task IsUsed_DeclaredMemberCalledThroughBaseMember_CountsWhenFindCallersListsTheCall(
      string run, string memberName, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(DeclaredMembers.Replace("{{run}}", run), "Circle", memberName);

      Assert.Equal(expected, used);
   }

   /// <summary>
   /// Triangle does not override Name, so its call binds to Shape.Name, which find_callers lists for Circle.Name though
   /// no Triangle is a Circle. Nothing calls Area, Sides or Size.
   /// </summary>
   [Fact]
   public async Task FindUnused_OverrideCalledOnlyThroughBaseMemberOnValueOfAnotherType_IsNotReported()
   {
      var source = DeclaredMembers.Replace("{{run}}", "public static string Run(Triangle triangle) => triangle.Name();");

      var unused = await UsageAnalysisSource.FindUnusedAsync(source, "Circle");

      Assert.Equal(["Circle", "Circle.Sides", "Circle.Size", "Circle.CircleArea", "Circle.CircleSides", "Circle.CircleSize"], unused);
   }

   // Nothing creates DeadI or DeadB. LiveI and LiveB implement and override the same members as their siblings.
   private const string NamedBaseMembers = """
      using System;

      public interface IFi { void M(); }
      public abstract class BaseB { public abstract void M(); }

      internal sealed class DeadI : IFi { public void M() => Util.Only(); }
      internal sealed class DeadB : BaseB { public override void M() => Util.Only(); }
      public sealed class LiveI : IFi { public void M() { } }
      public sealed class LiveB : BaseB { public override void M() { } }
      internal static class Util { public static void Only() { } }

      {{use}}
      """;

   /// <summary>
   /// Live code names a member in a nameof or a cref. A name counts for an implementation or override only when it names
   /// a member that the implementation or override implements or overrides.
   /// </summary>
   [Theory]
   [InlineData("public static class Live { public static string Run() => nameof(IFi.M); }", "DeadI", true)]
   [InlineData("[Obsolete(nameof(IFi.M))] public static class Live { }", "DeadI", true)]
   [InlineData("public static class Live { /// <see cref=\"IFi.M\"/>\n public static void Run() { } }", "DeadI", true)]
   [InlineData("public static class Live { public static string Run() => nameof(BaseB.M); }", "DeadB", true)]
   [InlineData("[Obsolete(nameof(BaseB.M))] public static class Live { }", "DeadB", true)]
   [InlineData("public static class Live { /// <see cref=\"BaseB.M\"/>\n public static void Run() { } }", "DeadB", true)]
   [InlineData("public static class Live { public static void Run() { } }", "DeadI", false)]
   [InlineData("public static class Live { public static void Run() { } }", "DeadB", false)]
   [InlineData("public static class Live { public static string Run() => nameof(LiveI.M); }", "DeadI", false)]
   [InlineData("public static class Live { /// <see cref=\"LiveI.M\"/>\n public static void Run() { } }", "DeadI", false)]
   [InlineData("public static class Live { public static string Run() => nameof(LiveB.M); }", "DeadB", false)]
   [InlineData("public static class Live { /// <see cref=\"LiveB.M\"/>\n public static void Run() { } }", "DeadB", false)]
   public async Task IsUsed_ImplementationWhoseBaseMemberIsNamed_CountsANameofOrCref(string use, string typeName, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(NamedBaseMembers.Replace("{{use}}", use), typeName, "M");

      Assert.Equal(expected, used);
   }

   /// <summary>
   /// Live code names only LiveI.M and LiveB.M, so nothing that runs calls Util.Only.
   /// </summary>
   [Fact]
   public async Task IsUsed_MethodCalledOnlyByImplementationsWhoseSiblingIsNamed_IsNotCounted()
   {
      var used = await UsageAnalysisSource.IsUsedAsync(
         NamedBaseMembers.Replace("{{use}}", "public static class Live { public static string Run() => nameof(LiveI.M) + nameof(LiveB.M); }"),
         "Util",
         "Only");

      Assert.False(used);
   }

   // Nothing creates DeadDisposable, so only code that names a member it overrides or implements can mention it.
   private const string NamedMetadataMembers = """
      using System;

      internal sealed class DeadDisposable : IDisposable
      {
         public void Dispose() { }
         public override string ToString() => "";
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live code names IDisposable.Dispose or object.ToString, which DeadDisposable implements and overrides.
   /// </summary>
   [Theory]
   [InlineData("public static string Run() => nameof(IDisposable.Dispose);", "Dispose")]
   [InlineData("public static string Run() => nameof(object.ToString);", "ToString")]
   [InlineData("/// <see cref=\"object.ToString\"/>\n public static void Run() { }", "ToString")]
   public async Task IsUsed_ImplementationWhoseMetadataBaseMemberIsNamed_CountsANameofOrCref(string run, string memberName)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(NamedMetadataMembers.Replace("{{run}}", run), "DeadDisposable", memberName);

      Assert.True(used);
   }

   // Nothing creates Bell, so only a subscription through a base or interface event can run its add accessor.
   private const string OverrideEvents = """
      using System;

      public interface ISignal { event EventHandler? Raised; }

      public class Signal : ISignal
      {
         public virtual event EventHandler? Raised;
      }

      internal sealed class Bell : Signal
      {
         public override event EventHandler? Raised { add => Rung(); remove { } }
         private void Rung() { }
      }

      public sealed class Horn : Signal { }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run makes one subscription. Horn does not override Raised, so its subscription binds to Signal.Raised.
   /// </summary>
   [Theory]
   [InlineData("public static void Run(Signal signal, EventHandler handler) => signal.Raised += handler;", true)]
   [InlineData("public static void Run<T>(T signal, EventHandler handler) where T : Signal => signal.Raised += handler;", true)]
   [InlineData("public static void Run(ISignal signal, EventHandler handler) => signal.Raised += handler;", true)]
   [InlineData("public static void Run(Horn horn, EventHandler handler) => horn.Raised += handler;", true)]
   public async Task IsUsed_OverrideEventSubscribedThroughBaseEvent_CountsWhenFindCallersListsTheSubscription(string run, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(OverrideEvents.Replace("{{run}}", run), "Bell", "Rung");

      Assert.Equal(expected, used);
   }

   // Nothing creates Pool, and Pool.Dispose overrides PoolBase.Dispose and implements IDisposable.Dispose.
   private const string InterfaceOfAnOverride = """
      using System;

      public class PoolBase { public virtual void Dispose() { } }

      public sealed class Pool : PoolBase, IDisposable { public override void Dispose() { } }

      public sealed class Handle : IDisposable { public void Dispose() { } }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run makes at most one using. A using that can run Pool.Dispose counts for PoolBase.Dispose, as a call bound to
   /// Pool.Dispose does. Handle.Dispose is no member of the hierarchy of PoolBase.Dispose.
   /// </summary>
   [Theory]
   [InlineData("public static void Run(IDisposable resource) { using (resource) { } }", true)]
   [InlineData("public static void Run(Pool pool) { using (pool) { } }", true)]
   [InlineData("public static void Run(Handle handle) { using (handle) { } }", false)]
   [InlineData("public static void Run() { }", false)]
   public async Task IsUsed_BaseMemberWhoseOverrideImplementsAnInterface_CountsAUsingThatCanRunTheOverride(string run, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(InterfaceOfAnOverride.Replace("{{run}}", run), "PoolBase", "Dispose");

      Assert.Equal(expected, used);
   }

   // Nothing creates DeadRef, so only a call through IDisposable, IEnumerator or IHasEvent can run its members.
   private const string RefStructMembers = """
      using System;
      using System.Collections;

      public interface IHasEvent { event Action E; }

      internal ref struct DeadRef : IDisposable, IEnumerator, IHasEvent
      {
         public object Current => 0;
         public bool MoveNext() => Stepped();
         public void Reset() { }
         public void Dispose() => Released();
         public event Action E { add => Subscribed(); remove { } }
         private bool Stepped() => false;
         private void Released() { }
         private void Subscribed() { }
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run makes the calls of one using or foreach. A ref struct converts to no interface, but each call binds to an
   /// interface member that DeadRef implements.
   /// </summary>
   [Theory]
   [InlineData("public static void Run(IDisposable value) { using (value) { } }", "Released", true)]
   [InlineData("public static void Run(IEnumerable values) { foreach (var value in values) { } }", "Stepped", true)]
   [InlineData("public static void Run<T>(T value) where T : IDisposable { using (value) { } }", "Released", true)]
   [InlineData("public static void Run<T>(T value) where T : IDisposable, allows ref struct { using (value) { } }", "Released", true)]
   public async Task IsUsed_RefStructMemberCalledByAnInsertedCall_CountsThroughTheInterfaceMember(
      string run, string memberName, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(RefStructMembers.Replace("{{run}}", run), "DeadRef", memberName);

      Assert.Equal(expected, used);
   }

   /// <summary>
   /// Live.Run names the member it calls. A ref struct converts to no interface, but each call binds to an interface
   /// member that DeadRef implements.
   /// </summary>
   [Theory]
   [InlineData("public static void Run(IDisposable value) => value.Dispose();", "Released", true)]
   [InlineData("public static void Run(IDisposable? value) => value?.Dispose();", "Released", true)]
   [InlineData("public static bool Run(IEnumerator value) => value.MoveNext();", "Stepped", true)]
   [InlineData("public static void Run<T>(T value) where T : IDisposable => value.Dispose();", "Released", true)]
   [InlineData("public static void Run<T>(T value) where T : IDisposable, allows ref struct => value.Dispose();", "Released", true)]
   [InlineData("public static bool Run<T>(T value) where T : IEnumerator, allows ref struct => value.MoveNext();", "Stepped", true)]
   [InlineData("public static void Run(IHasEvent value, Action handler) => value.E += handler;", "Subscribed", true)]
   [InlineData("public static void Run<T>(T value, Action handler) where T : IHasEvent, allows ref struct => value.E += handler;", "Subscribed", true)]
   public async Task IsUsed_RefStructMemberCalledExplicitly_CountsThroughTheInterfaceMember(
      string run, string memberName, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(RefStructMembers.Replace("{{run}}", run), "DeadRef", memberName);

      Assert.Equal(expected, used);
   }

   // Only a live MakeRef call uses DeadRef, which counts its ToString override as used.
   private const string RefStructFormatters = """
      using System;

      public interface IHandle { }

      internal ref struct DeadRef : IHandle
      {
         public override string ToString() => RefPrinted();
         private string RefPrinted() => "dead";
      }

      internal ref struct DeadRefFormattable : IFormattable
      {
         public string ToString(string? format, IFormatProvider? provider) => RefFormatted();
         private string RefFormatted() => "dead";
      }

      public static class Live
      {
         {{run}}
         private static DeadRef MakeRef() => default;
      }
      """;

   /// <summary>
   /// Live.Run formats a value, calls a ToString or uses DeadRef. A format makes no call that find_callers lists.
   /// </summary>
   [Theory]
   [InlineData("public static string Run(object o) => $\"{o}\";", "DeadRef", "RefPrinted", false)]
   [InlineData("public static string? Run(object o) => o.ToString();", "DeadRef", "RefPrinted", true)]
   [InlineData("public static string Run(IHandle h) => $\"{h}\";", "DeadRef", "RefPrinted", false)]
   [InlineData("public static string? Run(IHandle h) => h.ToString();", "DeadRef", "RefPrinted", true)]
   [InlineData("public static string Run() => MakeRef().ToString();", "DeadRef", "RefPrinted", true)]
   [InlineData("public static string Run() => Hand(MakeRef()); private static string Hand<T>(T value) where T : allows ref struct => string.Create(1, value, static (span, state) => { });", "DeadRef", "RefPrinted", true)]
   [InlineData("public static string Run() => string.Create(1, MakeRef(), static (span, state) => { });", "DeadRef", "RefPrinted", true)]
   [InlineData("public static string Run(IFormattable f) => $\"{f}\";", "DeadRefFormattable", "RefFormatted", false)]
   [InlineData("public static string Run(IFormattable f) => f.ToString(null, null);", "DeadRefFormattable", "RefFormatted", true)]
   [InlineData("public static string Run<T>(T value) where T : IFormattable => value.ToString(null, null);", "DeadRefFormattable", "RefFormatted", true)]
   [InlineData("public static string Run<T>(T value) where T : IFormattable, allows ref struct => value.ToString(null, null);", "DeadRefFormattable", "RefFormatted", true)]
   public async Task IsUsed_FormatterOfRefStruct_CountsWrittenCallsAndUsesOfTheType(
      string run, string typeName, string memberName, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(RefStructFormatters.Replace("{{run}}", run), typeName, memberName);

      Assert.Equal(expected, used);
   }

   /// <summary>
   /// Live formats only object values, which never hold a ref struct.
   /// </summary>
   [Fact]
   public async Task FindUnused_FormatThroughObject_ReportsRefStructFormatters()
   {
      var unused = await UsageAnalysisSource.FindUnusedAsync(
         RefStructFormatters.Replace("{{run}}", "public static string Run(object o) => $\"{o}\";"),
         "DeadRef",
         "DeadRefFormattable");

      Assert.Equivalent(
         new[]
         {
            "DeadRef",
            "DeadRef.RefPrinted",
            "DeadRefFormattable",
            "DeadRefFormattable.ToString",
            "DeadRefFormattable.RefFormatted",
         },
         unused,
         strict: true);
   }

   // Nothing creates the internal types. Only DeadRef's own Equals reads Compared, and no code reads Hidden.
   private const string RefStructCompared = """
      using System;
      using System.Collections.Generic;

      public interface IFoo { }

      internal ref struct DeadRef : IFoo, IEquatable<DeadRef>
      {
         public int Compared;
         public int Hidden;
         public bool Equals(DeadRef other) => Compared == other.Compared;
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run compares or hashes a value. A call of IEquatable.Equals counts for DeadRef's Equals whatever its
   /// receiver, as find_callers lists it.
   /// </summary>
   [Theory]
   [InlineData("public static bool Run(object a, object b) => a.Equals(b);", "Hidden", false)]
   [InlineData("public static bool Run(IFoo a, IFoo b) => a.Equals(b);", "Hidden", false)]
   [InlineData("public static int Run(ValueType v) => v.GetHashCode();", "Hidden", false)]
   [InlineData("public static int Run<T>(T a) where T : IFoo => a.GetHashCode();", "Hidden", false)]
   [InlineData("public static bool Run(List<object> values, object o) => values.Contains(o);", "Hidden", false)]
   [InlineData("public static bool Run<T>(T a, T b) where T : IEquatable<T>, allows ref struct => a.Equals(b);", "Compared", true)]
   [InlineData("public static bool Run<T>(T a, T b) where T : IEquatable<T>, allows ref struct => a.Equals(b);", "Hidden", false)]
   [InlineData("public static bool Run<T>(T a, T b) where T : IEquatable<T> => a.Equals(b);", "Compared", true)]
   [InlineData("public static bool Run() => Make().Equals(Make()); private static DeadRef Make() => default;", "Compared", true)]
   [InlineData("public static bool Run() => Make().Equals(Make()); private static DeadRef Make() => default;", "Hidden", false)]
   public async Task IsUsed_FieldOfRefStruct_CountsOnlyWhereItsOwnCodeReadsIt(string run, string memberName, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(RefStructCompared.Replace("{{run}}", run), "DeadRef", memberName);

      Assert.Equal(expected, used);
   }

   // Nothing creates DeadRefList or DeadList, so only an access through IReadOnlyList can run their indexers.
   private const string IndexerMembers = """
      using System.Collections;
      using System.Collections.Generic;

      public interface IOtherList : IReadOnlyList<int> { }

      internal ref struct DeadRefList : IReadOnlyList<int>
      {
         public int this[int index] => RefRead();
         public int Count => 0;
         public IEnumerator<int> GetEnumerator() => throw new System.NotSupportedException();
         IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
         private int RefRead() => 0;
      }

      internal sealed class DeadList : IReadOnlyList<int>
      {
         public int this[int index] => Read();
         public int Count => 0;
         public IEnumerator<int> GetEnumerator() => throw new System.NotSupportedException();
         IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
         private int Read() => 0;
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run reads an element through IReadOnlyList, or after a <c>?</c>, which find-references reports apart from
   /// other accesses. IOtherList holds neither type, but its indexer is the one of IReadOnlyList.
   /// </summary>
   [Theory]
   [InlineData("public static int Run(IReadOnlyList<int> values) => values[0];", "DeadRefList", "RefRead", true)]
   [InlineData("public static int? Run(IReadOnlyList<int>? values) => values?[0];", "DeadRefList", "RefRead", true)]
   [InlineData("public static int Run<T>(T values) where T : IReadOnlyList<int>, allows ref struct => values[0];", "DeadRefList", "RefRead", true)]
   [InlineData("public static int Run(IReadOnlyList<int> values) => values[0];", "DeadList", "Read", true)]
   [InlineData("public static int? Run(IReadOnlyList<int>? values) => values?[0];", "DeadList", "Read", true)]
   [InlineData("public static int Run(IOtherList values) => values[0];", "DeadList", "Read", true)]
   [InlineData("public static int? Run(IOtherList? values) => values?[0];", "DeadList", "Read", true)]
   public async Task IsUsed_IndexerReadThroughAnInterface_CountsWhateverTheReceiver(
      string run, string typeName, string memberName, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(IndexerMembers.Replace("{{run}}", run), typeName, memberName);

      Assert.Equal(expected, used);
   }

   // Nothing creates DeadPair or DeadPairLike, so only a deconstruction through Pair or IPairLike can run their
   // Deconstruct.
   private const string Deconstructions = """
      using System;
      using System.Collections.Generic;

      public class Pair
      {
         public virtual void Deconstruct(out int first, out int second) => (first, second) = (0, 0);
      }

      public sealed class OtherPair : Pair { }

      internal sealed class DeadPair : Pair
      {
         public override void Deconstruct(out int first, out int second) => (first, second) = (Split(), 0);
         private int Split() => 0;
      }

      public interface IPairLike
      {
         void Deconstruct(out int first, out int second);
      }

      internal sealed class DeadPairLike : IPairLike
      {
         public void Deconstruct(out int first, out int second) => (first, second) = (Joined(), 0);
         private int Joined() => 0;
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run deconstructs a Pair or an IPairLike that a tuple holds, so the nested Deconstruct is made on the
   /// tuple element. OtherPair does not override Deconstruct, so its deconstruction binds to Pair.Deconstruct.
   /// </summary>
   [Theory]
   [InlineData("public static int Run(Pair pair) { var ((a, b), c) = (pair, 1); return a; }", "DeadPair", "Split", true)]
   [InlineData("public static int Run(Pair pair) { int a, b, c; ((a, b), c) = (pair, 1); return a; }", "DeadPair", "Split", true)]
   [InlineData("public static int Run(Func<(Pair, int)> make) { var ((a, b), c) = make(); return a; }", "DeadPair", "Split", true)]
   [InlineData("public static int Run(List<(Pair, int)> pairs) { foreach (var ((a, b), c) in pairs) return a; return 0; }", "DeadPair", "Split", true)]
   [InlineData("public static int Run(ValueTuple<int, (Pair Left, int Right)> t) { var (c, ((a, b), d)) = t; return a; }", "DeadPair", "Split", true)]
   [InlineData("public static int Run(OtherPair pair) { var ((a, b), c) = (pair, 1); return a; }", "DeadPair", "Split", true)]
   [InlineData("public static int Run(IPairLike pair) { var ((a, b), c) = (pair, 1); return a; }", "DeadPairLike", "Joined", true)]
   public async Task IsUsed_DeconstructOfTupleElement_CountsThroughTheBaseMember(
      string run, string typeName, string memberName, bool expected)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(Deconstructions.Replace("{{run}}", run), typeName, memberName);

      Assert.Equal(expected, used);
   }
}
