using System.Text;
using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Editing;
using DotLens.Tools.Refactoring;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DotLens.Tests.Refactoring;

/// <summary>
/// Covers the code actions that rename or move a file, in projects on disk with one or two target frameworks.
/// </summary>
public sealed class ApplyCodeActionFileMoveTests : IDisposable
{
   private const string OneFramework = "<TargetFramework>net10.0</TargetFramework>";

   private const string TwoFrameworks = "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>";

   private const string ListsFiles = "\n    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>";

   private const string RenamedText = "namespace App;\n\npublic class Other\n{\n}\n";

   private const string TwoText = "namespace App;\n\npublic class Two\n{\n}\n";

   private const string Net10FolderItem = """<Compile Remove="Net10/**" Condition="'$(TargetFramework)' != 'net10.0'" />""";

   private const string MovedText = "namespace App.Sub;\n\npublic class Two\n{\n}\n";

   private const string RenameTitle = "Rename file to Other.cs";

   private const string MoveTitle = "Move file to 'Sub'";

   private const string OnePathHint = "Rename or move the files on disk and call reload_solution.";

   private const string WrittenHint = "Rename or delete that file first.";

   private readonly TempDirectory _directory = new();

   private readonly WorkspaceManager _workspace = new(NullLogger<WorkspaceManager>.Instance, Options.Create(new DotLensOptions()));

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   private string TwoPath => FullPath("App/Two.cs");

   private string OtherPath => FullPath("App/Other.cs");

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
   [InlineData(true, OneFramework, true)]
   [InlineData(true, OneFramework, false)]
   [InlineData(true, TwoFrameworks, true)]
   [InlineData(true, TwoFrameworks, false)]
   [InlineData(false, OneFramework, true)]
   [InlineData(false, OneFramework, false)]
   [InlineData(false, TwoFrameworks, true)]
   [InlineData(false, TwoFrameworks, false)]
   public async Task RenamesOrMovesAFile_OfAProjectThatGlobsItsFiles_AddsTheNewFileAndRemovesTheOld(bool renames, string frameworks, bool preview)
   {
      var text = renames ? RenamedText : MovedText;
      var newPath = renames ? "App/Other.cs" : "App/Sub/Two.cs";
      var projectText = ProjectText(frameworks);
      await LoadAsync(projectText, ("App/Two.cs", text));
      var projectBytes = await File.ReadAllBytesAsync(FullPath("App/App.csproj"), CT);
      var documentsBefore = await DocumentsAsync();

      var result = await (renames ? RenameAsync(TwoPath, preview) : MoveAsync(TwoPath, preview));

      Assert.Equal(
         [
            new ChangedFileInfo { FilePath = newPath, ChangeType = "Added", ChangeCount = 1, NewText = preview ? text : null },
            new ChangedFileInfo { FilePath = "App/Two.cs", ChangeType = "Removed", ChangeCount = 1 },
         ],
         result.ChangedFiles);
      Assert.Equal(projectBytes, await File.ReadAllBytesAsync(FullPath("App/App.csproj"), CT));
      Assert.Equal([("App/App.csproj", projectText), (preview ? "App/Two.cs" : newPath, text)], FilesOnDisk());
      if (preview)
         Assert.Equal(documentsBefore, await DocumentsAsync());
      else
         AssertHeldBy(newPath, frameworks == OneFramework ? ["App"] : ["App(net10.0)", "App(net11.0)"]);
      await AssertSameAsAfterReloadAsync();
   }

   [Theory]
   [InlineData(OneFramework)]
   [InlineData(TwoFrameworks)]
   public async Task RenamesOrMovesAFile_OfAProjectThatListsItsFiles_ListsTheNewFile(string frameworks)
   {
      var projectText = ProjectText(frameworks + ListsFiles, """<Compile Include="Two.cs" />""").TrimEnd();
      await LoadAsync(projectText, ("App/Two.cs", RenamedText));

      var result = await RenameAsync(TwoPath, preview: false);

      Assert.Equal([("App/Other.cs", "Added"), ("App/Two.cs", "Removed")], result.ChangedFiles.Select(file => (file.FilePath, file.ChangeType)));
      Assert.Equal(
         [("App/App.csproj", projectText.Replace("Two.cs", "Other.cs", StringComparison.Ordinal)), ("App/Other.cs", RenamedText)],
         FilesOnDisk());
      await AssertSameAsAfterReloadAsync();
   }

   /// <summary>
   /// The workspace saves the project file with the platform's line ending.
   /// </summary>
   [Theory]
   [InlineData("\n")]
   [InlineData("\r\n")]
   public async Task RenamesOrMovesAFile_OfAProjectThatListsItsFiles_KeepsTheProjectFilesLineEndings(string newLine)
   {
      var projectText = ProjectText(OneFramework + ListsFiles, """<Compile Include="Two.cs" />""").TrimEnd().Replace("\n", newLine, StringComparison.Ordinal);
      await LoadAsync(projectText, ("App/Two.cs", RenamedText));

      await RenameAsync(TwoPath, preview: false);

      Assert.Equal(
         [("App/App.csproj", projectText.Replace("Two.cs", "Other.cs", StringComparison.Ordinal)), ("App/Other.cs", RenamedText)],
         FilesOnDisk());
      await AssertSameAsAfterReloadAsync();
   }

   /// <summary>
   /// MSBuild saves a project file in its own format, with other white space and a byte order mark.
   /// </summary>
   [Fact]
   public async Task RenamesOrMovesAFile_OfAProjectInItsOwnFormat_KeepsTheProjectFilesBytes()
   {
      var projectText = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n\r\n\t<!-- Frameworks -->\r\n\t<PropertyGroup>\r\n\t\t"
         + TwoFrameworks + "<Nullable>enable</Nullable>\r\n\t</PropertyGroup>\r\n\r\n</Project>\r\n";
      await LoadAsync(projectText, ("App/Two.cs", RenamedText));
      var projectBytes = await File.ReadAllBytesAsync(FullPath("App/App.csproj"), CT);

      await RenameAsync(TwoPath, preview: false);

      Assert.Equal(projectBytes, await File.ReadAllBytesAsync(FullPath("App/App.csproj"), CT));
      Assert.Equal([("App/App.csproj", projectText), ("App/Other.cs", RenamedText)], FilesOnDisk());
      await AssertSameAsAfterReloadAsync();
   }

   /// <summary>
   /// MSBuild puts the Compile item of an added file in an item group that has no elements.
   /// </summary>
   [Theory]
   [InlineData(OneFramework, "<!-- Keep. -->")]
   [InlineData(TwoFrameworks, "<!-- Keep. -->")]
   [InlineData(TwoFrameworks, "")]
   public async Task RenamesOrMovesAFile_OfAProjectWithAnItemGroupWithoutElements_KeepsTheProjectFilesBytes(string frameworks, string content)
   {
      var projectText = ProjectText(frameworks, content.Length > 0 ? content : "\n");
      await LoadAsync(projectText, ("App/Two.cs", RenamedText));

      await RenameAsync(TwoPath, preview: false);

      Assert.Equal(Encoding.UTF8.GetBytes(projectText), await File.ReadAllBytesAsync(FullPath("App/App.csproj"), CT));
      Assert.Equal([("App/App.csproj", projectText), ("App/Other.cs", RenamedText)], FilesOnDisk());
      await AssertSameAsAfterReloadAsync();
   }

   /// <summary>
   /// The project file needs an edit, because it lists the renamed file.
   /// </summary>
   [Fact]
   public async Task RenamesOrMovesAFile_OfAProjectThatListsItsFilesAndHasAnItemGroupWithoutElements_KeepsTheGroup()
   {
      var projectText = ProjectText(TwoFrameworks + ListsFiles, """<Compile Include="Two.cs" />""")
         .Replace("</Project>\n", "  <ItemGroup>\n    <!-- Keep. -->\n  </ItemGroup>\n</Project>", StringComparison.Ordinal);
      await LoadAsync(projectText, ("App/Two.cs", RenamedText));

      await RenameAsync(TwoPath, preview: false);

      Assert.Equal(
         [("App/App.csproj", projectText.Replace("Two.cs", "Other.cs", StringComparison.Ordinal)), ("App/Other.cs", RenamedText)],
         FilesOnDisk());
      await AssertSameAsAfterReloadAsync();
   }

   /// <summary>
   /// The project file needs an edit for the project reference, and none for the added file.
   /// </summary>
   [Fact]
   public async Task RenamesOrMovesAFile_WithAProjectReferenceAndAnItemGroupWithoutElements_KeepsTheGroup()
   {
      await LoadAsync(
         ProjectText(OneFramework, "<!-- Keep. -->"), ("App/Two.cs", RenamedText), ("Lib/Lib.csproj", ProjectText(OneFramework)));
      var solution = _workspace.EnsureSolutionLoaded();
      var two = Assert.Single(DocumentsAt(TwoPath));
      var lib = Assert.Single(solution.Projects, project => project.Name == "Lib");

      await ApplyAsync(solution.WithDocumentName(two.Id, "Other.cs").AddProjectReference(two.Project.Id, new ProjectReference(lib.Id)));

      var (_, projectText) = FilesOnDisk()[0];
      Assert.Contains("<!-- Keep. -->", projectText);
      Assert.Contains("<ProjectReference", projectText);
      Assert.DoesNotContain("<Compile", projectText);
      await AssertSameAsAfterReloadAsync();
   }

   [Theory]
   [InlineData("utf-8", false, "\n")]
   [InlineData("utf-8", true, "\n")]
   [InlineData("utf-8", false, "\r\n")]
   [InlineData("utf-8", true, "\r\n")]
   [InlineData("utf-16", true, "\r\n")]
   [InlineData("windows-1252", false, "\r\n")]
   public async Task RenamesOrMovesAFile_WithItsOwnEncodingAndLineEndings_KeepsItsBytes(string encodingName, bool preamble, string newLine)
   {
      var encoding = encodingName == "windows-1252"
         ? CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? throw new InvalidOperationException("windows-1252 is not available")
         : Encoding.GetEncoding(encodingName);
      byte[] bytes = [
         .. preamble ? encoding.GetPreamble() : [],
         .. encoding.GetBytes(("// café\n" + RenamedText).Replace("\n", newLine, StringComparison.Ordinal))];
      _directory.Write("App/Two.cs", "");
      await File.WriteAllBytesAsync(TwoPath, bytes, CT);
      await LoadAsync(ProjectText(TwoFrameworks));

      await ApplyAsync(TwoPath, line: 4, column: 14, RenameTitle, preview: false);

      Assert.False(File.Exists(TwoPath));
      Assert.Equal(bytes, await File.ReadAllBytesAsync(OtherPath, CT));
   }

   /// <summary>
   /// write_file creates the file without a byte order mark.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenamesOrMovesAFile_ThatWriteFileCreated_KeepsItsBytes(bool renames)
   {
      var text = renames ? RenamedText : MovedText;
      await LoadAsync(ProjectText(TwoFrameworks));
      Assert.True((await new WriteFileTool(_workspace).WriteFileAsync(TwoPath, text, CT)).Data.IsNewFile);

      await (renames ? RenameAsync(TwoPath, preview: false) : MoveAsync(TwoPath, preview: false));

      Assert.False(File.Exists(TwoPath));
      Assert.Equal(Encoding.UTF8.GetBytes(text), await File.ReadAllBytesAsync(renames ? OtherPath : FullPath("App/Sub/Two.cs"), CT));
   }

   /// <summary>
   /// An edit that no sync_documents read would otherwise be lost with the old file.
   /// </summary>
   [Fact]
   public async Task RenamesOrMovesAFile_EditedOnDiskSinceTheLoad_KeepsTheEdit()
   {
      await LoadAsync(ProjectText(TwoFrameworks), ("App/Two.cs", RenamedText));
      var editedText = RenamedText.Replace("{\n}", "{\n    public int Size;\n}", StringComparison.Ordinal);
      await File.WriteAllTextAsync(TwoPath, editedText, CT);

      var preview = await RenameAsync(TwoPath, preview: true);
      await RenameAsync(TwoPath, preview: false);

      Assert.Equal([editedText, null], preview.ChangedFiles.Select(file => file.NewText));
      Assert.False(File.Exists(TwoPath));
      Assert.Equal(editedText, await File.ReadAllTextAsync(OtherPath, CT));
      await AssertSameAsAfterReloadAsync();
   }

   /// <summary>
   /// The loaded text is UTF-8, but the file on disk is not.
   /// </summary>
   [Fact]
   public async Task RenamesOrMovesAFile_ThatIsNoLongerUtf8_KeepsItsBytes()
   {
      await LoadAsync(ProjectText(OneFramework));
      await new WriteFileTool(_workspace).WriteFileAsync(TwoPath, RenamedText, CT);
      byte[] bytes = [.. Encoding.UTF8.GetBytes(RenamedText + "// caf"), 0xE9, (byte)'\n'];
      await File.WriteAllBytesAsync(TwoPath, bytes, CT);

      await RenameAsync(TwoPath, preview: false);

      Assert.False(File.Exists(TwoPath));
      Assert.Equal(bytes, await File.ReadAllBytesAsync(OtherPath, CT));
   }

   [Theory]
   [InlineData(true, true)]
   [InlineData(true, false)]
   [InlineData(false, true)]
   [InlineData(false, false)]
   public async Task RenamesOrMovesAFile_OverAnExistingFile_IsRefused(bool renames, bool targetInProject)
   {
      var newPath = renames ? "App/Other.cs" : "App/Sub/Two.cs";
      var item = targetInProject ? "" : $"""<Compile Remove="{newPath["App/".Length..]}" />""";
      await LoadAsync(ProjectText(OneFramework, item), ("App/Two.cs", renames ? RenamedText : MovedText), (newPath, "// Keep.\n"));

      var ex = await AssertRefusedAsync(() => renames ? RenameAsync(TwoPath, preview: false) : MoveAsync(TwoPath, preview: false));

      Assert.Equal($"Cannot {(renames ? "rename" : "move")} App/Two.cs to {newPath}: {newPath} already exists.", ex.Message);
      Assert.Equal(WrittenHint, ex.Hint);
   }

   [Theory]
   [InlineData("Third.cs", "Third.cs", OneFramework)]
   [InlineData("Third.cs", "Third.cs", TwoFrameworks)]
   [InlineData("Third.cs", "THIRD.cs", OneFramework)]
   public async Task RenamesOrMovesAFile_TwoFilesToOnePath_IsRefused(string firstName, string secondName, string frameworks)
   {
      await LoadAsync(ProjectText(frameworks), ("App/Two.cs", RenamedText), ("App/Use.cs", "class Use;\n"));
      var changed = _workspace.EnsureSolutionLoaded()
         .WithDocumentName(DocumentsAt(TwoPath)[0].Id, firstName)
         .WithDocumentName(DocumentsAt(FullPath("App/Use.cs"))[0].Id, secondName);

      var ex = await AssertRefusedAsync(() => ApplyAsync(changed));

      Assert.Equal($"Cannot rename App/Two.cs to App/{firstName}: the action also renames App/Use.cs to that path.", ex.Message);
      Assert.Equal(OnePathHint, ex.Hint);
   }

   [Fact]
   public async Task RenamesOrMovesAFile_TwoMovesToOnePath_IsRefused()
   {
      await LoadAsync(ProjectText(OneFramework), ("App/A/Two.cs", "class A;\n"), ("App/B/Two.cs", "class B;\n"));
      var changed = _workspace.EnsureSolutionLoaded();
      foreach (var document in new[] { Assert.Single(DocumentsAt(FullPath("App/A/Two.cs"))), Assert.Single(DocumentsAt(FullPath("App/B/Two.cs"))) })
      {
         changed = changed.RemoveDocument(document.Id)
            .AddDocument(DocumentId.CreateNewId(document.Project.Id), "Two.cs", await document.GetTextAsync(CT));
      }

      var ex = await AssertRefusedAsync(() => ApplyAsync(changed));

      Assert.Equal("Cannot move App/A/Two.cs to App/Two.cs: the action also moves App/B/Two.cs to that path.", ex.Message);
      Assert.Equal(OnePathHint, ex.Hint);
   }

   [Fact]
   public async Task RenamesOrMovesAFile_ToThePathOfAFileThatTheActionAdds_IsRefused()
   {
      await LoadAsync(ProjectText(OneFramework), ("App/Two.cs", RenamedText));
      var two = Assert.Single(DocumentsAt(TwoPath));
      var changed = _workspace.EnsureSolutionLoaded()
         .WithDocumentName(two.Id, "Other.cs")
         .AddDocument(DocumentId.CreateNewId(two.Project.Id), "Other.cs", "class Added;\n");

      var ex = await AssertRefusedAsync(() => ApplyAsync(changed));

      Assert.Equal("Cannot rename App/Two.cs to App/Other.cs: the action also adds a file at that path.", ex.Message);
      Assert.Equal(OnePathHint, ex.Hint);
   }

   [Fact]
   public async Task RenamesOrMovesAFile_WithAnotherRenameAndAnAddedFileAtOtherPaths_WritesEach()
   {
      await LoadAsync(ProjectText(TwoFrameworks), ("App/Two.cs", RenamedText), ("App/Use.cs", "class Use;\n"));
      var two = DocumentsAt(TwoPath)[0];

      await ApplyAsync(_workspace.EnsureSolutionLoaded()
         .WithDocumentName(two.Id, "Other.cs")
         .WithDocumentName(DocumentsAt(FullPath("App/Use.cs"))[0].Id, "Third.cs")
         .AddDocument(DocumentId.CreateNewId(two.Project.Id), "Added.cs", SourceText.From("class Added;\n", new UTF8Encoding(false))));

      Assert.Equal(
         [
            ("App/Added.cs", "class Added;\n"),
            ("App/App.csproj", ProjectText(TwoFrameworks)),
            ("App/Other.cs", RenamedText),
            ("App/Third.cs", "class Use;\n"),
         ],
         FilesOnDisk());
      await AssertSameAsAfterReloadAsync();
   }

   /// <summary>
   /// The action renames or moves every copy itself.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenamesOrMovesAFile_InEveryFrameworkItself_GivesTheResultOfOneCopy(bool renames)
   {
      var projectText = ProjectText(TwoFrameworks);
      var newPath = renames ? "App/Other.cs" : "App/Sub/Two.cs";
      await LoadAsync(projectText, ("App/Two.cs", RenamedText), ("App/Use.cs", "class Use;\n"));
      var solution = _workspace.EnsureSolutionLoaded();
      var changed = await RenameOrMoveEveryCopyAsync(solution, renames);

      var listed = await RefactoringHelpers.GetChangedFilesAsync(
         solution, (await FileMovePlan.CreateAsync(solution, changed, CT)).Solution, includeText: true, CT);
      await ApplyAsync(changed);

      Assert.Equal(
         [(FileChangeType.Added, newPath, RenamedText), (FileChangeType.Removed, "App/Two.cs", null)],
         listed.Select(file => (file.ChangeType, _workspace.FormatPath(file.FilePath), file.NewText)));
      Assert.Equal([("App/App.csproj", projectText), (newPath, RenamedText), ("App/Use.cs", "class Use;\n")], FilesOnDisk());
      AssertHeldBy(newPath, "App(net10.0)", "App(net11.0)");
      await AssertSameAsAfterReloadAsync();
   }

   /// <summary>
   /// The action renames or moves every copy itself, and net11.0 excludes the new path. The preview still lists one
   /// copy's result.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenamesOrMovesAFile_InEveryFrameworkItselfToAPathThatAFrameworkExcludes_IsRefused(bool renames)
   {
      var newPath = renames ? "App/Other.cs" : "App/Sub/Two.cs";
      var item = $"""<Compile Remove="{newPath["App/".Length..]}" Condition="'$(TargetFramework)' == 'net11.0'" />""";
      await LoadAsync(ProjectText(TwoFrameworks, item), ("App/Two.cs", RenamedText), ("App/Use.cs", "class Use;\n"));
      var solution = _workspace.EnsureSolutionLoaded();
      var changed = await RenameOrMoveEveryCopyAsync(solution, renames);

      var listed = await RefactoringHelpers.GetChangedFilesAsync(
         solution, (await FileMovePlan.CreateAsync(solution, changed, CT)).Solution, includeText: true, CT);
      var ex = await AssertRefusedAsync(() => ApplyAsync(changed));

      Assert.Equal(
         [(FileChangeType.Added, newPath, RenamedText), (FileChangeType.Removed, "App/Two.cs", null)],
         listed.Select(file => (file.ChangeType, _workspace.FormatPath(file.FilePath), file.NewText)));
      Assert.Equal(
         $"Cannot {(renames ? "rename" : "move")} App/Two.cs to {newPath}: it is compiled for App(net10.0), App(net11.0) "
            + "and would be compiled for App(net10.0).",
         ex.Message);
   }

   /// <summary>
   /// The names of one file when the file system ignores letter case, and of two files when it does not.
   /// </summary>
   [Fact]
   public async Task RenamesOrMovesAFile_ToANameThatDiffersInLetterCase_KeepsTheFile()
   {
      await LoadAsync(ProjectText(OneFramework), ("App/other.cs", RenamedText));
      var oldPath = FullPath("App/other.cs");

      if (_directory.RespectsCase)
      {
         var result = await RenameAsync(oldPath, preview: false);

         Assert.Equal([("App/Other.cs", "Added"), ("App/other.cs", "Removed")], result.ChangedFiles.Select(file => (file.FilePath, file.ChangeType)));
         Assert.Equal([("App/App.csproj", ProjectText(OneFramework)), ("App/Other.cs", RenamedText)], FilesOnDisk());
         await AssertSameAsAfterReloadAsync();
      }
      else
      {
         var ex = await AssertRefusedAsync(() => RenameAsync(oldPath, preview: false));

         Assert.Equal("Cannot rename App/other.cs to App/Other.cs: the file system ignores letter case, so both paths name one file.", ex.Message);
         Assert.Equal("Rename the file on disk and call reload_solution.", ex.Hint);
      }
   }

   [Theory]
   [InlineData("""<Compile Include="../Shared/Two.cs" Link="Linked/Two.cs" />""", "App/Linked/Other.cs")]
   [InlineData("""<Compile Include="../Shared/Two.cs" />""", "App/Other.cs")]
   public async Task RenamesOrMovesAFile_ThatIsLinked_RefusesARename(string item, string newPath)
   {
      await LoadAsync(ProjectText(TwoFrameworks, item), ("Shared/Two.cs", RenamedText));

      var ex = await AssertRefusedAsync(() => RenameAsync(FullPath("Shared/Two.cs"), preview: false));

      Assert.Equal(
         $"Cannot rename Shared/Two.cs to {newPath}: the project links the file from another directory, so the rename would also move it.", ex.Message);
      Assert.Equal("Rename the file on disk, edit the project file and call reload_solution.", ex.Hint);
   }

   /// <summary>
   /// The action also edits the file's copy in net11.0 and another file.
   /// </summary>
   [Fact]
   public async Task RenamesOrMovesAFile_WithOtherEdits_WritesEachChange()
   {
      var projectText = ProjectText(TwoFrameworks);
      await LoadAsync(projectText, ("App/Two.cs", RenamedText), ("App/Use.cs", "namespace App;\n"));
      var solution = _workspace.EnsureSolutionLoaded();
      var editedText = RenamedText + "// Edited.\n";
      var changed = RenameWithOtherEdits(solution, editedText);

      var plan = await FileMovePlan.CreateAsync(solution, changed, CT);
      var listed = await RefactoringHelpers.GetChangedFilesAsync(solution, plan.Solution, includeText: true, CT);
      using (await _workspace.WriteLock.AcquireAsync(CT))
         Assert.True(plan.ApplyTo(_workspace, CT));

      Assert.Equal(
         [
            (FileChangeType.Modified, "App/Use.cs", "namespace App;\n\n// Used.\n"),
            (FileChangeType.Added, "App/Other.cs", editedText),
            (FileChangeType.Removed, "App/Two.cs", null),
         ],
         listed.Select(file => (file.ChangeType, _workspace.FormatPath(file.FilePath), file.NewText)));
      Assert.Equal(
         [("App/App.csproj", projectText), ("App/Other.cs", editedText), ("App/Use.cs", "namespace App;\n\n// Used.\n")],
         FilesOnDisk());
      Assert.Equal(Encoding.UTF8.GetBytes(editedText), await File.ReadAllBytesAsync(OtherPath, CT));
      AssertHeldBy("App/Other.cs", "App(net10.0)", "App(net11.0)");
      await AssertSameAsAfterReloadAsync();
   }

   /// <summary>
   /// The action also edits the file's copy in net11.0 and another file, and net11.0 excludes the new name.
   /// </summary>
   [Fact]
   public async Task RenamesOrMovesAFile_WithOtherEditsInAProjectThatExcludesTheNewName_IsRefused()
   {
      var projectText = ProjectText(TwoFrameworks, """<Compile Remove="Other.cs" Condition="'$(TargetFramework)' == 'net11.0'" />""");
      await LoadAsync(projectText, ("App/Two.cs", RenamedText), ("App/Use.cs", "namespace App;\n"));
      var solution = _workspace.EnsureSolutionLoaded();
      var changed = RenameWithOtherEdits(solution, RenamedText + "// Edited.\n");

      var ex = await AssertRefusedAsync(() => ApplyAsync(changed));

      Assert.Equal(
         "Cannot rename App/Two.cs to App/Other.cs: it is compiled for App(net10.0), App(net11.0) and would be compiled for App(net10.0).",
         ex.Message);
   }

   [Fact]
   public async Task RenamesOrMovesAFile_LaterChangesOfTheFile_Work()
   {
      await LoadAsync(ProjectText(TwoFrameworks), ("App/Two.cs", RenamedText));
      await RenameAsync(TwoPath, preview: false);

      var edited = await new EditFileTool(_workspace).EditFileAsync(
         OtherPath, [new EditOperation { Find = "{\n}", Replace = "{\n    public int Size;\n}" }], CT);
      Assert.Equal((true, 0), (edited.Data.Applied, edited.Data.ErrorCount));
      var renamed = await new RenameSymbolTool(_workspace, new SymbolLookupService(_workspace)).RenameSymbolAsync(
         new LookupByName { Name = "Other" }, "Two", preview: false, cancellationToken: CT);
      Assert.True(renamed.Data.Applied);
      var back = await ApplyAsync(OtherPath, line: 3, column: 14, "Rename file to Two.cs", preview: false);

      Assert.Equal([("App/Two.cs", "Added"), ("App/Other.cs", "Removed")], back.ChangedFiles.Select(file => (file.FilePath, file.ChangeType)));
      Assert.Equal(
         [("App/App.csproj", ProjectText(TwoFrameworks)), ("App/Two.cs", "namespace App;\n\npublic class Two\n{\n    public int Size;\n}\n")],
         FilesOnDisk());
      AssertHeldBy("App/Two.cs", "App(net10.0)", "App(net11.0)");
      await AssertSameAsAfterReloadAsync();
   }

   /// <summary>
   /// A removed and an added document count as a move only when they have one name and one text.
   /// </summary>
   [Theory]
   [InlineData("Two.cs", "// Other text.\n")]
   [InlineData("Third.cs", RenamedText)]
   public async Task RenamesOrMovesAFile_RemovalAndAdditionThatAreNoMove_AreLeftAlone(string addedName, string addedText)
   {
      await LoadAsync(ProjectText(TwoFrameworks), ("App/Two.cs", RenamedText));
      var solution = _workspace.EnsureSolutionLoaded();
      var two10 = Assert.Single(DocumentsAt(TwoPath), document => document.Project.Name == "App(net10.0)");
      var changed = solution.RemoveDocument(two10.Id)
         .AddDocument(DocumentId.CreateNewId(two10.Project.Id), addedName, SourceText.From(addedText), ["Sub"]);

      var plan = await FileMovePlan.CreateAsync(solution, changed, CT);

      Assert.Same(changed, plan.Solution);
      plan.ThrowIfUnsafe(_workspace.FormatPath);
      ToolException ex;
      using (await _workspace.WriteLock.AcquireAsync(CT))
         ex = Assert.Throws<ToolException>(() => _workspace.ApplyChanges(plan.Solution, CT));
      Assert.Equal(
         "Cannot remove App/Two.cs from project App(net10.0): project App(net11.0) has the same project file and still compiles it.", ex.Message);
   }

   [Fact]
   public async Task RenameOrMoveAcrossFrameworks_OutOfAFrameworkSuffix_IsRefused()
   {
      var items = """
         <Compile Remove="**/*.net10.cs" Condition="'$(TargetFramework)' != 'net10.0'" />
             <Compile Remove="**/*.net11.cs" Condition="'$(TargetFramework)' != 'net11.0'" />
         """;
      await LoadAsync(ProjectText(TwoFrameworks, items), ("App/Two.net10.cs", TwoText), ("App/Two.net11.cs", TwoText));

      await AssertRefusedAcrossFrameworksAsync(
         "App/Two.net10.cs", "Rename file to Two.cs", "App/Two.cs", "App(net10.0)", "App(net10.0), App(net11.0)");
   }

   [Fact]
   public async Task RenameOrMoveAcrossFrameworks_OutOfAConditionalWildcardInclude_IsRefused()
   {
      var items = """
         <Compile Remove="**/*.cs" />
             <Compile Include="**/*.net10.cs" Condition="'$(TargetFramework)' == 'net10.0'" />
         """;
      await LoadAsync(ProjectText(TwoFrameworks, items), ("App/Two.net10.cs", TwoText));

      await AssertRefusedAcrossFrameworksAsync(
         "App/Two.net10.cs", "Rename file to Two.cs", "App/Two.cs", "App(net10.0)", "App(net10.0), App(net11.0)");
   }

   [Fact]
   public async Task RenameOrMoveAcrossFrameworks_OutOfAFrameworkFolder_IsRefused()
   {
      await LoadAsync(ProjectText(TwoFrameworks, Net10FolderItem), ("App/Net10/Two.cs", TwoText));

      await AssertRefusedAcrossFrameworksAsync(
         "App/Net10/Two.cs", "Move file to project root folder", "App/Two.cs", "App(net10.0)", "App(net10.0), App(net11.0)");
   }

   [Fact]
   public async Task RenameOrMoveAcrossFrameworks_OfAConditionalCompileItem_IsRefused()
   {
      var item = """<Compile Include="Two.cs" Condition="'$(TargetFramework)' == 'net10.0'" />""";
      await LoadAsync(ProjectText(TwoFrameworks + ListsFiles, item), ("App/Two.cs", RenamedText));

      await AssertRefusedAcrossFrameworksAsync(
         "App/Two.cs", RenameTitle, "App/Other.cs", "App(net10.0)", "App(net10.0), App(net11.0)");
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameOrMoveAcrossFrameworks_ToAPathThatAFrameworkExcludes_IsRefused(bool renames)
   {
      var newPath = renames ? "App/Other.cs" : "App/Sub/Two.cs";
      var removed = renames ? "Other.cs" : "Sub/**";
      var item = $"""<Compile Remove="{removed}" Condition="'$(TargetFramework)' == 'net11.0'" />""";
      await LoadAsync(ProjectText(TwoFrameworks, item), ("App/Two.cs", renames ? RenamedText : MovedText));

      await AssertRefusedAcrossFrameworksAsync(
         "App/Two.cs", renames ? RenameTitle : MoveTitle, newPath, "App(net10.0), App(net11.0)", "App(net10.0)");
   }

   [Fact]
   public async Task RenameOrMoveAcrossFrameworks_InsideAFrameworkFolder_KeepsTheFrameworkAndApplies()
   {
      var projectText = ProjectText(TwoFrameworks, Net10FolderItem);
      await LoadAsync(projectText, ("App/Net10/Two.cs", RenamedText));

      var result = await RenameAsync(FullPath("App/Net10/Two.cs"), preview: false);

      Assert.Equal(
         [("App/Net10/Other.cs", "Added"), ("App/Net10/Two.cs", "Removed")], result.ChangedFiles.Select(file => (file.FilePath, file.ChangeType)));
      Assert.Equal([("App/App.csproj", projectText), ("App/Net10/Other.cs", RenamedText)], FilesOnDisk());
      AssertHeldBy("App/Net10/Other.cs", "App(net10.0)");
      await AssertSameAsAfterReloadAsync();
   }

   [Theory]
   [InlineData(true, OneFramework, "App")]
   [InlineData(true, TwoFrameworks, "App(net10.0)")]
   [InlineData(false, OneFramework, "App")]
   [InlineData(false, TwoFrameworks, "App(net10.0)")]
   public async Task RenameOrMoveOfASharedFile_ThatAnotherProjectLinks_IsRefused(bool renames, string frameworks, string refusingProject)
   {
      await LoadAsync(ProjectText(frameworks), ("App/Two.cs", renames ? RenamedText : MovedText), ("Lib/Lib.csproj", """
         <Project Sdk="Microsoft.NET.Sdk">
           <PropertyGroup>
             <TargetFramework>net10.0</TargetFramework>
           </PropertyGroup>
           <ItemGroup>
             <Compile Include="../App/Two.cs" />
           </ItemGroup>
         </Project>
         """));
      var solution = _workspace.EnsureSolutionLoaded();
      var two = Assert.Single(DocumentsAt(TwoPath), document => document.Project.Name == refusingProject);
      var changed = renames
         ? solution.WithDocumentName(two.Id, "Other.cs")
         : solution.RemoveDocument(two.Id).AddDocument(DocumentId.CreateNewId(two.Project.Id), "Two.cs", await two.GetTextAsync(CT), ["Sub"]);

      var ex = await AssertRefusedAsync(() => ApplyAsync(changed));

      Assert.Equal(
         $"Cannot remove App/Two.cs from project {refusingProject}: the project includes it by a wildcard, and project Lib still compiles it.", ex.Message);
   }

   /// <param name="properties">The target frameworks and other properties of the project.</param>
   private static string ProjectText(string properties, string item = "")
   {
      var itemGroup = item.Length == 0 ? "" : $"  <ItemGroup>\n    {item}\n  </ItemGroup>\n";
      return $"<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    {properties}\n  </PropertyGroup>\n{itemGroup}</Project>\n";
   }

   private string FullPath(string relativePath) => Path.Combine(_directory.FullPath, relativePath.Replace('/', Path.DirectorySeparatorChar));

   /// <summary>
   /// Writes and loads a solution with the project App, the files, and the projects among them.
   /// </summary>
   private async Task LoadAsync(string projectText, params (string RelativePath, string Text)[] files)
   {
      // Outside the repo, MSBuild would otherwise build the solution with the newest installed SDK.
      File.Copy(Path.Combine(FindRepoRoot(), "global.json"), FullPath("global.json"));

      _directory.Write("App/App.csproj", projectText);
      foreach (var (relativePath, text) in files)
         _directory.Write(relativePath, text);
      var projects = files.Select(file => file.RelativePath).Where(path => path.EndsWith(".csproj", StringComparison.Ordinal)).Prepend("App/App.csproj");
      var solutionPath = _directory.Write(
         "App.slnx", $"<Solution>\n{string.Concat(projects.Select(path => $"  <Project Path=\"{path}\" />\n"))}</Solution>\n");

      await TestFixtureRestore.EnsureRestoredAsync(solutionPath);
      await _workspace.LoadSolutionAsync(solutionPath, CT);
   }

   private Task<ApplyCodeActionResponse> RenameAsync(string filePath, bool preview) => ApplyAsync(filePath, line: 3, column: 14, RenameTitle, preview);

   private Task<ApplyCodeActionResponse> MoveAsync(string filePath, bool preview) => ApplyAsync(filePath, line: 1, column: 11, MoveTitle, preview);

   private async Task<ApplyCodeActionResponse> ApplyAsync(string filePath, int line, int column, string title, bool preview)
   {
      var result = await new ApplyCodeActionTool(_workspace).ApplyCodeActionAsync(
         new PositionTarget { FilePath = filePath, Line = line, Column = column }, new TitleSelection { Title = title }, preview, CT);
      Assert.Equal((title, !preview), (result.Data.ActionTitle, result.Data.Applied));
      return result.Data;
   }

   /// <summary>
   /// Applies an action's solution as apply_code_action does.
   /// </summary>
   private async Task ApplyAsync(Solution changed)
   {
      var plan = await FileMovePlan.CreateAsync(_workspace.EnsureSolutionLoaded(), changed, CT);
      using (await _workspace.WriteLock.AcquireAsync(CT))
         Assert.True(plan.ApplyTo(_workspace, CT));
   }

   /// <summary>
   /// Returns the solution with each copy of App/Two.cs renamed to Other.cs, or moved to the folder Sub.
   /// </summary>
   private async Task<Solution> RenameOrMoveEveryCopyAsync(Solution solution, bool renames)
   {
      var changed = solution;
      var copies = DocumentsAt(TwoPath);
      Assert.Equal(2, copies.Count);
      foreach (var copy in copies)
      {
         changed = renames
            ? changed.WithDocumentName(copy.Id, "Other.cs")
            : changed.RemoveDocument(copy.Id).AddDocument(DocumentId.CreateNewId(copy.Project.Id), "Two.cs", await copy.GetTextAsync(CT), ["Sub"]);
      }

      return changed;
   }

   /// <summary>
   /// Returns the solution with App/Two.cs renamed to Other.cs in net10.0 with <paramref name="editedText"/>, its copy in
   /// net11.0 edited, and App/Use.cs edited in net10.0.
   /// </summary>
   private Solution RenameWithOtherEdits(Solution solution, string editedText)
   {
      var two10 = Assert.Single(DocumentsAt(TwoPath), document => document.Project.Name == "App(net10.0)");
      var two11 = Assert.Single(DocumentsAt(TwoPath), document => document.Project.Name == "App(net11.0)");
      var use10 = Assert.Single(DocumentsAt(FullPath("App/Use.cs")), document => document.Project.Name == "App(net10.0)");
      return solution
         .WithDocumentName(two10.Id, "Other.cs")
         .WithDocumentText(two10.Id, SourceText.From(editedText))
         .WithDocumentText(two11.Id, SourceText.From("// Lost.\n"))
         .WithDocumentText(use10.Id, SourceText.From("namespace App;\n\n// Used.\n", new UTF8Encoding(false)));
   }

   /// <summary>
   /// Asserts that the change is refused and leaves the files on disk and the loaded solution as they were.
   /// </summary>
   private async Task<ToolException> AssertRefusedAsync(Func<Task> apply)
   {
      var solution = _workspace.EnsureSolutionLoaded();
      var files = FileBytesOnDisk();

      var ex = await Assert.ThrowsAsync<ToolException>(apply);

      Assert.Equal(ErrorCodes.ApplyChangesFailed, ex.Code);
      Assert.Equal(files, FileBytesOnDisk());
      Assert.Same(solution, _workspace.EnsureSolutionLoaded());
      Assert.Same(solution, _workspace.WorkspaceSolution);
      return ex;
   }

   /// <summary>
   /// Asserts that the preview lists the rename or move, and that applying it is refused because it changes which
   /// projects compile the file.
   /// </summary>
   /// <param name="oldFrameworks">The projects that compile the file, as the message lists them.</param>
   /// <param name="newFrameworks">The projects that would compile the new file, as the message lists them.</param>
   private async Task AssertRefusedAcrossFrameworksAsync(
      string oldPath, string title, string newPath, string oldFrameworks, string newFrameworks)
   {
      var renames = title.StartsWith("Rename", StringComparison.Ordinal);
      var (line, column) = renames ? (3, 14) : (1, 11);

      var preview = await ApplyAsync(FullPath(oldPath), line, column, title, preview: true);
      var ex = await AssertRefusedAsync(() => ApplyAsync(FullPath(oldPath), line, column, title, preview: false));

      Assert.Equal([(newPath, "Added"), (oldPath, "Removed")], preview.ChangedFiles.Select(file => (file.FilePath, file.ChangeType)));
      var verb = renames ? "rename" : "move";
      Assert.Equal($"Cannot {verb} {oldPath} to {newPath}: it is compiled for {oldFrameworks} and would be compiled for {newFrameworks}.", ex.Message);
      Assert.Equal($"{(renames ? "Rename" : "Move")} the file on disk, edit the project file and call reload_solution.", ex.Hint);
   }

   /// <summary>
   /// Returns the path, with '/' separators, and the text of each project file and source file outside the build output.
   /// </summary>
   /// <remarks>
   /// The text leaves out a byte order mark, which the workspace adds to a project file that it saves.
   /// </remarks>
   private List<(string Path, string Text)> FilesOnDisk() =>
      [.. Directory.EnumerateFiles(_directory.FullPath, "*.cs*", SearchOption.AllDirectories)
         .Select(path => (Path: PathUtils.NormalizePath(Path.GetRelativePath(_directory.FullPath, path)), Text: File.ReadAllText(path)))
         .Where(file => !file.Path.Contains("/obj/", StringComparison.Ordinal))
         .OrderBy(file => file.Path, StringComparer.Ordinal)];

   /// <summary>
   /// Returns the path, with '/' separators, and the bytes in Base64 of each file that <see cref="FilesOnDisk"/> returns.
   /// </summary>
   private List<(string Path, string Bytes)> FileBytesOnDisk() =>
      [.. FilesOnDisk().Select(file => (file.Path, Convert.ToBase64String(File.ReadAllBytes(FullPath(file.Path)))))];

   private List<Document> DocumentsAt(string filePath) =>
      [.. _workspace.EnsureSolutionLoaded().Projects.SelectMany(project => project.Documents).Where(document => document.FilePath == filePath)];

   private void AssertHeldBy(string relativePath, params string[] projectNames)
   {
      Assert.Same(_workspace.WorkspaceSolution, _workspace.EnsureSolutionLoaded());
      Assert.Equal(projectNames, DocumentsAt(FullPath(relativePath)).Select(document => document.Project.Name).Order(StringComparer.Ordinal));
   }

   private async Task AssertSameAsAfterReloadAsync()
   {
      var documents = await DocumentsAsync();

      await _workspace.LoadSolutionAsync(FullPath("App.slnx"), CT);

      Assert.Equal(await DocumentsAsync(), documents);
   }

   /// <summary>
   /// Returns the project, path, name, folders and text of each document, ordered by project and path.
   /// </summary>
   private async Task<List<(string Project, string? FilePath, string Name, string Folders, string Text)>> DocumentsAsync()
   {
      var documents = new List<(string Project, string? FilePath, string Name, string Folders, string Text)>();
      foreach (var document in _workspace.EnsureSolutionLoaded().Projects.SelectMany(project => project.Documents))
         documents.Add((document.Project.Name, document.FilePath, document.Name, string.Join('/', document.Folders), (await document.GetTextAsync(CT)).ToString()));
      Assert.NotEmpty(documents);
      return [.. documents.OrderBy(document => document.Project, StringComparer.Ordinal).ThenBy(document => document.FilePath, StringComparer.Ordinal)];
   }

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
