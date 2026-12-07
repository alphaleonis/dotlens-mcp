using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tests.Helpers;
using DotLens.Tools.Refactoring;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DotLens.Tests.Refactoring;

/// <summary>
/// Covers the change listing of rename_symbol: one change for each renamed name, at the name's position.
/// </summary>
public class RenameSymbolChangeLocationsTests
{
   private const string Folder = "RenameSymbolChangeLocations";

   private const string Source = """
public static class Uses
{
    public static void Run()
    {
        Lib.Take(1);
        Lib.Take(2);
    }
}
public static class Lib { public static void Take(int value) { } }

""";

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbolChangeLocations_Compact_ListsEachRenamedName(bool preview)
   {
      var file = await RenameAsync(Source, new LookupByName { Name = "Lib.Take" }, "Renamed", preview, ToolResultVerbosity.Compact);

      Assert.Equal(3, file.ChangeCount);
      Assert.Equal(
         [(5, 13), (6, 13), (9, 46)],
         (file.Changes ?? throw new InvalidOperationException("Compact verbosity lists the changes")).Select(change => (change.Line, change.Column)));
      Assert.Equal(false, file.Truncated);
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbolChangeLocations_Full_GivesEachRenamedNameItsOldAndNewText(bool preview)
   {
      var file = await RenameAsync(Source, new LookupByName { Name = "Lib.Take" }, "Renamed", preview, ToolResultVerbosity.Full);

      Assert.Equal(3, file.ChangeCount);
      Assert.Equal(
         [
            (5, 13, 5, 13, 5, 17, "Take", "Renamed"),
            (6, 13, 6, 13, 6, 17, "Take", "Renamed"),
            (9, 46, 9, 46, 9, 50, "Take", "Renamed"),
         ],
         (file.Changes ?? throw new InvalidOperationException("Full verbosity lists the changes")).Select(change =>
            (change.Line, change.Column, change.StartLine, change.StartColumn, change.EndLine, change.EndColumn, change.OldText, change.NewText)));
      Assert.Equal(false, file.Truncated);
   }

   /// <summary>
   /// Each new name shares letters with Take, so the text that differs is only part of each name: a suffix, a prefix,
   /// the middle, or an insertion inside the name.
   /// </summary>
   [Theory]
   [InlineData("Taken")]
   [InlineData("ReTake")]
   [InlineData("Tackle")]
   [InlineData("TaTake")]
   public async Task RenameSymbolChangeLocations_NewNameSharesLettersWithTheOldName_ListsEachWholeName(string newName)
   {
      var file = await RenameAsync(Source, new LookupByName { Name = "Lib.Take" }, newName, preview: true, ToolResultVerbosity.Full);

      AssertNames(file, "Take", newName, (5, 13), (6, 13), (9, 46));
   }

   /// <summary>
   /// The call on line 4 passes one call of Take to another, so two names sit one token apart.
   /// </summary>
   [Theory]
   [InlineData("Taken")]
   [InlineData("ReTake")]
   public async Task RenameSymbolChangeLocations_NamesOneTokenApartInACall_ListsEachName(string newName)
   {
      const string source = """
public static class Lib
{
    public static int Take(int value) => value;
    public static int Run() => Take(Take(1))+Take(2);
}

""";

      var file = await RenameAsync(source, new LookupByName { Name = "Lib.Take" }, newName, preview: true, ToolResultVerbosity.Full);

      AssertNames(file, "Take", newName, (3, 23), (4, 32), (4, 37), (4, 46));
   }

   [Theory]
   [InlineData("NextNode")]
   [InlineData("MyNext")]
   public async Task RenameSymbolChangeLocations_NamesOneTokenApartInAMemberAccess_ListsEachName(string newName)
   {
      const string source = """
public class Node
{
    public Node? Next { get; set; }
    public Node? Skip() => Next.Next;
}

""";

      var file = await RenameAsync(source, new LookupByName { Name = "Node.Next" }, newName, preview: true, ToolResultVerbosity.Full);

      AssertNames(file, "Next", newName, (3, 18), (4, 28), (4, 33));
   }

   [Theory]
   [InlineData("NodeX")]
   [InlineData("MyNode")]
   public async Task RenameSymbolChangeLocations_NamesOneTokenApartInTypeArguments_ListsEachName(string newName)
   {
      const string source = """
using System.Collections.Generic;
public class Node
{
    public Dictionary<Node,Node> Map = new Dictionary<Node,Node>();
}

""";

      var file = await RenameAsync(source, new LookupByName { Name = "Node" }, newName, preview: true, ToolResultVerbosity.Full);

      AssertNames(file, "Node", newName, (2, 14), (4, 23), (4, 28), (4, 55), (4, 60));
   }

   /// <summary>
   /// The property Node has the name of its type, so on line 4 the renamed type name sits right before a name that the
   /// rename keeps, with only a space between them.
   /// </summary>
   [Theory]
   [InlineData("NodeX")]
   [InlineData("MyNode")]
   public async Task RenameSymbolChangeLocations_TypeNameBeforeAMemberOfTheSameName_ListsOnlyTheTypeNames(string newName)
   {
      const string source = """
public class Node { }
public class Holder
{
    public Node Node { get; } = new Node();
}

""";

      var type = new LookupByPosition { FilePath = InMemorySolution.FilePath(Folder, "App.cs"), Line = 1, Column = 14 };

      var file = await RenameAsync(source, type, newName, preview: true, ToolResultVerbosity.Full);

      AssertNames(file, "Node", newName, (1, 14), (4, 12), (4, 37));
   }

   /// <summary>
   /// The documentation comment names the parameter in a paramref on line 3 and a param on line 4, so two names sit in
   /// one comment with markup between them.
   /// </summary>
   [Theory]
   [InlineData("amount")]
   [InlineData("values")]
   [InlineData("theValue")]
   public async Task RenameSymbolChangeLocations_ParameterNamedTwiceInADocumentationComment_ListsEachName(string newName)
   {
      const string source = """
public static class Lib
{
    /// <summary>Doubles <paramref name="value"/>.</summary>
    /// <param name="value">The number to double.</param>
    public static int Double(int value) => value * 2;
}

""";
      var parameter = new LookupByPosition { FilePath = InMemorySolution.FilePath(Folder, "App.cs"), Line = 5, Column = 34 };

      var file = await RenameAsync(source, parameter, newName, preview: true, ToolResultVerbosity.Full);

      AssertNames(file, "value", newName, (3, 42), (4, 22), (5, 34), (5, 44));
   }

   /// <summary>
   /// The parameter v has a one-letter name, named twice in the documentation comment on line 3 and twice in the code
   /// on line 4, so the names in the comment sit close to the names in the code.
   /// </summary>
   [Theory]
   [InlineData("w")]
   [InlineData("vw")]
   [InlineData("wv")]
   public async Task RenameSymbolChangeLocations_DocumentationCommentRightAboveTheCode_ListsEachName(string newName)
   {
      const string source = """
public static class Lib
{
    /// <param name="v"><paramref name="v"/></param>
    public static int F(int v) => v;
}

""";
      var parameter = new LookupByPosition { FilePath = InMemorySolution.FilePath(Folder, "App.cs"), Line = 4, Column = 29 };

      var file = await RenameAsync(source, parameter, newName, preview: true, ToolResultVerbosity.Full);

      AssertNames(file, "v", newName, (3, 22), (3, 41), (4, 29), (4, 35));
   }

   [Theory]
   [InlineData("ReTake")]
   [InlineData("Taken")]
   public async Task RenameSymbolChangeLocations_TwoCrefsInADocumentationComment_ListsEachName(string newName)
   {
      const string source = """
public static class Lib
{
    /// <see cref="Take"/><see cref="Take"/>
    public static void Take() { }
}

""";

      var file = await RenameAsync(source, new LookupByName { Name = "Lib.Take" }, newName, preview: true, ToolResultVerbosity.Full);

      AssertNames(file, "Take", newName, (3, 20), (3, 38), (4, 24));
   }

   /// <summary>
   /// Each cref qualifies Take with the type that the rename changes, so only the type name changes in each cref.
   /// </summary>
   [Theory]
   [InlineData("ReLib")]
   [InlineData("LibX")]
   public async Task RenameSymbolChangeLocations_TwoQualifiedCrefsInADocumentationComment_ListsEachTypeName(string newName)
   {
      const string source = """
public static class Lib
{
    /// <see cref="Lib.Take"/><see cref="Lib.Take"/>
    public static void Take() { }
}

""";

      var file = await RenameAsync(source, new LookupByName { Name = "Lib" }, newName, preview: true, ToolResultVerbosity.Full);

      AssertNames(file, "Lib", newName, (1, 21), (3, 20), (3, 42));
   }

   /// <summary>
   /// The call on line 5 names Take as the verbatim identifier @Take, so the name there starts with its @, which the
   /// rename drops.
   /// </summary>
   [Fact]
   public async Task RenameSymbolChangeLocations_VerbatimName_ListsTheNameWithItsAt()
   {
      const string source = """
public static class Uses
{
    public static void Run()
    {
        Lib.@Take(1);
    }
}
public static class Lib { public static void Take(int value) { } }

""";

      var file = await RenameAsync(source, new LookupByName { Name = "Lib.Take" }, "Taken", preview: true, ToolResultVerbosity.Full);

      Assert.Equal(2, file.ChangeCount);
      Assert.Equal(
         [
            (5, 13, 5, 13, 5, 18, "@Take", "Taken"),
            (8, 46, 8, 46, 8, 50, "Take", "Taken"),
         ],
         FullChanges(file));
   }

   /// <summary>
   /// Lib.Take is called 21 times, so with its declaration the file holds 22 names to rename, two more than the list
   /// of one file shows.
   /// </summary>
   [Fact]
   public async Task RenameSymbolChangeLocations_MoreNamesThanAFileLists_ListsTheFirstTwentyAndTruncates()
   {
      var calls = string.Concat(Enumerable.Range(1, 21).Select(index => $"        Lib.Take({index});\n"));
      var source = $$"""
public static class Uses
{
    public static void Run()
    {
{{calls}}    }
}
public static class Lib { public static void Take(int value) { } }

""";

      var file = await RenameAsync(source, new LookupByName { Name = "Lib.Take" }, "Renamed", preview: true, ToolResultVerbosity.Compact);

      Assert.Equal(22, file.ChangeCount);
      Assert.Equal(
         Enumerable.Range(5, 20).Select(line => (line, 13)),
         (file.Changes ?? throw new InvalidOperationException("Compact verbosity lists the changes")).Select(change => (change.Line, change.Column)));
      Assert.Equal(true, file.Truncated);
   }

   /// <summary>
   /// Asserts that <paramref name="file"/> lists one change for each name at <paramref name="positions"/>, each from
   /// <paramref name="oldName"/> to <paramref name="newName"/>.
   /// </summary>
   private static void AssertNames(RenameFileChange file, string oldName, string newName, params (int Line, int Column)[] positions)
   {
      Assert.Equal(positions.Length, file.ChangeCount);
      Assert.Equal(
         positions.Select(position => (position.Line, position.Column, (int?)position.Line, (int?)position.Column, (int?)position.Line, (int?)(position.Column + oldName.Length), (string?)oldName, (string?)newName)),
         FullChanges(file));
   }

   private static IEnumerable<(int, int, int?, int?, int?, int?, string?, string?)> FullChanges(RenameFileChange file) =>
      (file.Changes ?? throw new InvalidOperationException("Full verbosity lists the changes")).Select(change =>
         (change.Line, change.Column, change.StartLine, change.StartColumn, change.EndLine, change.EndColumn, change.OldText, change.NewText));

   private static async Task<RenameFileChange> RenameAsync(string source, SymbolLookup target, string newName, bool preview, ToolResultVerbosity verbosity)
   {
      var solution = InMemorySolution.Create(Folder, ("App.cs", source));
      var workspace = InMemorySolution.FakeWorkspace(solution);
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).Returns(true);

      var result = await new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, newName, preview, verbosity: verbosity, cancellationToken: CT);

      Assert.Equal((preview, !preview, 1), (result.Data.Preview, result.Data.Applied, result.Data.TotalFiles));
      var file = Assert.Single(result.Data.Changes);
      Assert.Equal(InMemorySolution.FilePath(Folder, "App.cs"), file.FilePath);
      if (!preview)
         A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
      else
         A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).MustNotHaveHappened();

      return file;
   }
}
