using DotLens.Tests.Helpers;
using DotLens.Tools.Analysis;
using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers the change count of fix_all: one change for each separate edit that the fixes make in a file.
/// </summary>
public class FixAllChangeCountTests
{
   private const string Folder = "FixAllChangeCount";

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   /// <summary>
   /// The fixes remove the unused variable on line 5 and the one on line 10, so they make two edits.
   /// </summary>
   [Fact]
   public async Task FixAllChangeCount_FixesInTwoMethodsOfOneFile_CountsTwoChanges()
   {
      const string source = """
public static class C
{
    public static void A()
    {
        int first;
    }

    public static void B()
    {
        int second;
    }
}

""";
      var filePath = InMemorySolution.FilePath(Folder, "App.cs");
      var workspace = InMemorySolution.FakeWorkspace(InMemorySolution.Create(Folder, ("App.cs", source)));

      var result = await new FixAllTool(workspace).FixAllAsync("CS0168", "document", CT, filePath);

      Assert.Equal((2, 2), (result.Data.DiagnosticsFound, result.Data.DiagnosticsFixed));
      var file = Assert.Single(result.Data.ChangedFiles);
      Assert.Equal((filePath.Replace('\\', '/'), "App.cs", 2), (file.FilePath, file.FileName, file.ChangeCount));
      Assert.Equal("""
public static class C
{
    public static void A()
    {
    }

    public static void B()
    {
    }
}

""", file.NewText);
   }
}
