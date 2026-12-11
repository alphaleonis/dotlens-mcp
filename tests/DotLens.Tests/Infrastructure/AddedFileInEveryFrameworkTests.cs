using System.Text;
using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Editing;
using DotLens.Tools.Refactoring;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DotLens.Tests.Infrastructure;

/// <summary>
/// Covers which of the loaded projects App(net10.0) and App(net11.0), the target frameworks of one project file on disk,
/// hold a file that a tool adds.
/// </summary>
public sealed class AddedFileInEveryFrameworkTests : IDisposable
{
   private const string GlobProject = """
      <Project Sdk="Microsoft.NET.Sdk">
        <PropertyGroup>
          <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
        </PropertyGroup>
      </Project>
      """;

   private const string ListingProject = """
      <Project Sdk="Microsoft.NET.Sdk">
        <PropertyGroup>
          <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
          <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
        </PropertyGroup>
        <ItemGroup>
          <Compile Include="Two.cs" />
        </ItemGroup>
      </Project>
      """;

   private const string WildcardProject = """
      <Project Sdk="Microsoft.NET.Sdk">
        <PropertyGroup>
          <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
          <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
        </PropertyGroup>
        <ItemGroup>
          <Compile Include="*.cs" />
        </ItemGroup>
      </Project>
      """;

   private const string LinkingProject = """
      <Project Sdk="Microsoft.NET.Sdk">
        <PropertyGroup>
          <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
        </PropertyGroup>
        <ItemGroup>
          <Compile Include="../Shared/Two.cs" Link="Linked/Two.cs" />
        </ItemGroup>
      </Project>
      """;

   private const string UnsplitText = "namespace App;\n\npublic class Two\n{\n    public Other Value() => new Other();\n}\n\npublic class Other\n{\n}\n";

   private const string TwoText = "namespace App;\n\npublic class Two\n{\n    public Other Value() => new Other();\n}\n";

   private const string OtherText = "namespace App;\n\npublic class Other\n{\n}\n";

   private const string MoveTypeTitle = "Move type to Other.cs";

   private static readonly string[] BothProjects = ["App(net10.0)", "App(net11.0)"];

   private readonly TempDirectory _directory = new();

   private WorkspaceManager _workspace = CreateWorkspace(new DotLensOptions());

   public enum EvaluationFailure
   {
      BrokenProjectFile,
      NoTimeLeft,
   }

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   private string ProjectPath => Path.Combine(_directory.FullPath, "App", "App.csproj");

   private string TwoPath => Path.Combine(_directory.FullPath, "App", "Two.cs");

   private string OtherPath => Path.Combine(_directory.FullPath, "App", "Other.cs");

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
   [InlineData(GlobProject)]
   [InlineData(WildcardProject)]
   public async Task AddedFileInEveryFramework_CodeActionInAProjectThatIncludesTheFile_ReachesBothFrameworks(string projectText)
   {
      await LoadAsync(projectText, ("App/Two.cs", UnsplitText));

      await MoveTypeAsync(TwoPath);

      Assert.Equal((TwoText, OtherText), (await File.ReadAllTextAsync(TwoPath, CT), await File.ReadAllTextAsync(OtherPath, CT)));
      Assert.Equal(Encoding.UTF8.GetBytes(projectText), await File.ReadAllBytesAsync(ProjectPath, CT));
      await AssertHeldByAsync(OtherPath, BothProjects);
      Assert.Empty(await ErrorsAsync());
      await AssertSameAsAfterReloadAsync();
   }

   [Fact]
   public async Task AddedFileInEveryFramework_CodeActionInAProjectThatListsItsFiles_ReachesBothFrameworks()
   {
      await LoadAsync(ListingProject, ("App/Two.cs", UnsplitText));

      await MoveTypeAsync(TwoPath);

      Assert.Equal((TwoText, OtherText), (await File.ReadAllTextAsync(TwoPath, CT), await File.ReadAllTextAsync(OtherPath, CT)));
      // The workspace saves the project file it edits with a UTF-8 byte order mark.
      byte[] expectedBytes = [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(ListingProject.Replace("""
             <Compile Include="Two.cs" />

         """, """
             <Compile Include="Other.cs" />
             <Compile Include="Two.cs" />

         """, StringComparison.Ordinal))];
      Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(ProjectPath, CT));
      await AssertHeldByAsync(OtherPath, BothProjects);
      Assert.Empty(await ErrorsAsync());
      await AssertSameAsAfterReloadAsync();
   }

   /// <summary>
   /// The action runs on the copy of net10.0, which compiles the new file.
   /// </summary>
   [Fact]
   public async Task AddedFileInEveryFramework_CodeActionInAProjectThatExcludesTheFileFromOne_ReachesTheOther()
   {
      var projectText = ProjectThatExcludesOtherFrom("net11.0");
      await LoadAsync(projectText, ("App/Two.cs", UnsplitText));
      var two = Assert.Single(DocumentsAt(TwoPath), document => document.Project.Name == "App(net10.0)");
      var actions = await RefactoringHelpers.GetAllCodeActionsAtPositionAsync(
         two, UnsplitText.IndexOf("Other\n", StringComparison.Ordinal), endPosition: null, includeCodeFixes: false, includeRefactorings: true, CT);
      var operations = await Assert.Single(actions, candidate => candidate.action.Title == MoveTypeTitle).action.GetOperationsAsync(CT);

      using (await _workspace.WriteLock.AcquireAsync(CT))
         Assert.True(_workspace.ApplyChanges(Assert.Single(operations.OfType<ApplyChangesOperation>()).ChangedSolution, CT));

      // apply_code_action gives the added file the line ending of Two.cs; this test applies the action's solution directly.
      Assert.Equal(
         (TwoText, OtherText),
         (await File.ReadAllTextAsync(TwoPath, CT), (await File.ReadAllTextAsync(OtherPath, CT)).ReplaceLineEndings("\n")));
      Assert.Equal(Encoding.UTF8.GetBytes(projectText), await File.ReadAllBytesAsync(ProjectPath, CT));
      await AssertHeldByAsync(OtherPath, "App(net10.0)");
      Assert.Equal(["App(net11.0) CS0246 App/Two.cs:5:12", "App(net11.0) CS0246 App/Two.cs:5:33"], await ErrorsAsync());
      await AssertSameAsAfterReloadAsync();
   }

   [Fact]
   public async Task AddedFileInEveryFramework_CodeActionOnALinkedFile_ReachesBothFrameworks()
   {
      var twoPath = await LoadAsync(LinkingProject, ("Shared/Two.cs", UnsplitText));

      await MoveTypeAsync(twoPath);

      Assert.Equal(Encoding.UTF8.GetBytes(LinkingProject), await File.ReadAllBytesAsync(ProjectPath, CT));
      await AssertHeldByAsync(Path.Combine(_directory.FullPath, "App", "Linked", "Other.cs"), BothProjects);
      Assert.Empty(await ErrorsAsync());
      await AssertSameAsAfterReloadAsync();
   }

   /// <summary>
   /// The file is outside the project directory, so the project file lists it.
   /// </summary>
   [Theory]
   [InlineData("App(net10.0)")]
   [InlineData("App(net11.0)")]
   public async Task AddedFileInEveryFramework_FileOutsideTheProjectDirectoryAddedToOne_ReachesBothFrameworks(string addingProject)
   {
      await LoadAsync(GlobProject, ("App/Two.cs", TwoText));
      var solution = _workspace.EnsureSolutionLoaded();
      var project = Assert.Single(solution.Projects, candidate => candidate.Name == addingProject);
      var changed = solution.AddDocument(
         DocumentId.CreateNewId(project.Id), "Other.cs", SourceText.From(OtherText, new UTF8Encoding(false)), ["..", "Shared"]);

      using (await _workspace.WriteLock.AcquireAsync(CT))
         Assert.True(_workspace.ApplyChanges(changed, CT));

      await AssertHeldByAsync(Path.Combine(_directory.FullPath, "Shared", "Other.cs"), BothProjects);
      Assert.Empty(await ErrorsAsync());
      await AssertSameAsAfterReloadAsync();
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task AddedFileInEveryFramework_CodeAction_LaterWritesTreatTheCopiesAsOneFile(bool renames)
   {
      await LoadAsync(GlobProject, ("App/Two.cs", UnsplitText));
      await MoveTypeAsync(TwoPath);

      var (expectedTwo, expectedOther) = (TwoText, OtherText);
      if (renames)
      {
         expectedTwo = TwoText.Replace("Other", "Renamed", StringComparison.Ordinal);
         expectedOther = OtherText.Replace("Other", "Renamed", StringComparison.Ordinal);
         var renamed = await new RenameSymbolTool(_workspace, new SymbolLookupService(_workspace)).RenameSymbolAsync(
            new LookupByName { Name = "Other" }, "Renamed", preview: false, cancellationToken: CT);
         Assert.True(renamed.Data.Applied);
      }
      else
      {
         expectedOther = OtherText.Replace("{\n}", "{\n    public int Size;\n}", StringComparison.Ordinal);
         var edited = await new EditFileTool(_workspace).EditFileAsync(
            OtherPath, [new EditOperation { Find = "{\n}", Replace = "{\n    public int Size;\n}" }], CT);
         Assert.Equal((true, 0), (edited.Data.Applied, edited.Data.ErrorCount));
      }

      Assert.Equal((expectedTwo, expectedOther), (await File.ReadAllTextAsync(TwoPath, CT), await File.ReadAllTextAsync(OtherPath, CT)));
      Assert.Equal(Encoding.UTF8.GetBytes(GlobProject), await File.ReadAllBytesAsync(ProjectPath, CT));
      await AssertHeldByAsync(OtherPath, BothProjects);
      Assert.Empty(await ErrorsAsync());
      await AssertSameAsAfterReloadAsync();
   }

   [Theory]
   [InlineData(GlobProject)]
   [InlineData(WildcardProject)]
   public async Task AddedFileInEveryFramework_WriteFileInAProjectThatIncludesTheFile_ReachesBothFrameworks(string projectText)
   {
      await LoadAsync(projectText, ("App/Two.cs", "namespace App;\n"));

      var other = await new WriteFileTool(_workspace).WriteFileAsync(OtherPath, OtherText, CT);
      var two = await new WriteFileTool(_workspace).WriteFileAsync(TwoPath, TwoText, CT);

      Assert.Equal((true, "App/Other.cs", 0), (other.Data.IsNewFile, other.Data.FilePath, other.Data.ErrorCount));
      Assert.Equal((false, 0), (two.Data.IsNewFile, two.Data.ErrorCount));
      Assert.Equal(Encoding.UTF8.GetBytes(projectText), await File.ReadAllBytesAsync(ProjectPath, CT));
      Assert.Equal(Encoding.UTF8.GetBytes(OtherText), await File.ReadAllBytesAsync(OtherPath, CT));
      await AssertHeldByAsync(OtherPath, BothProjects);
      Assert.Empty(await ErrorsAsync());
      await AssertSameAsAfterReloadAsync();
   }

   /// <summary>
   /// The file uses a type that only net10.0 has, so write_file reports the error of net11.0 and names it.
   /// </summary>
   [Fact]
   public async Task AddedFileInEveryFramework_WriteFile_ReportsTheDiagnosticsOfBothFrameworks()
   {
      await LoadAsync(GlobProject, ("App/Two.cs", "#if !NET11_0_OR_GREATER\nnamespace App;\n\npublic class Only10\n{\n}\n#endif\n"));

      var result = await new WriteFileTool(_workspace).WriteFileAsync(
         OtherPath, "namespace App;\n\npublic class Other : Only10\n{\n}\n", CT);

      var diagnostic = Assert.Single(result.Data.Diagnostics);
      Assert.Equal(("CS0246", 3), (diagnostic.Id, diagnostic.Location.StartLine));
      Assert.Equal(["App(net11.0)"], diagnostic.Projects);
   }

   [Theory]
   [InlineData("net10.0", "App(net11.0)")]
   [InlineData("net11.0", "App(net10.0)")]
   public async Task AddedFileInEveryFramework_WriteFileOfAFileExcludedFromOne_ReachesTheOther(string excludedFrom, string expectedProject)
   {
      await LoadAsync(ProjectThatExcludesOtherFrom(excludedFrom), ("App/Two.cs", "namespace App;\n"));

      Document added;
      using (await _workspace.WriteLock.AcquireAsync(CT))
         added = await _workspace.AddDocumentAsync(OtherPath, OtherText, CT);

      Assert.Equal((expectedProject, OtherPath), (added.Project.Name, added.FilePath));
      Assert.Same(_workspace.EnsureSolutionLoaded(), added.Project.Solution);
      await AssertHeldByAsync(OtherPath, expectedProject);
      await AssertSameAsAfterReloadAsync();
   }

   [Fact]
   public async Task AddedFileInEveryFramework_WriteFileInAProjectThatListsItsFiles_ReachesOneFramework()
   {
      await LoadAsync(ListingProject, ("App/Two.cs", "namespace App;\n"));
      var firstProject = _workspace.EnsureSolutionLoaded().Projects.First().Name;

      var result = await new WriteFileTool(_workspace).WriteFileAsync(OtherPath, OtherText, CT);

      Assert.True(result.Data.IsNewFile);
      await AssertHeldByAsync(OtherPath, firstProject);
      Assert.Equal(Encoding.UTF8.GetBytes(ListingProject), await File.ReadAllBytesAsync(ProjectPath, CT));
   }

   [Theory]
   [InlineData(EvaluationFailure.BrokenProjectFile)]
   [InlineData(EvaluationFailure.NoTimeLeft)]
   public async Task AddedFileInEveryFramework_WriteFileWhenTheEvaluationFails_ReachesOneFramework(EvaluationFailure failure)
   {
      if (failure == EvaluationFailure.NoTimeLeft)
      {
         _workspace.Dispose();
         _workspace = CreateWorkspace(new DotLensOptions { TimeoutSeconds = 0 });
      }

      await LoadAsync(GlobProject, ("App/Two.cs", "namespace App;\n"));
      if (failure == EvaluationFailure.BrokenProjectFile)
         await File.WriteAllTextAsync(ProjectPath, """<Project Sdk="DotLens.Missing.Sdk" />""", CT);
      var firstProject = _workspace.EnsureSolutionLoaded().Projects.First().Name;

      var result = await new WriteFileTool(_workspace).WriteFileAsync(OtherPath, OtherText, CT);

      Assert.Equal((true, 0), (result.Data.IsNewFile, result.Data.ErrorCount));
      Assert.Equal(OtherText, await File.ReadAllTextAsync(OtherPath, CT));
      await AssertHeldByAsync(OtherPath, firstProject);
   }

   [Fact]
   public async Task AddedFileInEveryFramework_WriteFileCanceledDuringTheEvaluation_ReachesOneFramework()
   {
      await LoadAsync(GlobProject, ("App/Two.cs", "namespace App;\n"));
      var firstProject = _workspace.EnsureSolutionLoaded().Projects.First().Name;
      using var cts = CancellationTokenSource.CreateLinkedTokenSource(CT);
      var cancelTask = Task.Run(async () =>
      {
         while (new FileInfo(OtherPath) is not { Exists: true, Length: var length } || length != OtherText.Length)
            await Task.Delay(1, CT);

         // The write observes the token until it returns, and the evaluations take longer than this.
         await Task.Delay(100, CT);
         await cts.CancelAsync();
      }, CT);

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new WriteFileTool(_workspace).WriteFileAsync(OtherPath, OtherText, cts.Token));
      await cancelTask;

      Assert.Equal(OtherText, await File.ReadAllTextAsync(OtherPath, CT));
      await AssertHeldByAsync(OtherPath, firstProject);
   }

   private static WorkspaceManager CreateWorkspace(DotLensOptions options) => new(NullLogger<WorkspaceManager>.Instance, Options.Create(options));

   private static string ProjectThatExcludesOtherFrom(string targetFramework) => $"""
      <Project Sdk="Microsoft.NET.Sdk">
        <PropertyGroup>
          <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
        </PropertyGroup>
        <ItemGroup Condition="'$(TargetFramework)' == '{targetFramework}'">
          <Compile Remove="Other.cs" />
        </ItemGroup>
      </Project>
      """;

   /// <summary>
   /// Writes and loads a solution with the project App and one source file.
   /// </summary>
   /// <returns>The full path of the source file.</returns>
   private async Task<string> LoadAsync(string projectText, (string RelativePath, string Text) file)
   {
      // Outside the repo, MSBuild would otherwise build the solution with the newest installed SDK.
      File.Copy(Path.Combine(FindRepoRoot(), "global.json"), Path.Combine(_directory.FullPath, "global.json"));

      _directory.Write("App/App.csproj", projectText);
      var filePath = _directory.Write(file.RelativePath, file.Text);
      var solutionPath = _directory.Write("App.slnx", """
         <Solution>
           <Project Path="App/App.csproj" />
         </Solution>
         """);

      await TestFixtureRestore.EnsureRestoredAsync(solutionPath);
      await _workspace.LoadSolutionAsync(solutionPath, CT);
      Assert.Equal(BothProjects, _workspace.EnsureSolutionLoaded().Projects.Select(project => project.Name).Order(StringComparer.Ordinal));
      return filePath;
   }

   private async Task MoveTypeAsync(string filePath)
   {
      var result = await new ApplyCodeActionTool(_workspace).ApplyCodeActionAsync(
         new PositionTarget { FilePath = filePath, Line = 8, Column = 14 }, new TitleSelection { Title = MoveTypeTitle }, preview: false, CT);
      Assert.Equal((MoveTypeTitle, true), (result.Data.ActionTitle, result.Data.Applied));
   }

   private List<Document> DocumentsAt(string filePath) =>
      [.. _workspace.EnsureSolutionLoaded().Projects.SelectMany(project => project.Documents).Where(document => document.FilePath == filePath)];

   /// <summary>
   /// Asserts that exactly the projects hold the file, each with the text on disk, in the solution that later writes start from.
   /// </summary>
   private async Task AssertHeldByAsync(string filePath, params string[] projectNames)
   {
      Assert.Same(_workspace.WorkspaceSolution, _workspace.EnsureSolutionLoaded());

      var diskText = await File.ReadAllTextAsync(filePath, CT);
      var copies = new List<(string Project, string Text)>();
      foreach (var document in DocumentsAt(filePath))
         copies.Add((document.Project.Name, (await document.GetTextAsync(CT)).ToString()));
      Assert.Equal(projectNames.Select(name => (name, diskText)), copies.OrderBy(copy => copy.Project, StringComparer.Ordinal));
   }

   /// <summary>
   /// Asserts that a reload changes neither the documents of the projects nor their compilation errors.
   /// </summary>
   private async Task AssertSameAsAfterReloadAsync()
   {
      var documents = await DocumentsAsync();
      var errors = await ErrorsAsync();

      await _workspace.LoadSolutionAsync(Path.Combine(_directory.FullPath, "App.slnx"), CT);

      Assert.Equal(await DocumentsAsync(), documents);
      Assert.Equal(await ErrorsAsync(), errors);
   }

   /// <summary>
   /// Returns the project, path, name and text of each document, ordered by project and path.
   /// </summary>
   private async Task<List<(string Project, string? FilePath, string Name, string Text)>> DocumentsAsync()
   {
      var documents = new List<(string Project, string? FilePath, string Name, string Text)>();
      foreach (var document in _workspace.EnsureSolutionLoaded().Projects.SelectMany(project => project.Documents))
         documents.Add((document.Project.Name, document.FilePath, document.Name, (await document.GetTextAsync(CT)).ToString()));
      Assert.NotEmpty(documents);
      return [.. documents.OrderBy(document => document.Project, StringComparer.Ordinal).ThenBy(document => document.FilePath, StringComparer.Ordinal)];
   }

   /// <summary>
   /// Returns the project, id and position of each compilation error, ordered.
   /// </summary>
   private async Task<List<string>> ErrorsAsync()
   {
      var errors = new List<string>();
      foreach (var project in _workspace.EnsureSolutionLoaded().Projects)
      {
         var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException($"{project.Name} has no compilation");
         foreach (var diagnostic in compilation.GetDiagnostics(CT).Where(candidate => candidate.Severity == DiagnosticSeverity.Error))
         {
            var span = diagnostic.Location.GetLineSpan();
            errors.Add($"{project.Name} {diagnostic.Id} {_workspace.FormatPath(span.Path)}:{span.StartLinePosition.Line + 1}:{span.StartLinePosition.Character + 1}");
         }
      }

      return [.. errors.Order(StringComparer.Ordinal)];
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
