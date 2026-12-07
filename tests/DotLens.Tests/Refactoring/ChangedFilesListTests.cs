using DotLens.Tools.Refactoring;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Refactoring;

/// <summary>
/// Covers the added and removed files that <see cref="RefactoringHelpers.GetChangedFilesAsync"/> lists.
/// </summary>
public class ChangedFilesListTests
{
   private const string Folder = "ChangedFilesList";

   private const string OldText = "class Two\n{\n}\n";

   private const string NewText = "class Other\n{\n}\n";

   private static readonly string ProjectDirectory = Path.Combine(Path.GetTempPath(), Folder, "App");

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task GetChangedFiles_AddedOrRemovedFileOfTwoFrameworks_ListsItOnceAfterTheEditedFiles(bool includeText)
   {
      var oldSolution = TwoFrameworks();
      foreach (var projectId in oldSolution.ProjectIds)
      {
         oldSolution = AddDocument(oldSolution, projectId, "Edited.cs", [], OldText, Path.Combine(ProjectDirectory, "Edited.cs"));
         oldSolution = AddDocument(oldSolution, projectId, "Two.cs", [], OldText, Path.Combine(ProjectDirectory, "Two.cs"));
      }

      var newSolution = oldSolution;
      foreach (var project in oldSolution.Projects)
      {
         newSolution = AddDocument(newSolution, project.Id, "Other.cs", [], NewText, filePath: null);
         foreach (var document in project.Documents)
         {
            newSolution = document.Name == "Two.cs"
               ? newSolution.RemoveDocument(document.Id)
               : newSolution.WithDocumentText(document.Id, SourceText.From(NewText));
         }
      }

      var edited = (Path.Combine(ProjectDirectory, "Edited.cs"), "Edited.cs", FileChangeType.Modified, 1, includeText ? NewText : null);
      Assert.Equal(
         [
            edited,
            edited,
            (Path.Combine(ProjectDirectory, "Other.cs"), "Other.cs", FileChangeType.Added, 1, includeText ? NewText : null),
            (Path.Combine(ProjectDirectory, "Two.cs"), "Two.cs", FileChangeType.Removed, 1, null),
         ],
         await ListAsync(oldSolution, newSolution, includeText));
   }

   /// <summary>
   /// The workspace ignores the document's own path, and gives a name without an extension one.
   /// </summary>
   [Fact]
   public async Task GetChangedFiles_AddedOrRemovedFile_ListsAnAddedFileWhereTheWorkspaceWritesIt()
   {
      var oldSolution = TwoFrameworks();
      var newSolution = AddDocument(
         oldSolution, oldSolution.ProjectIds[0], "Other", ["Sub", "Inner"], NewText, Path.Combine(ProjectDirectory, "Elsewhere.cs"));

      Assert.Equal(
         [(Path.Combine(ProjectDirectory, "Sub", "Inner", "Other.cs"), "Other.cs", FileChangeType.Added, 1, NewText)],
         await ListAsync(oldSolution, newSolution));
   }

   [Fact]
   public async Task GetChangedFiles_AddedOrRemovedFileOfAProjectWithoutAProjectFile_ListsTheDocumentsPath()
   {
      var oldSolution = InMemorySolution.Create(Folder, ("Two.cs", OldText));
      var project = Assert.Single(oldSolution.Projects);
      var newSolution = AddDocument(
         oldSolution.RemoveDocument(Assert.Single(project.DocumentIds)),
         project.Id, "Other.cs", ["Sub"], NewText, InMemorySolution.FilePath(Folder, "Elsewhere.cs"));

      Assert.Equal(
         [
            (InMemorySolution.FilePath(Folder, "Elsewhere.cs"), "Elsewhere.cs", FileChangeType.Added, 1, NewText),
            (InMemorySolution.FilePath(Folder, "Two.cs"), "Two.cs", FileChangeType.Removed, 1, null),
         ],
         await ListAsync(oldSolution, newSolution));
   }

   /// <summary>
   /// Documents without a path are each a file of their own.
   /// </summary>
   [Fact]
   public async Task GetChangedFiles_AddedOrRemovedFilesWithoutAPath_ListsEach()
   {
      var empty = InMemorySolution.Create(Folder);
      var projectId = Assert.Single(empty.ProjectIds);
      var filled = AddDocument(empty, projectId, "One.cs", [], OldText, filePath: null);
      filled = AddDocument(filled, projectId, "Two.cs", [], NewText, filePath: null);

      Assert.Equal(
         [(null, "One.cs", FileChangeType.Added, 1, OldText), (null, "Two.cs", FileChangeType.Added, 1, NewText)],
         await ListAsync(empty, filled));
      Assert.Equal(
         [(null, "One.cs", FileChangeType.Removed, 1, null), (null, "Two.cs", FileChangeType.Removed, 1, null)],
         await ListAsync(filled, empty));
   }

   /// <summary>
   /// Returns a solution with two projects without documents, the target frameworks of one project file.
   /// </summary>
   private static Solution TwoFrameworks()
   {
      var solution = InMemorySolution.CreateProjects(Folder, new InMemoryProject("App(net10.0)", []), new InMemoryProject("App(net11.0)", []));
      foreach (var projectId in solution.ProjectIds)
         solution = solution.WithProjectFilePath(projectId, Path.Combine(ProjectDirectory, "App.csproj"));
      return solution;
   }

   private static Solution AddDocument(Solution solution, ProjectId projectId, string name, string[] folders, string text, string? filePath) =>
      solution.AddDocument(DocumentId.CreateNewId(projectId), name, SourceText.From(text), folders, filePath);

   private static async Task<List<(string? FilePath, string FileName, FileChangeType ChangeType, int ChangeCount, string? NewText)>> ListAsync(
      Solution oldSolution, Solution newSolution, bool includeText = true)
   {
      var files = await RefactoringHelpers.GetChangedFilesAsync(oldSolution, newSolution, includeText, CT);
      return [.. files.Select(file => (file.FilePath, file.FileName, file.ChangeType, file.ChangeCount, file.NewText))];
   }
}
