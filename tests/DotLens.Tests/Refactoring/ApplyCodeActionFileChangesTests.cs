using DotLens.Infrastructure;
using DotLens.Infrastructure.Results;
using DotLens.Tools.Refactoring;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DotLens.Tests.Refactoring;

/// <summary>
/// Covers the files that apply_code_action lists for an action that adds or removes a file of a project on disk.
/// </summary>
public sealed class ApplyCodeActionFileChangesTests : IDisposable
{
   private const string MovedTypeSource = "namespace App;\n\npublic class Two\n{\n}\n\npublic class Other\n{\n}\n";

   private const string TwoText = "namespace App;\n\npublic class Two\n{\n}\n";

   private const string OtherText = "namespace App;\n\npublic class Other\n{\n}\n";

   private const string MovedFileText = "namespace App.Sub;\n\npublic class Two\n{\n}\n";

   private readonly TempDirectory _directory = new();

   private readonly WorkspaceManager _workspace = new(NullLogger<WorkspaceManager>.Instance, Options.Create(new DotLensOptions()));

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   public void Dispose()
   {
      _workspace.Dispose();
      try
      {
         _directory.Dispose();
      }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
      {
         // A leftover temp directory does not affect other tests.
      }
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task AddedOrRemovedFile_MoveTypeToFile_ListsTheEditedAndTheAddedFile(bool preview)
   {
      var twoPath = await LoadAsync("App/Two.cs", MovedTypeSource);

      var result = await ApplyAsync(twoPath, line: 7, column: 14, "Move type to Other.cs", preview);

      Assert.Equal(
         [
            new ChangedFileInfo { FilePath = "App/Two.cs", ChangeType = "Modified", ChangeCount = 1, NewText = preview ? TwoText : null },
            new ChangedFileInfo { FilePath = "App/Other.cs", ChangeType = "Added", ChangeCount = 1, NewText = preview ? OtherText : null },
         ],
         result.Data.ChangedFiles);
      Assert.Equal((2, 2), (result.Metadata?.TotalCount, result.Metadata?.ReturnedCount));
      Assert.Equal(
         preview ? [("App/Two.cs", MovedTypeSource)] : [("App/Other.cs", OtherText), ("App/Two.cs", TwoText)],
         SourceFilesOnDisk());
   }

   /// <summary>
   /// The code action writes the lines it generates, such as the namespace declaration, with the platform's line ending.
   /// </summary>
   [Theory]
   [InlineData(true, "\n")]
   [InlineData(false, "\n")]
   [InlineData(true, "\r\n")]
   [InlineData(false, "\r\n")]
   public async Task AddedOrRemovedFile_MoveTypeToFile_GivesTheAddedFileTheLineEndingOfTheFileItComesFrom(bool preview, string newLine)
   {
      var twoPath = await LoadAsync("App/Two.cs", MovedTypeSource.Replace("\n", newLine, StringComparison.Ordinal));

      var result = await ApplyAsync(twoPath, line: 7, column: 14, "Move type to Other.cs", preview);

      var otherText = OtherText.Replace("\n", newLine, StringComparison.Ordinal);
      Assert.Equal(
         ("App/Other.cs", preview ? otherText : null),
         result.Data.ChangedFiles.Where(file => file.ChangeType == "Added").Select(file => (file.FilePath, file.NewText)).Single());
      if (!preview)
         Assert.Equal(otherText, SourceFilesOnDisk().Single(file => file.Item1 == "App/Other.cs").Item2);
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task AddedOrRemovedFile_MoveFileToFolder_ListsTheAddedAndTheRemovedFile(bool preview)
   {
      var twoPath = await LoadAsync("App/Two.cs", MovedFileText);

      var result = await ApplyAsync(twoPath, line: 1, column: 11, "Move file to 'Sub'", preview);

      Assert.Equal(
         [
            new ChangedFileInfo { FilePath = "App/Sub/Two.cs", ChangeType = "Added", ChangeCount = 1, NewText = preview ? MovedFileText : null },
            new ChangedFileInfo { FilePath = "App/Two.cs", ChangeType = "Removed", ChangeCount = 1 },
         ],
         result.Data.ChangedFiles);
      Assert.Equal((2, 2), (result.Metadata?.TotalCount, result.Metadata?.ReturnedCount));
      Assert.Equal([(preview ? "App/Two.cs" : "App/Sub/Two.cs", MovedFileText)], SourceFilesOnDisk());
   }

   /// <summary>
   /// The workspace writes the new file in the project's own directory, not next to the linked file that it comes from.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task AddedOrRemovedFile_MoveTypeOutOfALinkedFile_ListsThePathThatTheWorkspaceWrites(bool preview)
   {
      var twoPath = await LoadAsync("Shared/Two.cs", MovedTypeSource, """<Compile Include="../Shared/Two.cs" Link="Linked/Two.cs" />""");

      var result = await ApplyAsync(twoPath, line: 7, column: 14, "Move type to Other.cs", preview);

      Assert.Equal(
         [
            new ChangedFileInfo { FilePath = "Shared/Two.cs", ChangeType = "Modified", ChangeCount = 1, NewText = preview ? TwoText : null },
            new ChangedFileInfo { FilePath = "App/Linked/Other.cs", ChangeType = "Added", ChangeCount = 1, NewText = preview ? OtherText : null },
         ],
         result.Data.ChangedFiles);
      Assert.Equal(
         preview ? [("Shared/Two.cs", MovedTypeSource)] : [("App/Linked/Other.cs", OtherText), ("Shared/Two.cs", TwoText)],
         SourceFilesOnDisk());
   }

   /// <summary>
   /// Loads a solution with one project, App, after it writes <paramref name="text"/> to <paramref name="relativePath"/>.
   /// </summary>
   /// <returns>The full path of the written file.</returns>
   private async Task<string> LoadAsync(string relativePath, string text, string compileItem = "")
   {
      // Outside the repo, MSBuild would otherwise build the solution with the newest installed SDK.
      File.Copy(Path.Combine(FindRepoRoot(), "global.json"), Path.Combine(_directory.FullPath, "global.json"));

      _directory.Write("App/App.csproj", $"""
         <Project Sdk="Microsoft.NET.Sdk">
           <PropertyGroup>
             <TargetFramework>net10.0</TargetFramework>
           </PropertyGroup>
           <ItemGroup>
             {compileItem}
           </ItemGroup>
         </Project>
         """);
      var filePath = _directory.Write(relativePath, text);
      var solutionPath = _directory.Write("App.slnx", """
         <Solution>
           <Project Path="App/App.csproj" />
         </Solution>
         """);

      await TestFixtureRestore.EnsureRestoredAsync(solutionPath);
      await _workspace.LoadSolutionAsync(solutionPath, CT);
      return filePath;
   }

   private async Task<ToolResult<ApplyCodeActionResponse>> ApplyAsync(
      string filePath, int line, int column, string title, bool preview)
   {
      var result = await new ApplyCodeActionTool(_workspace).ApplyCodeActionAsync(
         new PositionTarget { FilePath = filePath, Line = line, Column = column }, new TitleSelection { Title = title }, preview, CT);

      Assert.Equal((title, preview, !preview), (result.Data.ActionTitle, result.Data.Preview, result.Data.Applied));
      return result;
   }

   /// <summary>
   /// Returns the path, with '/' separators, and the text of each source file outside the build output.
   /// </summary>
   private List<(string Path, string Text)> SourceFilesOnDisk() =>
      [.. Directory.EnumerateFiles(_directory.FullPath, "*.cs", SearchOption.AllDirectories)
         .Select(path => (Path: PathUtils.NormalizePath(Path.GetRelativePath(_directory.FullPath, path)), Text: File.ReadAllText(path)))
         .Where(file => !file.Path.StartsWith("App/obj/", StringComparison.Ordinal))
         .OrderBy(file => file.Path, StringComparer.Ordinal)];

   private static string FindRepoRoot()
   {
      for (var dir = Directory.GetCurrentDirectory(); dir is not null; dir = Directory.GetParent(dir)?.FullName)
      {
         if (File.Exists(Path.Combine(dir, "global.json")) && Directory.Exists(Path.Combine(dir, "tests", "TestFixtures")))
            return dir;
      }

      throw new InvalidOperationException("Could not find the repository root");
   }
}
