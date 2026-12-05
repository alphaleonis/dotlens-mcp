using DotLens.Infrastructure;
using DotLens.Tests.Analysis;
using DotLens.Tools.Analysis;
using DotLens.Tools.Shared;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers how find_unused_code counts the members that a record's generated ToString, Equals and GetHashCode read:
/// as used whenever the record is used.
/// </summary>
public class UnusedCodeRecordTests : IClassFixture<UnusedCodeFixtureWorkspace>
{
   private readonly UnusedCodeFixtureWorkspace _fixture;

   public UnusedCodeRecordTests(UnusedCodeFixtureWorkspace fixture)
   {
      _fixture = fixture;
   }

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   /// <summary>
   /// A test method creates each Used record, and nothing names UnusedNote. Only generated code reads the members
   /// that are not reported. The members that are reported are read by no generated code: static, private and
   /// non-printed members without a backing field, a field that hand-written Equals and GetHashCode skip, and a
   /// property that a hand-written PrintMembers skips.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_MembersReadByGeneratedRecordCode_ReportsOnlyThoseNoGeneratedCodeReadsOrOfUnusedRecords()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var result = await tool.FindUnusedCodeAsync(
         includeInternal: true, verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

      Assert.Equivalent(
         new[]
         {
            (typeof(PropertySymbolResponse), "Private", 33),
            (typeof(PropertySymbolResponse), "Shared", 35),
            (typeof(PropertySymbolResponse), "SetOnly", 39),
            (typeof(PropertySymbolResponse), "this[]", 43),
            (typeof(ClassSymbolResponse), "UnusedNote", 46),
            (typeof(ConstructorSymbolResponse), ".ctor", 46),
            (typeof(PropertySymbolResponse), "Text", 46),
            (typeof(FieldSymbolResponse), "PublicField", 48),
            (typeof(FieldSymbolResponse), "_hidden", 50),
            (typeof(PropertySymbolResponse), "Computed", 52),
            (typeof(FieldSymbolResponse), "_skipped", 62),
            (typeof(PropertySymbolResponse), "Computed", 71),
         },
         result.Data.UnusedSymbols
            .Where(s => Path.GetFileName(s.Location?.FilePath) == "GeneratedRecordReads.cs")
            .Select(s => (s.GetType(), s.Name, s.Location?.Line ?? 0))
            .ToList(),
         strict: true);
   }

   /// <summary>
   /// Nothing formats or compares either record, so only the generated ToString and Equals read Text, Computed and
   /// _hidden.
   /// </summary>
   [Fact]
   public async Task FindUnused_RecordsThatNothingFormatsOrCompares_ReportsOnlyTheMembersOfTheUnusedRecord()
   {
      var unused = await UsageAnalysisSource.FindUnusedAsync(
         """
         internal sealed record Note(string Text)
         {
            private readonly int _hidden = 1;

            public int Computed => 1;
         }

         internal sealed record DeadNote(string Text)
         {
            private readonly int _hidden = 1;

            public int Computed => 1;
         }

         public static class Live
         {
            public static int Run() => new Note("a") is null ? 0 : 1;
         }
         """,
         "Note",
         "DeadNote");

      Assert.Equivalent(
         new[] { "DeadNote", "DeadNote.Text", "DeadNote._hidden", "DeadNote.Computed" },
         unused,
         strict: true);
   }

   /// <summary>
   /// Live code creates each record but formats only InterpolatedNote. Only code that never runs creates UnreachedNote.
   /// </summary>
   [Fact]
   public async Task FindUnused_RecordsThatNoCodeFormats_ReportsOnlyTheRecordNoCodeUses()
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

      Assert.Equivalent(new[] { "UnreachedNote", "UnreachedNote.Text" }, unused, strict: true);
   }

   /// <summary>
   /// Live code formats values of object, which a record could be, but nothing creates or names the records.
   /// </summary>
   [Fact]
   public async Task FindUnused_UnusedRecordsWhileCodeFormatsObject_ReportsTheRecordsAndAllTheirMembers()
   {
      var unused = await UsageAnalysisSource.FindUnusedAsync(
         """
         using System.Text;

         public record BaseNote(string Label);
         public interface INote { }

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
            public static string Run(object o) => $"{o}";
         }
         """,
         "DeadNote",
         "HandNote",
         "HandPrintedNote");

      Assert.Equivalent(
         new[]
         {
            "DeadNote",
            "DeadNote.Text",
            "HandNote",
            "HandNote.Text",
            "HandNote.Printed",
            "HandPrintedNote",
            "HandPrintedNote.Text",
            "HandPrintedNote.At",
            "HandPrintedNote.PrintMembers",
         },
         unused,
         strict: true);
   }

   /// <summary>
   /// Reflection creates the record and the struct from a typeof, and code keys a dictionary and a set of object with
   /// them. Only a record's generated equality counts, so the struct's field, which only ValueType.Equals reads, is
   /// reported.
   /// </summary>
   [Fact]
   public async Task FindUnused_ReflectedRecordAndStructKeyedAsObject_ReportsOnlyTheStructField()
   {
      var unused = await UsageAnalysisSource.FindUnusedAsync(
         """
         using System;
         using System.Collections.Generic;

         internal sealed record ReflectedKey(string Text)
         {
            private readonly int _code = 1;
         }

         internal struct ReflectedStruct
         {
            private int _code;
         }

         public static class Live
         {
            public static int Run()
            {
               var key = Activator.CreateInstance(typeof(ReflectedKey), "a") ?? throw new InvalidOperationException();
               var counts = new Dictionary<object, int> { [key] = 1 };
               var seen = new HashSet<object> { Activator.CreateInstance(typeof(ReflectedStruct)) ?? throw new InvalidOperationException() };
               return counts.Count + seen.Count;
            }
         }
         """,
         "ReflectedKey",
         "ReflectedStruct");

      Assert.Equal(["ReflectedStruct._code"], unused);
   }
}
