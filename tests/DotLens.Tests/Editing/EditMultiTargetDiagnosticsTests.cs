using DotLens.Infrastructure;
using DotLens.Tools.Analysis;
using DotLens.Tools.Editing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DotLens.Tests.Editing;

/// <summary>
/// Covers the diagnostics that edit_file and write_file report for a file of a project that targets net10.0 and
/// net11.0, which the workspace loads as Lib(net10.0) and Lib(net11.0).
/// </summary>
/// <remarks>
/// Each test writes its own solution to a temp directory, because the tests edit its files.
/// </remarks>
public sealed class EditMultiTargetDiagnosticsTests : IAsyncLifetime
{
   private const string SharedText = """
      namespace Lib;

      public static class Shared
      {
         public static int Value()
         {
            return 1;
         }
      }
      """;

   private const string BrokenBody = """
            SharedMissing();
      #if NET11_0_OR_GREATER
            Net11Missing();
            int only11;
      #else
            Net10Missing();
      #endif
            return 1;
      """;

   private const string BrokenText = $$"""
      namespace Lib;

      public static class Shared
      {
         public static int Value()
         {
      {{BrokenBody}}
         }
      }
      """;

   /// <summary>
   /// The diagnostics of <see cref="BrokenText"/>, ordered by line, with the projects each names.
   /// </summary>
   private static readonly (string Id, string Message, int Line, int Column, string? Projects)[] BrokenDiagnostics =
   [
      ("CS0103", "The name 'SharedMissing' does not exist in the current context", 7, 7, null),
      ("CS0103", "The name 'Net11Missing' does not exist in the current context", 9, 7, "Lib(net11.0)"),
      ("CS0168", "The variable 'only11' is declared but never used", 10, 11, "Lib(net11.0)"),
      ("CS0103", "The name 'Net10Missing' does not exist in the current context", 12, 7, "Lib(net10.0)"),
   ];

   private string? _tempDir;
   private WorkspaceManager? _workspaceManager;

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   private string TempDir => _tempDir ?? throw new InvalidOperationException("Test not initialized");

   private WorkspaceManager Workspace => _workspaceManager ?? throw new InvalidOperationException("Test not initialized");

   private string SharedPath => Path.Combine(TempDir, "Lib", "Shared.cs");

   public async ValueTask InitializeAsync()
   {
      _tempDir = Path.Combine(Path.GetTempPath(), $"DotLensEditMultiTargetTest_{Guid.NewGuid():N}");
      Directory.CreateDirectory(Path.Combine(_tempDir, "Lib"));

      // Outside the repo, MSBuild would otherwise build the solution with the newest installed SDK.
      File.Copy(Path.Combine(FindRepoRoot(), "global.json"), Path.Combine(_tempDir, "global.json"));

      await File.WriteAllTextAsync(Path.Combine(_tempDir, "Lib", "Lib.csproj"), """
         <Project Sdk="Microsoft.NET.Sdk">
           <PropertyGroup>
             <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
           </PropertyGroup>
         </Project>
         """, CT);
      await File.WriteAllTextAsync(SharedPath, SharedText, CT);

      var solutionPath = Path.Combine(_tempDir, "MultiTarget.slnx");
      await File.WriteAllTextAsync(solutionPath, """
         <Solution>
           <Project Path="Lib/Lib.csproj" />
         </Solution>
         """, CT);

      await TestFixtureRestore.EnsureRestoredAsync(solutionPath);
      _workspaceManager = new WorkspaceManager(NullLogger<WorkspaceManager>.Instance, Options.Create(new DotLensOptions()));
      await _workspaceManager.LoadSolutionAsync(solutionPath, CT);
   }

   public ValueTask DisposeAsync()
   {
      _workspaceManager?.Dispose();
      if (_tempDir is not null && Directory.Exists(_tempDir))
      {
         try
         {
            Directory.Delete(_tempDir, recursive: true);
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
         {
            // A leftover temp directory does not affect other tests.
         }
      }

      return ValueTask.CompletedTask;
   }

   [Fact]
   public async Task Setup_SharedFileHasOneCopyPerFramework()
   {
      Assert.Equivalent(
         new[] { ("Lib(net10.0)", SharedText), ("Lib(net11.0)", SharedText) },
         await GetCopiesAsync(),
         strict: true);
   }

   [Fact]
   public async Task EditFile_MultiTargetFile_ReportsEachFrameworksDiagnosticsOnce()
   {
      var result = await new EditFileTool(Workspace).EditFileAsync(
         SharedPath, [new EditOperation { Find = "      return 1;", Replace = BrokenBody }], CT);

      Assert.Equal(BrokenDiagnostics, Diagnostics(result.Data.Diagnostics));
      Assert.Equal((3, 1), (result.Data.ErrorCount, result.Data.WarningCount));
   }

   [Fact]
   public async Task EditFile_MultiTargetFile_UpdatesEveryFrameworksCopy()
   {
      await new EditFileTool(Workspace).EditFileAsync(
         SharedPath, [new EditOperation { Find = "      return 1;", Replace = BrokenBody }], CT);

      Assert.Equal(BrokenText, await File.ReadAllTextAsync(SharedPath, CT));
      Assert.Equivalent(
         new[] { ("Lib(net10.0)", BrokenText), ("Lib(net11.0)", BrokenText) },
         await GetCopiesAsync(),
         strict: true);
   }

   [Fact]
   public async Task WriteFile_MultiTargetFile_ReportsEachFrameworksDiagnosticsOnce()
   {
      var result = await new WriteFileTool(Workspace).WriteFileAsync(SharedPath, BrokenText, CT);

      Assert.Equal(BrokenDiagnostics, Diagnostics(result.Data.Diagnostics));
      Assert.Equal((3, 1), (result.Data.ErrorCount, result.Data.WarningCount));
   }

   [Fact]
   public async Task WriteFile_MultiTargetFile_UpdatesEveryFrameworksCopy()
   {
      await new WriteFileTool(Workspace).WriteFileAsync(SharedPath, BrokenText, CT);

      Assert.Equal(BrokenText, await File.ReadAllTextAsync(SharedPath, CT));
      Assert.Equivalent(
         new[] { ("Lib(net10.0)", BrokenText), ("Lib(net11.0)", BrokenText) },
         await GetCopiesAsync(),
         strict: true);
   }

   /// <summary>
   /// Orders the entries by line, because the order of the framework projects is not fixed.
   /// </summary>
   private static List<(string Id, string Message, int Line, int Column, string? Projects)> Diagnostics(
      IEnumerable<DiagnosticEntry> entries) =>
      entries
         .Select(d => (
            d.Id, d.Message, d.Location.StartLine, d.Location.StartColumn,
            d.Projects is { } projects ? string.Join(", ", projects) : null))
         .OrderBy(d => d.StartLine)
         .ToList();

   /// <returns>The project name and text of each document whose path is the shared file's.</returns>
   private async Task<List<(string Project, string Text)>> GetCopiesAsync()
   {
      var solution = Workspace.EnsureSolutionLoaded();
      var copies = new List<(string Project, string Text)>();
      foreach (var id in solution.GetDocumentIdsWithFilePath(SharedPath))
      {
         var document = solution.GetDocument(id) ?? throw new InvalidOperationException($"No document for id {id}");
         copies.Add((document.Project.Name, (await document.GetTextAsync(CT)).ToString()));
      }

      return copies;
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
