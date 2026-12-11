using System.Collections.Immutable;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Analysis;
using DotLens.Tools.Refactoring;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Refactoring;

/// <summary>
/// Covers the change type that the tools which share one list of changed files give each file.
/// </summary>
public class ChangedFileTypeTests
{
   private const string Folder = "ChangedFileType";

   private static readonly string FilePath = InMemorySolution.FilePath(Folder, "App.cs");

   /// <summary>
   /// <see cref="FilePath"/> as fix_all reports it, with forward slashes on every platform.
   /// </summary>
   private static readonly string FixAllPath = FilePath.Replace('\\', '/');

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   [Fact]
   public async Task ChangedFileType_FileThatApplyCodeActionEdits_IsModified()
   {
      var workspace = InMemorySolution.FakeWorkspace(InMemorySolution.Create(Folder, ("App.cs", "public class C\n{\n    public int P { get; set; }\n}\n")));

      var result = await new ApplyCodeActionTool(workspace).ApplyCodeActionAsync(
         new PositionTarget { FilePath = FilePath, Line = 3, Column = 16 },
         new TitleSelection { Title = "Replace 'P' with methods" },
         cancellationToken: CT);

      var file = Assert.Single(result.Data.ChangedFiles);
      Assert.Equal((FilePath, "Modified"), (file.FilePath, file.ChangeType));
   }

   [Fact]
   public async Task ChangedFileType_FileThatImplementMissingMembersEdits_IsModified()
   {
      var workspace = InMemorySolution.FakeWorkspace(
         InMemorySolution.Create(Folder, ("App.cs", "public interface IWork\n{\n    void Run();\n}\n\npublic class Work : IWork\n{\n}\n")));

      var result = await new ImplementMissingMembersTool(workspace, new SymbolLookupService(workspace))
         .ImplementMissingMembersAsync(new LookupByName { Name = "Work" }, cancellationToken: CT);

      var file = Assert.Single(result.Data.ChangedFiles);
      Assert.Equal((FilePath, "Modified"), (file.FilePath, file.ChangeType));
   }

   [Fact]
   public async Task ChangedFileType_FileThatFixAllEdits_IsModified()
   {
      var workspace = InMemorySolution.FakeWorkspace(
         InMemorySolution.Create(Folder, ("App.cs", "public static class C\n{\n    public static void M()\n    {\n        int unused;\n    }\n}\n")));

      var result = await new FixAllTool(workspace).FixAllAsync("CS0168", "document", CT, FilePath);

      var file = Assert.Single(result.Data.ChangedFiles);
      Assert.Equal((FixAllPath, "App.cs", "Modified"), (file.FilePath, file.FileName, file.ChangeType));
   }

   /// <summary>
   /// The fix of <see cref="MoveEmptyStatementFixProvider"/> removes the file and adds another one.
   /// </summary>
   [Fact]
   public async Task ChangedFileType_AddedOrRemovedFileOfFixAll_IsAddedOrRemoved()
   {
      const string source = "public static class C\n{\n    public static void M(int x)\n    {\n        if (x > 0) ;\n    }\n}\n";
      var solution = InMemorySolution.Create(Folder, ("App.cs", source));
      var workspace = InMemorySolution.FakeWorkspace(TestGenerators.AddTo(solution, Assert.Single(solution.ProjectIds)));

      var result = await new FixAllTool(workspace).FixAllAsync(MoveEmptyStatementFixProvider.DiagnosticId, "document", CT, FilePath);

      var addedPath = InMemorySolution.FilePath(Folder, MoveEmptyStatementFixProvider.AddedFileName).Replace('\\', '/');
      Assert.Equal(
         [
            new CodeFixChangedFile
            {
               FilePath = addedPath,
               FileName = MoveEmptyStatementFixProvider.AddedFileName,
               ChangeType = "Added",
               ChangeCount = 1,
               NewText = MoveEmptyStatementFixProvider.AddedText,
            },
            new CodeFixChangedFile { FilePath = FixAllPath, FileName = "App.cs", ChangeType = "Removed", ChangeCount = 1 },
         ],
         result.Data.ChangedFiles);
      Assert.Equal("Preview: Would fix 1 occurrence(s) of CS0642 in 2 file(s)", result.Data.Message);
   }
}

/// <summary>
/// Replaces the file of an empty statement after an if with another file, in a project that references the test
/// assembly as an analyzer.
/// </summary>
internal sealed class MoveEmptyStatementFixProvider : CodeFixProvider
{
   public const string DiagnosticId = "CS0642";

   public const string AddedFileName = "Added.cs";

   public const string AddedText = "public static class C\n{\n}\n";

   public override ImmutableArray<string> FixableDiagnosticIds => [DiagnosticId];

   public override FixAllProvider GetFixAllProvider() => new MoveFileFixAllProvider();

   public override Task RegisterCodeFixesAsync(CodeFixContext context)
   {
      context.RegisterCodeFix(CreateAction(context.Document), context.Diagnostics);
      return Task.CompletedTask;
   }

   private static CodeAction CreateAction(Document document) => CodeAction.Create(
      "Move",
      _ => Task.FromResult(document.Project.Solution
         .RemoveDocument(document.Id)
         .AddDocument(
            DocumentId.CreateNewId(document.Project.Id),
            AddedFileName,
            SourceText.From(AddedText),
            filePath: Path.Combine(Path.GetDirectoryName(document.FilePath) ?? "", AddedFileName))),
      equivalenceKey: "Move");

   private sealed class MoveFileFixAllProvider : FixAllProvider
   {
      public override Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext) => Task.FromResult(
         fixAllContext.Document is { } document ? CreateAction(document) : null);
   }
}
