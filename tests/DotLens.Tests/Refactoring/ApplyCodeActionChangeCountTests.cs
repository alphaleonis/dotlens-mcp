using DotLens.Tests.Helpers;
using DotLens.Tools.Refactoring;
using Xunit;

namespace DotLens.Tests.Refactoring;

/// <summary>
/// Covers the change count of apply_code_action: one change for each separate edit that the action makes in a file.
/// </summary>
public class ApplyCodeActionChangeCountTests
{
   private const string Folder = "ApplyCodeActionChangeCount";

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   /// <summary>
   /// The fix adds a using directive on line 1 and changes the signature on line 3, so it makes two edits.
   /// </summary>
   [Fact]
   public async Task ApplyCodeActionChangeCount_FixThatEditsTwoPlaces_CountsTwoChanges()
   {
      const string source = """
public static class C
{
    public static int M()
    {
        await System.Threading.Tasks.Task.Delay(1);
        return 1;
    }
}

""";

      var file = await ApplyAsync(
         source,
         new DiagnosticTarget { FilePath = FilePath, Line = 5, Column = 9, DiagnosticId = "CS4032" },
         "Make method async");

      Assert.Equal(2, file.ChangeCount);
      Assert.Equal("""
using System.Threading.Tasks;

public static class C
{
    public static async Task<int> MAsync()
    {
        await System.Threading.Tasks.Task.Delay(1);
        return 1;
    }
}

""", file.NewText);
   }

   /// <summary>
   /// The refactoring replaces the whole property with a field and two methods in its place, which is one edit.
   /// </summary>
   [Fact]
   public async Task ApplyCodeActionChangeCount_RefactoringThatRewritesAWholeMember_CountsOneChange()
   {
      const string source = """
public class C
{
    public int P { get; set; }
}

""";

      var file = await ApplyAsync(source, new PositionTarget { FilePath = FilePath, Line = 3, Column = 16 }, "Replace 'P' with methods");

      Assert.Equal(1, file.ChangeCount);
      Assert.Equal("""
public class C
{
    private int p;

    public int GetP()
    {
        return p;
    }

    public void SetP(int value)
    {
        p = value;
    }
}

""", file.NewText);
   }

   private static string FilePath => InMemorySolution.FilePath(Folder, "App.cs");

   private static async Task<ChangedFileInfo> ApplyAsync(string source, CodeActionTarget target, string title)
   {
      var workspace = InMemorySolution.FakeWorkspace(InMemorySolution.Create(Folder, ("App.cs", source)));

      var result = await new ApplyCodeActionTool(workspace).ApplyCodeActionAsync(target, new TitleSelection { Title = title }, cancellationToken: CT);

      Assert.Equal(title, result.Data.ActionTitle);
      var file = Assert.Single(result.Data.ChangedFiles);
      Assert.Equal(FilePath, file.FilePath);
      return file;
   }
}
