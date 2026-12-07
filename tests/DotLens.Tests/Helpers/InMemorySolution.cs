using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace DotLens.Tests.Helpers;

/// <summary>
/// A project of <see cref="InMemorySolution.CreateProjects"/>.
/// </summary>
/// <param name="Name">The name of the project and of its assembly.</param>
/// <param name="Files">The file name and the source of each file that the project compiles.</param>
/// <param name="References">The names of the projects that it references, each listed before it.</param>
public sealed record InMemoryProject(string Name, (string FileName, string Source)[] Files, params string[] References);

/// <summary>
/// Builds a solution in memory, and a fake workspace that serves it to the tools.
/// </summary>
public static class InMemorySolution
{
   /// <summary>
   /// Returns a solution with one project, App, that compiles each file under a temporary folder named
   /// <paramref name="folder"/>.
   /// </summary>
   public static Solution Create(string folder, params (string FileName, string Source)[] files) =>
      CreateProjects(folder, new InMemoryProject("App", files));

   /// <summary>
   /// Returns a solution with the projects, in order, each compiling its files under a temporary folder named
   /// <paramref name="folder"/>.
   /// </summary>
   public static Solution CreateProjects(string folder, params InMemoryProject[] projects)
   {
      var solution = new AdhocWorkspace().CurrentSolution;
      var ids = new Dictionary<string, ProjectId>();
      foreach (var project in projects)
      {
         var projectId = ProjectId.CreateNewId();
         ids[project.Name] = projectId;
         solution = solution.AddProject(ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            project.Name,
            project.Name,
            LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable),
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
            metadataReferences: TestHelpers.CoreReferences,
            projectReferences: project.References.Select(name => new ProjectReference(ids[name]))));

         foreach (var (fileName, source) in project.Files)
            solution = solution.AddDocument(DocumentId.CreateNewId(projectId), fileName, SourceText.From(source), filePath: FilePath(folder, fileName, project.Name));
      }

      return solution;
   }

   /// <summary>
   /// Returns the path that <see cref="CreateProjects"/> gives the file <paramref name="fileName"/> of
   /// <paramref name="project"/>.
   /// </summary>
   public static string FilePath(string folder, string fileName, string project = "App") => Path.Combine(Path.GetTempPath(), folder, project, fileName);

   /// <summary>
   /// Returns a workspace that holds <paramref name="solution"/> and finds its documents by file path.
   /// </summary>
   /// <remarks>
   /// It finds the first project's copy of a file that several projects compile.
   /// <para>
   /// ApplyChanges is left to the fake's default, which returns false. Configure it in a test that applies changes.
   /// </para>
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
            .First(document => document.FilePath == path));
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
