using System.Text;
using DotLens.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace DotLens.Tools.Refactoring;

/// <summary>
/// The file renames and moves of a code action, rewritten to a solution that the workspace can apply.
/// </summary>
/// <remarks>
/// A rename and a move become the removal of the old document and the addition of a new one. The old document is
/// removed from every target framework of its project file, because the project files cannot express a removal from
/// some of them.
/// </remarks>
internal sealed class FileMovePlan
{
   private readonly List<FileMove> _moves;

   private FileMovePlan(Solution solution, List<FileMove> moves)
   {
      Solution = solution;
      _moves = moves;
   }

   /// <summary>
   /// The code action's solution with its renames and moves rewritten.
   /// </summary>
   public Solution Solution { get; }

   /// <summary>
   /// Plans the renames and moves that <paramref name="newSolution"/> makes to <paramref name="oldSolution"/>.
   /// </summary>
   /// <remarks>
   /// A document is renamed when its name changes. It is moved when the same project gains a document with its name and
   /// text, and no other removed or added document of the project has both. The plan leaves every other removal and
   /// addition as it is.
   /// </remarks>
   public static async Task<FileMovePlan> CreateAsync(Solution oldSolution, Solution newSolution, CancellationToken cancellationToken)
   {
      var solution = newSolution;
      var moves = new List<FileMove>();
      foreach (var changes in newSolution.GetChanges(oldSolution).GetProjectChanges())
      {
         foreach (var (oldDocument, newDocument) in RenamedDocuments(changes).Concat(await MovedDocumentsAsync(changes, cancellationToken)))
         {
            if (oldDocument.FilePath is not { } documentPath)
               continue;

            var oldPath = Path.GetFullPath(documentPath);
            var text = await TextWithEncodingOfFileAsync(oldPath, oldDocument, newDocument, cancellationToken);
            var isRename = oldDocument.Id == newDocument.Id;
            if (isRename)
            {
               // The new document has no file path, as Roslyn's move leaves it. A case-only rename would otherwise
               // match the removed path, because GetDocumentIdsWithFilePath ignores case.
               var newId = DocumentId.CreateNewId(newDocument.Project.Id);
               solution = solution.RemoveDocument(oldDocument.Id).AddDocument(newId, newDocument.Name, text, newDocument.Folders);
            }
            else
            {
               solution = solution.WithDocumentText(newDocument.Id, text);
            }

            solution = RemoveFromEveryTargetFramework(solution, oldDocument.Project, oldPath);
            if (newDocument.Project.FilePath is { } projectPath && DocumentChangePlan.WorkspaceAddedPath(newDocument, projectPath) is { } newPath)
               moves.Add(new FileMove(oldPath, newPath, isRename));
         }
      }

      return new FileMovePlan(solution, moves);
   }

   /// <summary>
   /// Refuses a rename or move that would overwrite a file, and a rename that would put the file in another directory.
   /// </summary>
   /// <exception cref="ToolException">A rename or move is refused.</exception>
   public void ThrowIfUnsafe(Func<string?, string> formatPath)
   {
      foreach (var (oldPath, newPath, isRename) in _moves)
      {
         ToolException Refuse(string reason, string hint) => new(
            ErrorCodes.ApplyChangesFailed,
            $"Cannot {(isRename ? "rename" : "move")} {formatPath(oldPath)} to {formatPath(newPath)}: {reason}.",
            hint);

         if (isRename && !PathUtils.PathComparer.Equals(Path.GetDirectoryName(oldPath), Path.GetDirectoryName(newPath)))
         {
            throw Refuse(
               "the project links the file from another directory, so the rename would also move it",
               "Rename the file on disk, edit the project file and call reload_solution.");
         }

         if (!Path.Exists(newPath))
            continue;

         throw PathUtils.NameSameFile(oldPath, newPath)
            ? Refuse("the file system ignores letter case, so both paths name one file", "Rename the file on disk and call reload_solution.")
            : Refuse($"{formatPath(newPath)} already exists", "Rename or delete that file first.");
      }
   }

   private static IEnumerable<(Document Old, Document New)> RenamedDocuments(ProjectChanges changes) =>
      from id in changes.GetChangedDocuments()
      let oldDocument = changes.OldProject.GetDocument(id)
      let newDocument = changes.NewProject.GetDocument(id)
      where oldDocument is not null && newDocument is not null && oldDocument.Name != newDocument.Name
      select (oldDocument, newDocument);

   private static async Task<List<(Document Old, Document New)>> MovedDocumentsAsync(ProjectChanges changes, CancellationToken cancellationToken)
   {
      var removed = changes.GetRemovedDocuments().Select(changes.OldProject.GetDocument).OfType<Document>().ToList();
      var added = changes.GetAddedDocuments().Select(changes.NewProject.GetDocument).OfType<Document>().ToList();
      var pairs = new List<(Document Old, Document New)>();
      foreach (var oldDocument in removed)
      {
         foreach (var newDocument in added.Where(document => document.Name == oldDocument.Name))
         {
            var oldText = await oldDocument.GetTextAsync(cancellationToken);
            if (oldText.ContentEquals(await newDocument.GetTextAsync(cancellationToken)))
               pairs.Add((oldDocument, newDocument));
         }
      }

      return [.. pairs.Where(pair => pairs.Count(other => other.Old == pair.Old || other.New == pair.New) == 1)];
   }

   private static Solution RemoveFromEveryTargetFramework(Solution solution, Project project, string filePath)
   {
      if (project.FilePath is null)
         return solution;

      var copies = solution.Projects
         .Where(other => PathUtils.PathComparer.Equals(other.FilePath, project.FilePath))
         .SelectMany(other => other.Documents)
         .Where(document => document.FilePath is { } path && PathUtils.PathComparer.Equals(Path.GetFullPath(path), filePath));
      return solution.RemoveDocuments([.. copies.Select(document => document.Id)]);
   }

   /// <summary>
   /// Returns the new document's text with an encoding that writes the bytes of the old file, apart from what the action edits.
   /// </summary>
   /// <remarks>
   /// The encoding comes from the file, because the encoding of a loaded text can have a byte order mark that the file
   /// lacks. The text comes from the file too, unless the action edits it, so an edit that sync_documents has not read
   /// is kept.
   /// </remarks>
   private static async Task<SourceText> TextWithEncodingOfFileAsync(
      string filePath, Document oldDocument, Document newDocument, CancellationToken cancellationToken)
   {
      var oldText = await oldDocument.GetTextAsync(cancellationToken);
      var newText = await newDocument.GetTextAsync(cancellationToken);
      byte[] bytes;
      try
      {
         bytes = await File.ReadAllBytesAsync(filePath, cancellationToken);
      }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
      {
         return newText;
      }

      // UTF-8 without a byte order mark would also read a file that has one, with the mark as a character.
      Encoding?[] encodings =
      [
         new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
         new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
         new UnicodeEncoding(bigEndian: false, byteOrderMark: true),
         new UnicodeEncoding(bigEndian: true, byteOrderMark: true),
         oldText.Encoding,
         Encoding.Latin1,
      ];
      foreach (var encoding in encodings.OfType<Encoding>())
      {
         var preamble = encoding.GetPreamble();
         if (!bytes.AsSpan().StartsWith(preamble))
            continue;

         var fileText = encoding.GetString(bytes.AsSpan(preamble.Length));
         if (bytes.AsSpan(preamble.Length).SequenceEqual(encoding.GetBytes(fileText)))
            return SourceText.From(newText.ContentEquals(oldText) ? fileText : newText.ToString(), encoding, newText.ChecksumAlgorithm);
      }

      throw new InvalidOperationException("Latin-1 did not round-trip the file's bytes");
   }

   /// <summary>
   /// A file that the action renames or moves.
   /// </summary>
   /// <param name="OldPath">The full path of the file.</param>
   /// <param name="NewPath">The full path where the workspace writes the new file.</param>
   /// <param name="IsRename">Whether the action renames the file. It moves the file otherwise.</param>
   private sealed record FileMove(string OldPath, string NewPath, bool IsRename);
}
