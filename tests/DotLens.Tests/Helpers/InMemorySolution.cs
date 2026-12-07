using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace DotLens.Tests.Helpers;

/// <summary>
/// Builds a one-project solution in memory, and a fake workspace that serves it to the tools.
/// </summary>
public static class InMemorySolution
{
   /// <summary>
   /// Returns a solution with one project, App, that compiles each file under a temporary folder named
   /// <paramref name="folder"/>.
   /// </summary>
   public static Solution Create(string folder, params (string FileName, string Source)[] files)
   {
      var projectId = ProjectId.CreateNewId();
      var solution = new AdhocWorkspace().CurrentSolution
         .AddProject(ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            "App",
            "App",
            LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable),
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
            metadataReferences: TestHelpers.CoreReferences));

      foreach (var (fileName, source) in files)
         solution = solution.AddDocument(DocumentId.CreateNewId(projectId), fileName, SourceText.From(source), filePath: FilePath(folder, fileName));

      return solution;
   }

   /// <summary>
   /// Returns the path that <see cref="Create"/> gives the file <paramref name="fileName"/>.
   /// </summary>
   public static string FilePath(string folder, string fileName) => Path.Combine(Path.GetTempPath(), folder, "App", fileName);

   /// <summary>
   /// Returns a workspace that holds <paramref name="solution"/> and finds its documents by file path.
   /// </summary>
   /// <remarks>
   /// ApplyChanges is left to the fake's default, which returns false. Configure it in a test that applies changes.
   /// </remarks>
   public static IWorkspace FakeWorkspace(Solution solution)
   {
      var workspace = A.Fake<IWorkspace>();
      A.CallTo(() => workspace.WriteLock).Returns(new AsyncLock());
      A.CallTo(() => workspace.Solution).Returns(solution);
      A.CallTo(() => workspace.EnsureSolutionLoaded()).Returns(solution);
      A.CallTo(() => workspace.IsSolutionLoaded).Returns(true);
      A.CallTo(() => workspace.UseAbsolutePaths).Returns(true);
      A.CallTo(() => workspace.FormatPath(A<string?>._)).ReturnsLazily((string? path) => path ?? "");
      A.CallTo(() => workspace.GetDocumentAsync(A<string>._, A<CancellationToken>._))
         .ReturnsLazily((string path, CancellationToken _) => solution.Projects
            .SelectMany(project => project.Documents)
            .Single(document => document.FilePath == path));
      return workspace;
   }

   /// <summary>
   /// Returns the position of the first character of the first occurrence of <paramref name="text"/> in the document at
   /// <paramref name="filePath"/>.
   /// </summary>
   public static async Task<LookupByPosition> PositionOfAsync(Solution solution, string filePath, string text, CancellationToken cancellationToken)
   {
      var document = solution.Projects.SelectMany(project => project.Documents).Single(d => d.FilePath == filePath);
      var sourceText = await document.GetTextAsync(cancellationToken);

      var offset = sourceText.ToString().IndexOf(text, StringComparison.Ordinal);
      if (offset < 0)
         throw new InvalidOperationException($"'{text}' does not occur in {filePath}");

      var line = sourceText.Lines.GetLinePosition(offset);
      return new LookupByPosition { FilePath = filePath, Line = line.Line + 1, Column = line.Character + 1 };
   }
}
