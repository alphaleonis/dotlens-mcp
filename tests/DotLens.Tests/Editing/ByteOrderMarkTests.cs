using System.Text;
using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Editing;
using DotLens.Tools.Formatting;
using DotLens.Tools.Refactoring;
using Xunit;

namespace DotLens.Tests.Editing;

/// <summary>
/// Covers that the tools that change a file write it with the byte order mark it had, or without one when it had none.
/// </summary>
public class ByteOrderMarkTests : IsolatedProjectTestBase
{
   private const string Text = "namespace CoreTestProject;\n\npublic class ByteOrderMarkSample\n{\n    public int Value;\n}\n";

   private string FilePath => GetCoreTestProjectPath("ByteOrderMarkSample.cs");

   [Theory]
   [InlineData(false)]
   [InlineData(true)]
   public async Task EditFile_OfAFileThatWriteFileCreated_WritesNoByteOrderMark(bool syncsFirst)
   {
      await CreateWithWriteFileAsync();
      if (syncsFirst)
         Assert.Equal(["CoreTestProject/ByteOrderMarkSample.cs"], (await WorkspaceManager.SyncDocumentsAsync([FilePath], CT)).Data.UpdatedFiles);

      var result = await new EditFileTool(WorkspaceManager).EditFileAsync(
         FilePath, [new EditOperation { Find = "int Value", Replace = "long Value" }], CT);

      Assert.True(result.Data.Applied);
      Assert.Equal(Encoding.UTF8.GetBytes(Text.Replace("int Value", "long Value", StringComparison.Ordinal)), await File.ReadAllBytesAsync(FilePath, CT));
   }

   [Fact]
   public async Task WriteFile_OverAFileThatWriteFileCreated_WritesNoByteOrderMark()
   {
      await CreateWithWriteFileAsync();
      var newText = Text.Replace("int Value", "long Value", StringComparison.Ordinal);

      var result = await new WriteFileTool(WorkspaceManager).WriteFileAsync(FilePath, newText, CT);

      Assert.Equal((true, false), (result.Data.Applied, result.Data.IsNewFile));
      Assert.Equal(Encoding.UTF8.GetBytes(newText), await File.ReadAllBytesAsync(FilePath, CT));
   }

   [Fact]
   public async Task RenameSymbol_InAFileThatWriteFileCreated_WritesNoByteOrderMark()
   {
      await CreateWithWriteFileAsync();

      var result = await new RenameSymbolTool(WorkspaceManager, new SymbolLookupService(WorkspaceManager)).RenameSymbolAsync(
         new LookupByName { Name = "ByteOrderMarkSample" }, "ByteOrderMarkRenamed", preview: false, cancellationToken: CT);

      Assert.True(result.Data.Applied);
      Assert.Equal(
         Encoding.UTF8.GetBytes(Text.Replace("ByteOrderMarkSample", "ByteOrderMarkRenamed", StringComparison.Ordinal)),
         await File.ReadAllBytesAsync(FilePath, CT));
   }

   [Fact]
   public async Task FormatDocumentBatch_OfAFileThatWriteFileCreated_WritesNoByteOrderMark()
   {
      await CreateWithWriteFileAsync(Text.Replace("int Value", "int  Value", StringComparison.Ordinal));

      var result = await new FormatDocumentBatchTool(WorkspaceManager).FormatDocumentBatchAsync(
         scope: new FileScope { Path = FilePath }, preview: false, cancellationToken: CT);

      Assert.Equal((true, 1), (result.Data.Applied, result.Data.FilesFormatted));
      Assert.Equal(Encoding.UTF8.GetBytes(Text), await File.ReadAllBytesAsync(FilePath, CT));
   }

   [Fact]
   public async Task AddUsing_ToAFileThatWriteFileCreated_WritesNoByteOrderMark()
   {
      await CreateWithWriteFileAsync();

      var result = await new AddUsingTool(WorkspaceManager).AddUsingAsync(FilePath, "System.Text", preview: false, cancellationToken: CT);

      Assert.Equal((true, true), (result.Data.Added, result.Data.Applied));
      Assert.Equal(Encoding.UTF8.GetBytes("using System.Text;\n\n" + Text), await File.ReadAllBytesAsync(FilePath, CT));
   }

   [Fact]
   public async Task EditFile_OfALoadedFileWithAByteOrderMark_KeepsTheByteOrderMark()
   {
      var utf8WithMark = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
      await File.WriteAllBytesAsync(FilePath, [.. utf8WithMark.GetPreamble(), .. utf8WithMark.GetBytes(Text)], CT);
      await WorkspaceManager.LoadSolutionAsync(TestFixturesSlnxPath, CT);

      var result = await new EditFileTool(WorkspaceManager).EditFileAsync(
         FilePath, [new EditOperation { Find = "int Value", Replace = "long Value" }], CT);

      Assert.True(result.Data.Applied);
      byte[] expected = [.. utf8WithMark.GetPreamble(), .. utf8WithMark.GetBytes(Text.Replace("int Value", "long Value", StringComparison.Ordinal))];
      Assert.Equal(expected, await File.ReadAllBytesAsync(FilePath, CT));
   }

   private async Task CreateWithWriteFileAsync(string text = Text)
   {
      var result = await new WriteFileTool(WorkspaceManager).WriteFileAsync(FilePath, text, CT);

      Assert.Equal((true, true), (result.Data.Applied, result.Data.IsNewFile));
      Assert.Equal(Encoding.UTF8.GetBytes(text), await File.ReadAllBytesAsync(FilePath, CT));
   }
}
