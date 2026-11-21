using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers which formats of a value make find_unused_code count the members that a record's generated ToString reads,
/// by the static type of the formatted value, and checks that a hand-written ToString counts for the same formats.
/// </summary>
public class UsageAnalysisRecordFormattingTests
{
   // Nothing creates the internal records, as when reflection creates them, so only a format of a value can run their
   // printing. Live.Run is public, so it runs.
   private const string Records = """
      using System;
      using System.Collections.Generic;
      using System.Text;

      public record BaseNote(string Label);
      public record OtherNote(string Label);
      public interface INote { }
      public interface IUnrelated { }

      internal sealed record DeadNote(string Text) : BaseNote("dead"), INote;

      internal sealed record HandNote(string Text) : BaseNote("hand"), INote
      {
         public override string ToString() => Printed();
         private string Printed() => "hand";
      }

      internal sealed record HandPrintedNote(string Text, int At)
      {
         private bool PrintMembers(StringBuilder builder)
         {
            builder.Append(Text);
            return true;
         }
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run formats one value. DeadNote.Text is read by the generated ToString and HandNote.Printed by a
   /// hand-written one, so both count for the same formats. See UsageAnalysis.GetFormattedTypes and UsageAnalysis.GetToStringReceiverTypes.
   /// </summary>
   [Theory]
   [InlineData("public static string Run(object o) => $\"{o}\";", true)]
   [InlineData("public static string Run(dynamic d) => $\"{d}\";", true)]
   [InlineData("public static void Run(object o) => Console.WriteLine(o);", true)]
   [InlineData("public static string Run(object o) => string.Format(\"{0}\", o);", true)]
   [InlineData("public static string Run(object o) => string.Format(\"{0}{1}{2}{3}\", o, o, o, o);", true)]
   [InlineData("public static string Run(object o) => \"note \" + o;", true)]
   [InlineData("public static string Run(object o) { var s = \"\"; s += o; return s; }", true)]
   [InlineData("public static string Run(object o, StringBuilder b) => b.Append(o).ToString();", true)]
   [InlineData("public static string Run(object o) => string.Concat(o, o);", true)]
   [InlineData("public static string Run(List<object> values) => string.Join(\", \", values);", true)]
   [InlineData("public static void Run(List<object> values) => values.ForEach(Console.WriteLine);", true)]
   [InlineData("public static void Run(object o) { Action<object> write = Console.WriteLine; write(o); }", true)]
   [InlineData("public static void Run(dynamic d, object o) => d.Value = o;", true)]
   [InlineData("public static string Run<T>(T value) => $\"{value}\";", true)]
   [InlineData("public static string Run(object o) => Print(o); private static string Print<T>(T value) => $\"{value}\";", true)]
   [InlineData("public static string? Run(object o) => o.ToString();", true)]
   [InlineData("public static Func<string?> Run(object o) => o.ToString;", true)]
   [InlineData("public sealed class Shown { public override string ToString() => base.ToString(); }", false)]
   [InlineData("public static string Run(IEquatable<BaseNote> e) => $\"{e}\";", true)]
   [InlineData("public static string Run(IEquatable<int> e) => $\"{e}\";", false)]
   [InlineData("public static string Run(IEquatable<OtherNote> e) => $\"{e}\";", false)]
   [InlineData("public static string Run<T>(IEquatable<T> e) => $\"{e}\";", true)]
   [InlineData("public static string Run(BaseNote n) => $\"{n}\";", true)]
   [InlineData("public static string Run(INote n) => $\"{n}\";", true)]
   [InlineData("public static string Run(OtherNote n) => $\"{n}\";", false)]
   [InlineData("public static string Run(IUnrelated u) => $\"{u}\";", false)]
   [InlineData("public static string Run(ValueType v) => $\"{v}\";", true)]
   [InlineData("public static string Run(IComparable c) => $\"{c}\";", true)]
   [InlineData("public static string? Run(System.Runtime.CompilerServices.ITuple t) => t.ToString();", true)]
   [InlineData("public static string Run(System.Collections.IStructuralEquatable s) => $\"{s}\";", true)]
   [InlineData("public static string Run(System.Collections.IStructuralComparable s) => $\"{s}\";", true)]
   [InlineData("public static string Run<T>(T value) where T : IComparable => $\"{value}\";", true)]
   [InlineData("public static string Run<T>(T value) where T : struct, IComparable => $\"{value}\";", true)]
   [InlineData("public static string Run<T>(T value) where T : unmanaged, IComparable => $\"{value}\";", false)]
   [InlineData("public static string Run<T>(T value) where T : unmanaged, System.Collections.IStructuralEquatable => $\"{value}\";", false)]
   [InlineData("public static string Run<T>(T value) where T : struct => $\"{value}\";", true)]
   [InlineData("public static string Run<T>(T value) where T : unmanaged => $\"{value}\";", false)]
   [InlineData("public static string Run(object o) => Print(ValueTuple.Create(o)); private static string Print<T>(T value) where T : struct => $\"{value}\";", true)]
   [InlineData("public static string Run(int n) => Print(n); private static string Print<T>(T value) where T : struct => $\"{value}\";", false)]
   [InlineData("public static string Run(int n, string s) => $\"{n}{s}\";", false)]
   [InlineData("public static int Run(object o) => Keep(o); private static int Keep(object o) => 0;", false)]
   [InlineData("public static void Run(List<object> values, object o) => values.Add(o);", false)]
   public async Task IsUsed_PrintedMemberOfValueFormattedThroughStaticType_CountsAsHandWrittenToStringDoes(string run, bool expected)
   {
      var source = Records.Replace("{{run}}", run);

      var printed = await UsageAnalysisSource.IsUsedAsync(source, "DeadNote", "Text");
      var handWritten = await UsageAnalysisSource.IsUsedAsync(source, "HandNote", "Printed");

      Assert.Equal((expected, expected), (printed, handWritten));
   }

   /// <summary>
   /// Nothing formats a value of object, dynamic or an open type parameter here, so each record's printing runs only
   /// where code formats the record or hands it on. Only InterpolatedNote is formatted. The other records travel as
   /// their own types, through a source generic type or interface that stores them, or as an interface that nothing
   /// formats, and only code that never runs formats UnreachedNote.
   /// </summary>
   [Fact]
   public async Task FindUnused_RecordsThatNoCodeFormats_ReportsTheirPrintedMembers()
   {
      var unused = await UsageAnalysisSource.FindUnusedAsync(
         """
         using System;
         using System.Collections.Generic;

         internal sealed record InterpolatedNote(string Text);
         internal sealed record StoredNote(string Text);
         internal sealed record TypedGroupNote(string Text);
         internal sealed record BoxedOnlyNote(string Text);
         internal sealed record EnumeratedOnlyNote(string Text);
         internal sealed record InterfaceStoredNote(string Text);
         internal interface IKeptNote;
         internal sealed record KeptInterfaceNote(string Text) : IKeptNote;
         internal sealed record UnreachedNote(string Text);

         internal sealed class Box<T>
         {
            private T? _value;

            public Box<T> Put(T value)
            {
               _value = value;
               return this;
            }

            public T? Get() => _value;
         }

         internal interface IStore<T>
         {
            void Put(T value);

            T? Get();
         }

         internal sealed class MemoryStore<T> : IStore<T>
         {
            private T? _value;

            public void Put(T value) => _value = value;

            public T? Get() => _value;
         }

         internal sealed class StoreConsumer(IStore<InterfaceStoredNote> store)
         {
            public int Run()
            {
               store.Put(new("c"));
               return store.Get() is null ? 0 : 1;
            }
         }

         internal static class UnreachedFormatting
         {
            internal static string Format() => $"{new UnreachedNote("v")}";
         }

         public static class Live
         {
            public static int Run()
            {
               var count = $"{new InterpolatedNote("a")}".Length;

               var stored = new List<StoredNote> { new("b") };
               count += Read(stored[0]);

               Action<TypedGroupNote> typedGroup = Take;
               typedGroup(new TypedGroupNote("c"));

               count += new Box<BoxedOnlyNote>().Put(new BoxedOnlyNote("d")).Get() is null ? 0 : 1;

               IEnumerable<EnumeratedOnlyNote> notes = new List<EnumeratedOnlyNote> { new("e") };
               Action<EnumeratedOnlyNote> take = Take;
               foreach (var note in notes)
                  take(note);

               IStore<InterfaceStoredNote> store = new MemoryStore<InterfaceStoredNote>();
               count += new StoreConsumer(store).Run();

               var kept = (IKeptNote?)Activator.CreateInstance(typeof(KeptInterfaceNote), "f");
               return count + (kept is null ? 0 : 1);
            }

            private static int Read(StoredNote note) => note is null ? 0 : 1;

            private static void Take(TypedGroupNote note) => Console.WriteLine(note is null ? 0 : 1);

            private static void Take(EnumeratedOnlyNote note) => Console.WriteLine(note is null ? 0 : 1);
         }
         """,
         "InterpolatedNote",
         "StoredNote",
         "TypedGroupNote",
         "BoxedOnlyNote",
         "EnumeratedOnlyNote",
         "InterfaceStoredNote",
         "KeptInterfaceNote",
         "UnreachedNote");

      Assert.Equivalent(
         new[]
         {
            "StoredNote.Text",
            "TypedGroupNote.Text",
            "BoxedOnlyNote.Text",
            "EnumeratedOnlyNote.Text",
            "InterfaceStoredNote.Text",
            "KeptInterfaceNote.Text",
            "UnreachedNote",
            "UnreachedNote.Text",
         },
         unused,
         strict: true);
   }

   /// <summary>
   /// IComparable is contravariant, so a value of IComparable of LeafNote can be a ComparedNote, which compares
   /// BaseNote values.
   /// </summary>
   [Fact]
   public async Task IsUsed_RecordFormattedThroughContravariantInterface_CountsPrintedMember()
   {
      var used = await UsageAnalysisSource.IsUsedAsync(
         """
         using System;

         public record BaseNote(string Label);
         public sealed record LeafNote(string Text) : BaseNote("leaf");

         internal sealed record ComparedNote(string Text) : BaseNote("compared"), IComparable<BaseNote>
         {
            public int CompareTo(BaseNote? other) => 0;
         }

         public static class Live
         {
            public static string Run(IComparable<LeafNote> c) => $"{c}";
         }
         """,
         "ComparedNote",
         "Text");

      Assert.True(used);
   }

   /// <summary>
   /// The type argument of the formatted interface mentions a type parameter, so the format has the key of the
   /// interface's definition, which the record's IEquatable of List of int also has.
   /// </summary>
   [Fact]
   public async Task IsUsed_RecordFormattedThroughInterfaceOfOpenConstruction_CountsPrintedMember()
   {
      var used = await UsageAnalysisSource.IsUsedAsync(
         """
         using System;
         using System.Collections.Generic;

         internal sealed record ListNote(string Text) : IEquatable<List<int>>
         {
            public bool Equals(List<int>? other) => false;
         }

         public static class Live
         {
            public static string Run(IEquatable<List<int>> e) => Print(e);

            private static string Print<T>(IEquatable<List<T>> e) => $"{e}";
         }
         """,
         "ListNote",
         "Text");

      Assert.True(used);
   }

   /// <summary>
   /// Nothing constructs the generic record, so a format of IEquatable of int can hold it only as an IEquatable of T.
   /// </summary>
   [Fact]
   public async Task IsUsed_GenericRecordFormattedThroughClosedConstructionOfItsInterface_CountsPrintedMember()
   {
      var used = await UsageAnalysisSource.IsUsedAsync(
         """
         using System;

         internal sealed record EquatableNote<T>(string Text) : IEquatable<T>
         {
            public bool Equals(T? other) => false;
         }

         public static class Live
         {
            public static string Run(IEquatable<int> e) => $"{e}";
         }
         """,
         "EquatableNote`1",
         "Text");

      Assert.True(used);
   }

   /// <summary>
   /// The source has no hand-written formatter, so only the record makes the analysis index the format of object.
   /// </summary>
   [Fact]
   public async Task IsUsed_RecordFormattedAsObjectWithoutHandWrittenFormatter_CountsPrintedMember()
   {
      var used = await UsageAnalysisSource.IsUsedAsync(
         """
         internal sealed record DeadNote(string Text);

         public static class Live
         {
            public static string Run(object o) => $"{o}";
         }
         """,
         "DeadNote",
         "Text");

      Assert.True(used);
   }

   /// <summary>
   /// Live formats only values typed as object, so every ToString runs while nothing names the records.
   /// </summary>
   [Fact]
   public async Task FindUnused_FormatOfObject_ReportsTypesAndWhatNoToStringPrints()
   {
      var unused = await UsageAnalysisSource.FindUnusedAsync(
         Records.Replace("{{run}}", "public static string Run(object o) => $\"{o}\";"),
         "DeadNote",
         "HandNote",
         "HandPrintedNote");

      Assert.Equivalent(
         new[]
         {
            "DeadNote",
            "HandNote",
            "HandNote.Text",
            "HandPrintedNote",
            "HandPrintedNote.At",
         },
         unused,
         strict: true);
   }
}
