namespace CoreTestProject.ReferenceParity;

// RoslynReferenceParityTests searches for the references of every member in this file and in Calls/RoslynCallerParity.cs.
// RrpUses holds most references.

public sealed record RrpLabel(string Text)
{
   public int Width { get; init; }

   public override string ToString() => Text;
}

public sealed record RrpNote(string Text);

public sealed class RrpTag
{
   public override string ToString() => "tag";
}

public class RrpPoolBase
{
   public void Dispose() { }
}

// RrpPool maps IDisposable.Dispose to the Dispose it inherits.
public sealed class RrpPool : RrpPoolBase, IDisposable
{
}

public sealed class RrpHandle : IDisposable
{
   public void Dispose() { }
}

public interface IRrpSensor
{
   int Reading { get; set; }

   event EventHandler? Tripped;

   string this[string key] { get; }

   void Reset();
}

public class RrpSensor : IRrpSensor
{
   public virtual int Reading { get; set; }

   public event EventHandler? Tripped;

   public string this[string key] { get => key; }

   public virtual void Reset() => Tripped?.Invoke(this, EventArgs.Empty);
}

public class RrpCalibratedSensor : RrpSensor
{
   public override int Reading { get => base.Reading; set => base.Reading = value; }

   public override void Reset() => base.Reset();
}

public sealed class RrpPreciseSensor : RrpCalibratedSensor
{
   public override int Reading { get; set; }

   public override void Reset() { }
}

// The explicit implementations map IRrpSensor, so the public Reset implements no interface member.
public sealed class RrpProbe : IRrpSensor
{
   int IRrpSensor.Reading { get => 0; set { } }

   event EventHandler? IRrpSensor.Tripped { add { } remove { } }

   string IRrpSensor.this[string key] { get => key; }

   void IRrpSensor.Reset() { }

   public void Reset() { }
}

public sealed class RrpShadowSensor : RrpSensor
{
   public new int Reading { get; set; }

   public new event EventHandler? Tripped { add { } remove { } }
}

// RrpReplacedSensor.Reset hides RrpSensor.Reset and implements IRrpSensor.Reset again.
public sealed class RrpReplacedSensor : RrpSensor, IRrpSensor
{
   public new void Reset() { }
}

public interface IRrpSlot<T>
{
   T Value { get; set; }
}

public sealed class RrpSlot<T>(T value) : IRrpSlot<T>
{
   public T Value { get; set; } = value;

   public U Swap<U>(U other) => other;
}

public sealed class RrpNumberSlot : IRrpSlot<int>
{
   public int Value { get; set; }
}

public class RrpMeter
{
   public RrpMeter() : this(0) { }

   public RrpMeter(int start) => Start = start;

   public int Start { get; }
}

public sealed class RrpGauge : RrpMeter
{
   public RrpGauge() : base(5) { }
}

public sealed class RrpDial(int start) : RrpMeter(start);

[AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
public sealed class RrpMarkAttribute : Attribute
{
   public RrpMarkAttribute() { }

   public RrpMarkAttribute(string note) => Note = note;

   public string? Note { get; }

   public int Level { get; set; }
}

public readonly struct RrpAmount(int value)
{
   public int Value { get; } = value;

   public static RrpAmount operator +(RrpAmount left, RrpAmount right) => new(left.Value + right.Value);

   public static implicit operator int(RrpAmount amount) => amount.Value;
}

public static class RrpExtensions
{
   public static int Doubled(this RrpSensor sensor) => sensor.Reading * 2;

   public static void Deconstruct(this RrpMeter meter, out int start, out int twice) => (start, twice) = (meter.Start, meter.Start * 2);

   public static IEnumerator<int> GetEnumerator(this RrpMeter meter) => Enumerable.Repeat(meter.Start, 2).GetEnumerator();

   extension(RrpSensor sensor)
   {
      public int Tripled() => sensor.Reading * 3;

      public int Half { get => sensor.Reading / 2; }
   }
}

public static class RrpRegistry
{
   public static int Count { get; set; }

   public static event Action? Changed;

   public static void Notify() => Changed?.Invoke();
}

/// <summary>Holds the uses of the members above, and a reference to <see cref="RrpSensor.Reset"/>.</summary>
public static class RrpUses
{
   public static string Labels(RrpLabel label, RrpNote note, RrpTag tag) =>
      label.ToString() + note.ToString() + tag.ToString() + ((object)label).ToString() + (label with { Width = 2 }).Width;

   public static void Pools(RrpPoolBase poolBase, RrpPool pool, IDisposable resource, RrpHandle handle)
   {
      poolBase.Dispose();
      pool.Dispose();
      using (resource)
      {
      }

      using (pool)
      {
      }

      using (handle)
      {
      }

      ((IDisposable)handle).Dispose();
   }

   public static int Sensors(IRrpSensor sensor, RrpSensor concrete, RrpCalibratedSensor calibrated, RrpPreciseSensor precise, EventHandler handler)
   {
      sensor.Reading = sensor.Reading + 1;
      sensor.Tripped += handler;
      sensor.Tripped -= handler;
      sensor.Reset();
      concrete.Reading++;
      concrete.Tripped += handler;
      concrete.Reset();
      calibrated.Reading += 2;
      calibrated.Reset();
      precise.Reset();
      Action reset = concrete.Reset;
      reset();
      return precise.Reading + sensor["a"].Length + concrete["b"].Length + nameof(RrpSensor.Reading).Length;
   }

   public static int OtherSensors(RrpProbe probe, RrpShadowSensor shadow, RrpReplacedSensor replaced, EventHandler handler)
   {
      probe.Reset();
      ((IRrpSensor)probe).Reset();
      shadow.Reading = shadow.Reading + 1;
      shadow.Tripped += handler;
      shadow.Tripped -= handler;
      replaced.Reset();
      ((RrpSensor)replaced).Reset();
      return shadow.Reading;
   }

   public static int Slots(IRrpSlot<int> numbers, IRrpSlot<string> texts, RrpSlot<int> slot, RrpNumberSlot numberSlot)
   {
      numbers.Value = slot.Value + numberSlot.Value;
      texts.Value = slot.Swap("one");
      return slot.Swap(numbers.Value);
   }

   public static RrpMeter[] Meters()
   {
      RrpMeter meter = new(3);
      return [meter, new RrpMeter(), new RrpMeter(1), new RrpGauge(), new RrpDial(2)];
   }

   [RrpMark(Level = 1)]
   [RrpMark("note")]
   public static int Marked() => new RrpMarkAttribute { Level = 2 }.Level;

   public static int Amounts(RrpAmount first, RrpAmount second)
   {
      var sum = first + second;
      sum += first;
      int total = sum;
      return total + (int)second;
   }

   public static int Extensions(RrpSensor sensor, RrpMeter meter)
   {
      var (start, twice) = meter;
      Func<int> doubled = sensor.Doubled;
      RrpRegistry.Count++;
      RrpRegistry.Changed += RrpRegistry.Notify;
      return sensor.Doubled() + RrpExtensions.Doubled(sensor) + sensor.Tripled() + sensor.Half + start + twice + doubled()
         + (meter is (1, 2) ? 1 : 0) + RrpRegistry.Count;
   }

   public static int Shapes(RrpMeter[] meters, RrpMeter meter, IRrpSensor? sensor)
   {
      var total = 0;
      foreach (var (start, twice) in meters)
         total += start + twice;
      foreach (var value in meter)
         total += value;
      return total + (sensor?["c"].Length ?? 0) + (sensor is { Reading: 1 } ? 1 : 0) + meter switch { (0, _) => 1, _ => 0 };
   }
}
