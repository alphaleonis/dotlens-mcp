using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Refactoring;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Intelligence;

[Collection("TestFixtures")]
public class AnalyzeChangeImpactToolTests : TestFixtureTestBase
{
   public AnalyzeChangeImpactToolTests(TestFixturesCollectionFixture fixture) : base(fixture) { }

   private AnalyzeChangeImpactTool _tool = null!;

   public override async ValueTask InitializeAsync()
   {
      var symbolLookup = new SymbolLookupService(Workspace);
      _tool = new AnalyzeChangeImpactTool(Workspace, symbolLookup);
   }

   #region Success Cases

   [Fact]
   public async Task AnalyzeChangeImpact_WithMethodRename_ShowsAffectedLocations()
   {
      // Use position-based lookup for specific method
      var filePath = GetCoreTestProjectPath("Types/Classes.cs");
      // Line 48 is SampleClass.Calculate
      var result = await _tool.AnalyzeChangeImpactAsync(
         new LookupByPosition { FilePath = filePath, Line = 48, Column = 15 },
         changeType: ChangeType.Rename,
         newValue: "ComputeSum",
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      Assert.Equal("Calculate", data.GetStringOrNull("symbolName"));
      Assert.Equal("rename", data.GetStringOrNull("changeType"));
      Assert.Equal("ComputeSum", data.GetStringOrNull("newValue"));
   }

   [Fact]
   public async Task AnalyzeChangeImpact_WithClassModification_ReturnsImpactAnalysis()
   {
      // SampleClass is unique in CoreTestProject
      var result = await _tool.AnalyzeChangeImpactAsync(
         new LookupByName { Name = "SampleClass" },
         changeType: ChangeType.Rename,
         newValue: "RenamedClass",
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      Assert.Equal("SampleClass", data.GetString("symbolName"));
      // Renaming SampleClass would affect all references
      Assert.True(data.GetInt("referenceCount") > 0, "SampleClass should have references");
      // Renaming is considered safe because rename_symbol can handle all references automatically
      Assert.True(data.GetBool("isSafe"), "Renaming is safe when using rename_symbol tool");
   }

   [Fact]
   public async Task AnalyzeChangeImpact_WithAddParameter_AnalyzesBreakingChange()
   {
      // Use position-based lookup for SampleClass.DoSomething (line 43)
      var filePath = GetCoreTestProjectPath("Types/Classes.cs");
      var result = await _tool.AnalyzeChangeImpactAsync(
         new LookupByPosition { FilePath = filePath, Line = 43, Column = 16 },
         changeType: ChangeType.AddParameter,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      Assert.Equal("addParameter", data.GetString("changeType"));
      // Adding a parameter to a method is always a breaking change for existing callers
      // The tool should report this as not safe
      var referenceCount = data.GetInt("referenceCount");
      var isSafe = data.GetBool("isSafe");
      // If there are references (callers), adding parameter is not safe
      if (referenceCount > 0)
      {
         Assert.False(isSafe, "Adding parameter should not be safe when there are callers");
      }
   }

   [Fact]
   public async Task AnalyzeChangeImpact_WithChangeType_IncludesNewValue()
   {
      // _privateField is a unique field in SampleClass
      var result = await _tool.AnalyzeChangeImpactAsync(
         new LookupByName { Name = "_privateField" },
         changeType: ChangeType.ChangeType,
         newValue: "long",
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      Assert.Equal("changeType", data.GetStringOrNull("changeType"));
      Assert.Equal("long", data.GetStringOrNull("newValue"));
   }

   [Fact]
   public async Task AnalyzeChangeImpact_WithDelete_AnalyzesDeletion()
   {
      // PrivateMethod is unique in SampleClass
      var result = await _tool.AnalyzeChangeImpactAsync(
         new LookupByName { Name = "PrivateMethod" },
         changeType: ChangeType.Delete,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      Assert.Equal("delete", data.GetStringOrNull("changeType"));
   }

   [Fact]
   public async Task AnalyzeChangeImpact_ByPosition_WorksCorrectly()
   {
      var filePath = GetCoreTestProjectPath("Types/Classes.cs");

      // Line 12 column 14 is where SampleClass is defined
      var result = await _tool.AnalyzeChangeImpactAsync(
         new LookupByPosition { FilePath = filePath, Line = 12, Column = 14 },
         changeType: ChangeType.Rename,
         newValue: "RenamedClass",
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      Assert.Equal("SampleClass", data.GetStringOrNull("symbolName"));
   }

   [Fact]
   public async Task AnalyzeChangeImpact_SummaryVerbosity_ReturnsCountOnly()
   {
      var result = await _tool.AnalyzeChangeImpactAsync(
         new LookupByName { Name = "SampleClass" },
         changeType: ChangeType.Rename,
         verbosity: ToolResultVerbosity.Summary,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      // SampleClass has references in the codebase
      Assert.True(data.GetInt("referenceCount") > 0, "SampleClass should have references");
      // At summary verbosity, impactedLocations should be null
      Assert.Null(data["impactedLocations"]);
   }

   [Fact]
   public async Task AnalyzeChangeImpact_RespectsMaxLocations()
   {
      var result = await _tool.AnalyzeChangeImpactAsync(
         new LookupByName { Name = "SampleClass" },
         changeType: ChangeType.Rename,
         maxLocations: 5,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      var locations = data.GetArray("impactedLocations");
      Assert.True(locations.Count <= 5, "Should respect maxLocations=5 limit");
   }

   #endregion

   #region Error Cases

   [Fact]
   public async Task AnalyzeChangeImpact_WithUnknownSymbol_ThrowsToolException()
   {
      await AssertThrowsToolExceptionAsync(
         () => _tool.AnalyzeChangeImpactAsync(
            new LookupByName { Name = "NonExistentSymbol12345" },
            changeType: ChangeType.Rename,
            cancellationToken: CT),
         ErrorCodes.SymbolNotFound);
   }

   [Fact]
   public async Task AnalyzeChangeImpact_WithInvalidPosition_ThrowsToolException()
   {
      var filePath = GetCoreTestProjectPath("Types/Classes.cs");

      await AssertThrowsToolExceptionAsync(
         () => _tool.AnalyzeChangeImpactAsync(
            new LookupByPosition { FilePath = filePath, Line = 99999, Column = 1 },
            changeType: ChangeType.Rename,
            cancellationToken: CT),
         ErrorCodes.InvalidParameter);
   }

   [Fact]
   public async Task AnalyzeChangeImpact_WithEmptyName_ThrowsToolException()
   {
      await AssertThrowsToolExceptionAsync(
         () => _tool.AnalyzeChangeImpactAsync(
            new LookupByName { Name = "" },
            changeType: ChangeType.Rename,
            cancellationToken: CT),
         ErrorCodes.InvalidParameter);
   }

   #endregion

   #region Edge Cases

   [Fact]
   public async Task AnalyzeChangeImpact_ReturnsSymbolKind()
   {
      var result = await _tool.AnalyzeChangeImpactAsync(
         new LookupByName { Name = "SampleClass" },
         changeType: ChangeType.Rename,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      Assert.Equal("class", data.GetString("symbolKind"));
   }

   [Fact]
   public async Task AnalyzeChangeImpact_MethodReturnsMethodKind()
   {
      // Use position-based lookup for SampleClass.Calculate (line 48)
      var filePath = GetCoreTestProjectPath("Types/Classes.cs");
      var result = await _tool.AnalyzeChangeImpactAsync(
         new LookupByPosition { FilePath = filePath, Line = 48, Column = 15 },
         changeType: ChangeType.Rename,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      Assert.Equal("method", data.GetStringOrNull("symbolKind"));
   }

   [Fact]
   public async Task AnalyzeChangeImpact_ImpactedLocationsHaveRequiredFields()
   {
      var result = await _tool.AnalyzeChangeImpactAsync(
         new LookupByName { Name = "SampleClass" },
         changeType: ChangeType.Rename,
         verbosity: ToolResultVerbosity.Full,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      var locations = data.GetArray("impactedLocations");

      Assert.NotEmpty(locations);
      var firstLocation = locations[0];
      Assert.False(string.IsNullOrEmpty(firstLocation.GetString("filePath")), "Location should have filePath");
      Assert.True(firstLocation.GetInt("line") > 0, "Location should have positive line");
      Assert.True(firstLocation.GetInt("column") > 0, "Location should have positive column");
   }

   [Fact]
   public async Task AnalyzeChangeImpact_IsDefinition_MarksReferencesCorrectly()
   {
      // SampleClass has references throughout the codebase
      var result = await _tool.AnalyzeChangeImpactAsync(
         new LookupByName { Name = "SampleClass" },
         changeType: ChangeType.Rename,
         verbosity: ToolResultVerbosity.Full,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      var locations = data.GetArray("impactedLocations");
      Assert.NotEmpty(locations);

      // All locations should have isDefinition property (boolean)
      foreach (var loc in locations)
      {
         // GetBool will throw if missing, verifying the property exists and is boolean
         _ = loc.GetBool("isDefinition");
      }

      // Most locations should be references (not definitions)
      var referenceCount = locations.Count(loc => loc.GetBool("isDefinition") == false);
      Assert.True(referenceCount > 0,
         "Expected some locations to be marked as references (IsDefinition = false)");
   }

   #endregion

   #region Rename Refusals

   [Theory]
   [InlineData(
      """
      public class Point
      {
          public override string ToString() => "point";
      }
      """,
      "Point.ToString",
      "Cannot rename Point.ToString(): it overrides object.ToString(), which is declared in metadata and keeps its name. Under another name, Point.ToString() would no longer override object.ToString(), so the code would not compile. Nothing was renamed.")]
   [InlineData(
      """
      public sealed class Resource : System.IDisposable
      {
          public void Dispose() { }
      }
      """,
      "Resource.Dispose",
      "Cannot rename Resource.Dispose(): it implements System.IDisposable.Dispose(), which is declared in metadata and keeps its name. Under another name, Resource.Dispose() would no longer implement System.IDisposable.Dispose(). Nothing was renamed.")]
   [InlineData(
      """
      public class Money
      {
          public long Cents { get; set; }
      }
      """,
      "Money.get_Cents",
      "get_Cents is an accessor of Cents, which takes its name from it. Rename Cents instead.")]
   [InlineData(
      """
      public class Siren
      {
          public event System.Action? Rang { add { } remove { } }
      }
      """,
      "Siren.add_Rang",
      "add_Rang is an accessor of Rang, which takes its name from it. Rename Rang instead.")]
   [InlineData(
      """
      public sealed class Grid;
      public static class GridExtensions
      {
          extension(Grid grid)
          {
              public int Size => 0;
          }
      }
      """,
      "extension(Grid)",
      "extension(Grid) is an extension block, which has no name to rename. Rename its receiver parameter or its members instead.")]
   public async Task AnalyzeChangeImpact_RenameThatRenameSymbolRefuses_IsNotSafeForTheSameReason(string source, string name, string expectedReason)
   {
      await AssertRefusedByBothAsync(FakeWorkspace(CreateSolution(source)), new LookupByName { Name = name }, ErrorCodes.NotSupported, expectedReason);
   }

   /// <summary>
   /// ArgumentException.Message also overrides Exception.Message, a member from metadata, which rename_symbol's lookup
   /// refuses first.
   /// </summary>
   [Theory]
   [InlineData("System.String.IsNullOrEmpty")]
   [InlineData("System.ArgumentException.Message")]
   public async Task AnalyzeChangeImpact_RenameOfAMemberFromMetadataByName_IsNotSafeForTheSameReason(string name)
   {
      await AssertRefusedByBothAsync(
         FakeWorkspace(CreateSolution("public static class Uses;")),
         new LookupByName { Name = name },
         ErrorCodes.SymbolInMetadata,
         "Symbol is defined in metadata, not source code");
   }

   /// <summary>
   /// string.ToString overrides object.ToString, a member from metadata, which rename_symbol refuses with another message.
   /// </summary>
   [Theory]
   [InlineData("WriteLine")]
   [InlineData("ToString")]
   public async Task AnalyzeChangeImpact_RenameOfAMemberFromMetadataByPosition_IsNotSafeForTheSameReason(string memberName)
   {
      var solution = InMemorySolution.Create("AnalyzeChangeImpactByPosition", ("App.cs", """
         public static class Uses
         {
             public static void Run(string value)
             {
                 System.Console.WriteLine(value);
                 _ = value.ToString();
             }
         }
         """));

      await AssertRefusedByBothAsync(
         InMemorySolution.FakeWorkspace(solution),
         await InMemorySolution.PositionOfAsync(solution, InMemorySolution.FilePath("AnalyzeChangeImpactByPosition", "App.cs"), memberName, CT),
         ErrorCodes.SymbolInMetadata,
         "Symbol is defined in metadata, not source code");
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task AnalyzeChangeImpact_RenameOfAnIndexerFromMetadataByPosition_IsNotSafeForTheSameReason(bool preview)
   {
      var solution = InMemorySolution.Create("AnalyzeChangeImpactIndexerFromMetadata", ("App.cs", """
         public static class Uses
         {
             public static int Get(System.Collections.Generic.List<int> list) => list[0];
         }
         """));

      await AssertRefusedByBothAsync(
         InMemorySolution.FakeWorkspace(solution),
         await InMemorySolution.PositionOfAsync(solution, InMemorySolution.FilePath("AnalyzeChangeImpactIndexerFromMetadata", "App.cs"), "[0]", CT),
         ErrorCodes.SymbolInMetadata,
         "Symbol is defined in metadata, not source code",
         preview);
   }

   /// <summary>
   /// The lookup gives a discard and dynamic as symbols from metadata, so the refusal must not say they are from metadata.
   /// </summary>
   [Theory]
   [InlineData("_ = value", true, "_ is a discard, which has no declaration to rename.")]
   [InlineData("_ = value", false, "_ is a discard, which has no declaration to rename.")]
   [InlineData("dynamic d", true, "dynamic is a built-in type, which has no declaration to rename.")]
   [InlineData("dynamic d", false, "dynamic is a built-in type, which has no declaration to rename.")]
   public async Task AnalyzeChangeImpact_RenameOfASymbolWithoutADeclarationByPosition_IsNotSafeForTheSameReason(string text, bool preview, string expectedReason)
   {
      var solution = InMemorySolution.Create("AnalyzeChangeImpactWithoutADeclaration", ("App.cs", """
         public static class Uses
         {
             public static void Run(string value)
             {
                 _ = value.ToString();
                 dynamic d = value;
             }
         }
         """));

      await AssertRefusedByBothAsync(
         InMemorySolution.FakeWorkspace(solution),
         await InMemorySolution.PositionOfAsync(solution, InMemorySolution.FilePath("AnalyzeChangeImpactWithoutADeclaration", "App.cs"), text, CT),
         ErrorCodes.NotSupported,
         expectedReason,
         preview);
   }

   private const string ImplicitSymbolSource = """
      public class Use
      {
          private int _x;
          private int _y;

          public void Run()
          {
              this.Other();
              Take(this);
              System.Func<int> read = () => this._x;
          }

          public void Other() { }

          public static void Take(Use use) { }

          public int X
          {
              get => this._y;
              set => _x = value;
          }

          public int Q { get => field; set; }

          public virtual string Name => "use";

          public int this[int index]
          {
              get => index * 2;
              set => _x = index;
          }
      }

      public class Derived : Use
      {
          public override string Name => base.Name;
      }

      public struct S
      {
          public int A;

          public S(int a)
          {
              this = default;
              A = a;
          }
      }

      public class Chained
      {
          public Chained() : this(1) { }

          public Chained(int a) { }
      }

      public static class Extensions
      {
          public static int E(this string s) => s.Length;
      }
      """;

   public static TheoryData<string, bool, string> ImplicitSymbolCases()
   {
      (string Text, string Reason)[] cases =
      [
         ("this.Other", "this and base refer to the instance of Use, which has no declaration to rename."),
         ("this);", "this and base refer to the instance of Use, which has no declaration to rename."),
         ("this._x", "this and base refer to the instance of Use, which has no declaration to rename."),
         ("this = default", "this and base refer to the instance of S, which has no declaration to rename."),
         ("this._y", "this and base refer to the instance of Use, which has no declaration to rename."),
         ("base.Name", "this and base refer to the instance of Derived, which has no declaration to rename."),
         ("value;", "value is the implicit parameter of Use.X.set, which has no declaration to rename."),
         ("field;", "field is the implicit backing field of Use.Q, which has no declaration to rename."),
         ("this[int", "Use.this[int] is an indexer, which has no name to rename."),
      ];
      var data = new TheoryData<string, bool, string>();
      foreach (var (text, reason) in cases)
      {
         data.Add(text, true, reason);
         data.Add(text, false, reason);
      }

      return data;
   }

   [Theory]
   [MemberData(nameof(ImplicitSymbolCases))]
   public async Task AnalyzeChangeImpact_RenameOfAnImplicitSymbolByPosition_IsNotSafeForTheSameReason(string text, bool preview, string expectedReason)
   {
      var solution = InMemorySolution.Create("AnalyzeChangeImpactImplicitSymbol", ("App.cs", ImplicitSymbolSource));

      await AssertRefusedByBothAsync(
         InMemorySolution.FakeWorkspace(solution),
         await InMemorySolution.PositionOfAsync(solution, InMemorySolution.FilePath("AnalyzeChangeImpactImplicitSymbol", "App.cs"), text, CT),
         ErrorCodes.NotSupported,
         expectedReason,
         preview);
   }

   [Theory]
   [InlineData("get => 1;", "get_Item is an accessor of C.this[int], an indexer, which has no name to rename.")]
   [InlineData("set { }", "set_Item is an accessor of C.this[int], an indexer, which has no name to rename.")]
   [InlineData("init { }", "set_Item is an accessor of Once<T>.this[T, string], an indexer, which has no name to rename.")]
   [InlineData("get => 2;", "get_Cell is an accessor of Named.this[int], an indexer, which has no name to rename.")]
   [InlineData("get => 3;", "I.get_Item is an accessor of Explicit.I.this[int], an indexer, which has no name to rename.")]
   [InlineData("get => 4;", "get_Item is an accessor of Derived.this[int], an indexer, which has no name to rename.")]
   [InlineData("get; }", "get_Item is an accessor of I.this[int], an indexer, which has no name to rename.")]
   public async Task AnalyzeChangeImpact_RenameOfAnIndexerAccessorByPosition_IsNotSafeForTheSameReason(string text, string expectedReason)
   {
      const string source = """
         public class C { public int this[int index] { get => 1; set { } } }
         public class Once<T> { public int this[T first, string second] { get => 0; init { } } }
         public class Named { [System.Runtime.CompilerServices.IndexerName("Cell")] public int this[int index] { get => 2; } }
         public interface I { int this[int index] { get; } }
         public class Explicit : I { int I.this[int index] { get => 3; } }
         public class Derived : System.Collections.ArrayList { public override object? this[int index] { get => 4; set => _ = value; } }
         """;
      var solution = InMemorySolution.Create("AnalyzeChangeImpactIndexerAccessor", ("App.cs", source));
      var workspace = InMemorySolution.FakeWorkspace(solution);
      var target = await InMemorySolution.PositionOfAsync(solution, InMemorySolution.FilePath("AnalyzeChangeImpactIndexerAccessor", "App.cs"), text, CT);

      await AssertRefusedByBothAsync(workspace, target, ErrorCodes.NotSupported, expectedReason, preview: true);
      await AssertRefusedByBothAsync(workspace, target, ErrorCodes.NotSupported, expectedReason, preview: false);
   }

   [Fact]
   public async Task AnalyzeChangeImpact_RenameOfAnIndexerAccessorFromMetadata_IsNotSafeAsAnySymbolFromMetadata() =>
      await AssertRefusedByBothAsync(
         InMemorySolution.FakeWorkspace(InMemorySolution.Create("AnalyzeChangeImpactIndexerAccessor", ("App.cs", "public class C { }"))),
         new LookupByName { Name = "System.String.get_Chars" },
         ErrorCodes.SymbolInMetadata,
         SymbolLookupService.InMetadataMessage);

   /// <summary>
   /// : this(1) resolves to the constructor it calls, whose rename renames its class.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_ConstructorInitializerByPosition_ImplicitSymbolUnchanged()
   {
      var renamed = await RenameAppliedAsync("this(1)");

      Assert.Equal(ImplicitSymbolSource.Replace("Chained", "Renamed", StringComparison.Ordinal), renamed);
   }

   [Fact]
   public async Task RenameSymbol_ExtensionReceiverThisByPosition_ImplicitSymbolUnchanged()
   {
      var renamed = await RenameAppliedAsync("this string");

      Assert.Equal(ImplicitSymbolSource.Replace("E(this string s) => s.Length", "E(this string Renamed) => Renamed.Length", StringComparison.Ordinal), renamed);
   }

   /// <summary>
   /// The use of index in the get accessor binds to the accessor's copy of the indexer's parameter.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_IndexerParameterInAnAccessorByPosition_ImplicitSymbolUnchanged()
   {
      var renamed = await RenameAppliedAsync("index * 2");

      Assert.Equal(
         ImplicitSymbolSource
            .Replace("this[int index]", "this[int Renamed]", StringComparison.Ordinal)
            .Replace("index * 2", "Renamed * 2", StringComparison.Ordinal)
            .Replace("_x = index", "_x = Renamed", StringComparison.Ordinal),
         renamed);
   }

   /// <summary>
   /// Returns the text of App.cs after rename_symbol applies the rename of the symbol at <paramref name="text"/> in
   /// <see cref="ImplicitSymbolSource"/>, which analyze_change_impact calls safe.
   /// </summary>
   private async Task<string> RenameAppliedAsync(string text)
   {
      var solution = InMemorySolution.Create("RenameImplicitSymbolUnchanged", ("App.cs", ImplicitSymbolSource));
      var filePath = InMemorySolution.FilePath("RenameImplicitSymbolUnchanged", "App.cs");
      var workspace = InMemorySolution.FakeWorkspace(solution);
      Solution? applied = null;
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._))
         .ReturnsLazily((Solution changed, CancellationToken _) =>
         {
            applied = changed;
            return true;
         });
      var target = await InMemorySolution.PositionOfAsync(solution, filePath, text, CT);

      var impact = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(target, ChangeType.Rename, "Renamed", cancellationToken: CT);
      var result = await new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, "Renamed", preview: false, cancellationToken: CT);

      Assert.True(impact.Data.IsSafe);
      Assert.True(result.Data.Applied);
      var document = (applied ?? throw new InvalidOperationException("The rename applied no changes")).Projects
         .SelectMany(project => project.Documents)
         .Single(document => document.FilePath == filePath);
      return (await document.GetTextAsync(CT)).ToString();
   }

   [Fact]
   public async Task AnalyzeChangeImpact_RenameOfALinkedMemberThatImplementsAMemberFromMetadata_IsNotSafeForTheSameReason()
   {
      var solution = InMemorySolution.CreateProjects(
         "AnalyzeChangeImpactLinkedMetadata",
         new InMemoryProject("A", [("A.cs", "namespace A;\npublic interface IA { void Dispose(); }\n")]),
         new InMemoryProject("B", [("B.cs", "namespace B;\npublic interface IB { void Dispose(); }\npublic sealed class OwnB : IB, System.IDisposable { public void Dispose() { } }\n")]),
         new InMemoryProject("C", [("C.cs", "namespace C;\npublic sealed class Both : A.IA, B.IB { public void Dispose() { } }\n")], "A", "B"));

      await AssertRefusedByBothAsync(
         InMemorySolution.FakeWorkspace(solution),
         new LookupByName { Name = "IA.Dispose", Project = "A" },
         ErrorCodes.NotSupported,
         "Cannot rename A.IA.Dispose(): it would also rename B.OwnB.Dispose(), which implements System.IDisposable.Dispose(). System.IDisposable.Dispose() is declared in metadata and keeps its name. Under another name, B.OwnB.Dispose() would no longer implement System.IDisposable.Dispose(). Nothing was renamed.");
   }

   [Fact]
   public async Task AnalyzeChangeImpact_RenameOfAnInterfaceMemberThatAMemberFromMetadataImplements_IsNotSafeForTheSameReason()
   {
      await AssertRefusedByBothAsync(
         FakeWorkspace(CreateSolution("""
            public interface IClear { void Clear(); }
            public sealed class C : System.Collections.Generic.List<int>, IClear { }
            """)),
         new LookupByName { Name = "IClear.Clear" },
         ErrorCodes.NotSupported,
         "Cannot rename IClear.Clear(): System.Collections.Generic.List<int>.Clear() implements it for C. System.Collections.Generic.List<int>.Clear() is declared in metadata and keeps its name. Under another name, IClear.Clear() would have no implementation in C, so the code would not compile. Nothing was renamed.");
   }

   private async Task AssertRefusedByBothAsync(IWorkspace workspace, SymbolLookup target, string expectedCode, string expectedReason, bool preview = true)
   {
      var result = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(target, ChangeType.Rename, "Renamed", cancellationToken: CT);
      var refusal = await Assert.ThrowsAsync<ToolException>(() => new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, "Renamed", preview, cancellationToken: CT));

      Assert.False(result.Data.IsSafe);
      Assert.Equal(expectedReason, result.Data.BreakingChangeReason);
      Assert.Equal(expectedReason, refusal.Message);
      Assert.Equal(expectedCode, refusal.Code);
      Assert.Equal<string>([], result.Data.Suggestions);
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).MustNotHaveHappened();
   }

   [Fact]
   public async Task AnalyzeChangeImpact_RenameOfAPlainMethod_IsSafe()
   {
      const string source = """
         public class Calculator
         {
             public int Add(int a, int b) => a + b;
         }
         """;
      var workspace = FakeWorkspace(CreateSolution(source));

      var result = await new AnalyzeChangeImpactTool(workspace, new SymbolLookupService(workspace))
         .AnalyzeChangeImpactAsync(new LookupByName { Name = "Calculator.Add" }, ChangeType.Rename, "Sum", cancellationToken: CT);

      Assert.True(result.Data.IsSafe);
      Assert.Null(result.Data.BreakingChangeReason);
      Assert.Equal(["Use rename_symbol for safe cross-solution rename"], result.Data.Suggestions);
   }

   private static IWorkspace FakeWorkspace(Solution solution)
   {
      var workspace = A.Fake<IWorkspace>();
      A.CallTo(() => workspace.WriteLock).Returns(new AsyncLock());
      A.CallTo(() => workspace.Solution).Returns(solution);
      A.CallTo(() => workspace.EnsureSolutionLoaded()).Returns(solution);
      A.CallTo(() => workspace.IsSolutionLoaded).Returns(true);
      A.CallTo(() => workspace.UseAbsolutePaths).Returns(true);
      A.CallTo(() => workspace.FormatPath(A<string?>._)).ReturnsLazily((string? path) => path ?? "");
      return workspace;
   }

   /// <summary>
   /// Returns a solution with one project that compiles <paramref name="source"/> as App.cs.
   /// </summary>
   private static Solution CreateSolution(string source)
   {
      var projectId = ProjectId.CreateNewId();
      return new AdhocWorkspace().CurrentSolution
         .AddProject(ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            "App",
            "App",
            LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable),
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
            metadataReferences: TestHelpers.CoreReferences))
         .AddDocument(
            DocumentId.CreateNewId(projectId),
            "App.cs",
            SourceText.From(source),
            filePath: Path.Combine(Path.GetTempPath(), "AnalyzeChangeImpactRename", "App", "App.cs"));
   }

   #endregion
}
