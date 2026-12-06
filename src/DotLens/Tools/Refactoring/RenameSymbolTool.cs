using System.ComponentModel;
using System.Text;
using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Rename;
using ModelContextProtocol.Server;
namespace DotLens.Tools.Refactoring;

[McpServerToolType]
[DotLensWorkerTool]
public class RenameSymbolTool
{
   private const int MaxChangesPerFileInPreview = 20;
   private static readonly string[] PreviewHints = ["rename_symbol with preview=false to apply changes"];
   private static readonly string[] AppliedHints = ["get_diagnostics to verify no issues after rename"];

   private readonly IWorkspace _workspace;
   private readonly SymbolLookupService _symbolLookup;

   public RenameSymbolTool(IWorkspace workspace, SymbolLookupService symbolLookup)
   {
      _workspace = workspace;
      _symbolLookup = symbolLookup;
   }

   [McpServerTool(Name = "rename_symbol", ReadOnly = false, Destructive = true, OpenWorld = false)]
   [Description("Rename a symbol across the entire solution using Roslyn's semantic analysis.")]
   public async Task<ToolResult<RenameSymbolResponse>> RenameSymbolAsync(
      [Description("Symbol to rename.")] SymbolLookup target,
      [Description("New name for the symbol.")] string newName,
      [Description("Preview changes without applying. Always preview first.")]
      bool preview = true,
      [Description("Max files to show in preview.")]
      [PositiveInteger]
      int maxFiles = 20,
      [Description("Response detail level.")]
      ToolResultVerbosity verbosity = ToolResultVerbosity.Compact,
      CancellationToken cancellationToken = default)
   {
      using var writeLock = await _workspace.WriteLock.AcquireAsync(cancellationToken);

      var solution = _workspace.EnsureSolutionLoaded();

      // Find the symbol using the unified lookup service (requires source symbol for refactoring)
      var lookupResult = await _symbolLookup.FindSingleSourceSymbolAsync<ISymbol>(target, cancellationToken);
      var symbol = lookupResult.Symbol;

      if (symbol is INamedTypeSymbol { IsExtension: true } extension)
      {
         throw new ToolException(
            ErrorCodes.NotSupported,
            $"{RoslynHelpers.GetExtensionBlockName(extension)} is an extension block, which has no name to rename. Rename its receiver parameter or its members instead.");
      }

      if (symbol is IMethodSymbol
         {
            MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove,
            AssociatedSymbol: { } owner,
         } accessor)
      {
         throw new ToolException(
            ErrorCodes.NotSupported,
            $"{accessor.Name} is an accessor of {RoslynHelpers.GetName(owner)}, which takes its name from it. Rename {RoslynHelpers.GetName(owner)} instead.");
      }

      // A member from metadata keeps its name, so a renamed member would no longer override or implement it.
      if (symbol is IMethodSymbol or IPropertySymbol or IEventSymbol
         && await ReferenceSearch.FindMetadataBaseMemberAsync(symbol, solution, cancellationToken) is { } metadataMember)
      {
         throw new ToolException(ErrorCodes.NotSupported, GetMetadataBaseMessage(symbol, metadataMember));
      }

      // Validate new name
      if (string.IsNullOrWhiteSpace(newName))
      {
         throw new ToolException(
            ErrorCodes.InvalidParameter,
            "New name cannot be empty");
      }

      if (!Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(newName))
      {
         throw new ToolException(
            ErrorCodes.InvalidParameter,
            $"'{newName}' is not a valid C# identifier");
      }

      var newSolution = await RenameAsync(solution, symbol, newName, cancellationToken);

      // Collect changes
      var changes = new List<RenameFileChange>();
      var solutionChanges = newSolution.GetChanges(solution);
      var totalFiles = 0;
      var totalChanges = 0;

      foreach (var projectChanges in solutionChanges.GetProjectChanges())
      {
         cancellationToken.ThrowIfCancellationRequested();
         foreach (var changedDocumentId in projectChanges.GetChangedDocuments())
         {
            cancellationToken.ThrowIfCancellationRequested();

            var oldDocument = solution.GetDocument(changedDocumentId);
            var newDocument = newSolution.GetDocument(changedDocumentId);
            if (oldDocument == null || newDocument == null)
               continue;

            totalFiles++;
            var oldText = await oldDocument.GetTextAsync(cancellationToken);
            var newText = await newDocument.GetTextAsync(cancellationToken);
            var textChanges = newText.GetTextChanges(oldText).ToList();
            totalChanges += textChanges.Count;

            if (changes.Count < maxFiles)
            {
               changes.Add(CreateFileChange(oldDocument, oldText, textChanges, verbosity));
            }
         }
      }

      if (preview)
      {
         return ToolResult.Create(
            new RenameSymbolResponse
            {
               SymbolName = symbol.Name,
               SymbolKind = symbol.ToSymbolKindDto(),
               NewName = newName,
               Verbosity = verbosity,
               Changes = changes,
               Preview = true,
               Applied = false,
               TotalFiles = totalFiles,
               FilesShown = changes.Count
            },
            PreviewHints,
            totalFiles,
            changes.Count);
      }

      // Apply changes to workspace (writes files and updates in-memory solution)
      if (!_workspace.ApplyChanges(newSolution, cancellationToken))
      {
         throw new ToolException(
            ErrorCodes.ApplyChangesFailed,
            "Failed to apply rename changes to workspace");
      }

      return ToolResult.Create(
         new RenameSymbolResponse
         {
            SymbolName = symbol.Name,
            SymbolKind = symbol.ToSymbolKindDto(),
            NewName = newName,
            Verbosity = verbosity,
            Changes = changes,
            Preview = false,
            Applied = true,
            TotalFiles = totalFiles,
            FilesShown = changes.Count
         },
         AppliedHints,
         totalFiles,
         changes.Count);
   }

   /// <summary>
   /// Returns the message that refuses the rename of <paramref name="symbol"/>, which overrides or implements
   /// <paramref name="metadataMember"/>, a member from metadata.
   /// </summary>
   /// <remarks>
   /// An implicit implementation can compile under another name, as when its class inherits another implementation of
   /// the member, so the message for it does not say that the code would not compile.
   /// </remarks>
   private static string GetMetadataBaseMessage(ISymbol symbol, ISymbol metadataMember)
   {
      var name = symbol.ToDisplayString();
      var baseName = metadataMember.ToDisplayString();
      var isInterfaceMember = metadataMember.ContainingType is { TypeKind: TypeKind.Interface };
      var reason = symbol switch
      {
         IMethodSymbol { ExplicitInterfaceImplementations.Length: > 0 }
            or IPropertySymbol { ExplicitInterfaceImplementations.Length: > 0 }
            or IEventSymbol { ExplicitInterfaceImplementations.Length: > 0 } =>
            "An explicit implementation must have the name of the member it implements, so the code would not compile.",
         _ when isInterfaceMember => $"Under another name, {name} would no longer implement {baseName}.",
         _ => $"Under another name, {name} would no longer override {baseName}, so the code would not compile.",
      };

      return $"Cannot rename {name}: it {(isInterfaceMember ? "implements" : "overrides")} {baseName}, which is declared in metadata and keeps its name. {reason} Nothing was renamed.";
   }

   /// <summary>
   /// Returns <paramref name="solution"/> with <paramref name="symbol"/> renamed by Roslyn's <see cref="Renamer"/>, with
   /// the kept names of <see cref="ReferenceSearch.FindRenameNamesAsync"/> left alone, with the names of the linked members
   /// that it misses renamed, see <see cref="AddLinkedNamesAsync"/>, and with every copy of a file that several projects
   /// compile holding the same text, see <see cref="MergeCopiesAsync"/>.
   /// </summary>
   /// <remarks>
   /// The kept names take a placeholder name while Roslyn renames, so its rename does not cascade to them, and take their
   /// own text back after it. Every copy of a file gets the same marked text, so Roslyn renames each copy alike.
   /// </remarks>
   /// <exception cref="ToolException">The rename cannot keep the names or merge the copies of a file. Nothing is renamed
   /// then.</exception>
   private static async Task<Solution> RenameAsync(Solution solution, ISymbol symbol, string newName, CancellationToken cancellationToken)
   {
      var options = new SymbolRenameOptions();
      var kept = await FindKeptNamesAsync(solution, symbol, cancellationToken);
      if (kept.Count == 0)
      {
         var plain = await Renamer.RenameSymbolAsync(solution, symbol, options, newName, cancellationToken);
         return await MergeCopiesAsync(solution, await AddLinkedNamesAsync(solution, plain, symbol, newName, cancellationToken), symbol, cancellationToken);
      }

      var placeholder = $"{GetIdentifier(symbol)}_{Guid.NewGuid():N}";
      var marked = solution;
      foreach (var file in kept.Values.Distinct())
      {
         var text = await GetTextAsync(solution, file.Documents[0], cancellationToken);
         var markedText = text.WithChanges(file.Names.Select(name => new TextChange(name.Span, placeholder)));
         foreach (var documentId in file.Documents)
            marked = marked.WithDocumentText(documentId, markedText);
      }

      var renamed = await Renamer.RenameSymbolAsync(marked, await FindSameSymbolAsync(marked, solution, symbol, cancellationToken), options, newName, cancellationToken);

      var documentIds = renamed.GetChanges(marked).GetProjectChanges().SelectMany(changes => changes.GetChangedDocuments()).Concat(kept.Keys).Distinct();
      var result = solution;
      foreach (var documentId in documentIds)
      {
         var document = GetDocument(renamed, documentId);
         var renamedText = await document.GetTextAsync(cancellationToken);
         var text = renamedText.ToString();
         var placeholders = new List<int>();
         for (var index = text.IndexOf(placeholder, StringComparison.Ordinal); index >= 0; index = text.IndexOf(placeholder, index + placeholder.Length, StringComparison.Ordinal))
            placeholders.Add(index);

         IReadOnlyList<(TextSpan Span, string Text)> names = kept.TryGetValue(documentId, out var file) ? file.Names : [];
         if (placeholders.Count != names.Count)
         {
            throw new ToolException(
               ErrorCodes.InternalError,
               $"The rename of {symbol.ToDisplayString()} cannot restore the names of the members that hide it in {document.FilePath ?? document.Name}, so it renames nothing");
         }

         var restored = renamedText.WithChanges(placeholders.Select((start, index) => new TextChange(new TextSpan(start, placeholder.Length), names[index].Text)));
         if (!restored.ContentEquals(await GetTextAsync(solution, documentId, cancellationToken)))
            result = result.WithDocumentText(documentId, restored);
      }

      return await MergeCopiesAsync(solution, await AddLinkedNamesAsync(solution, result, symbol, newName, cancellationToken), symbol, cancellationToken);
   }

   /// <summary>
   /// Returns <paramref name="renamed"/> with the names of <see cref="ReferenceSearch.FindLinkedRenameNamesAsync"/> that
   /// it leaves alone also renamed.
   /// </summary>
   /// <remarks>
   /// Roslyn's rename leaves them alone, so a project that uses a linked member would no longer compile, see
   /// LinkedMemberAcrossProjectsTests. A name counts when it is an identifier with the symbol's name outside a
   /// source-generated document, which Roslyn's rename does not edit either. Its edit joins the document's edits in
   /// <paramref name="renamed"/> unless one of those already covers its token.
   /// </remarks>
   private static async Task<Solution> AddLinkedNamesAsync(Solution solution, Solution renamed, ISymbol symbol, string newName, CancellationToken cancellationToken)
   {
      var names = await ReferenceSearch.FindLinkedRenameNamesAsync(symbol, solution, cancellationToken);
      var identifier = GetIdentifier(symbol);
      var newText = Microsoft.CodeAnalysis.CSharp.SyntaxFacts.GetKeywordKind(newName) == SyntaxKind.None ? newName : $"@{newName}";
      var result = renamed;
      foreach (var file in names.GroupBy(name => solution.GetDocument(name.SourceTree)?.Id))
      {
         if (file.Key is not { } documentId
            || solution.GetDocument(documentId) is not { } original
            || await original.GetSyntaxRootAsync(cancellationToken) is not { } root)
            continue;

         var text = await original.GetTextAsync(cancellationToken);
         var edits = WidenToTokens(text, root, await GetDocument(renamed, documentId).GetTextChangesAsync(original, cancellationToken));
         var added = new List<TextChange>();
         foreach (var name in file)
         {
            var token = root.FindToken(name.SourceSpan.Start, findInsideTrivia: true);
            if (token.IsKind(SyntaxKind.IdentifierToken)
               && token.Span == name.SourceSpan
               && token.ValueText == identifier
               && !edits.Concat(added).Any(edit => edit.Span.OverlapsWith(token.Span)))
               added.Add(new TextChange(token.Span, newText));
         }

         if (added.Count > 0)
            result = result.WithDocumentText(documentId, text.WithChanges(edits.Concat(added).OrderBy(edit => edit.Span.Start)));
      }

      return result;
   }

   /// <summary>
   /// Returns <paramref name="renamed"/> with each file that several projects compile set, in every copy, to the
   /// original text with the edits of all its copies.
   /// </summary>
   /// <remarks>
   /// Roslyn renames each project's copy by what that project compiles, so a copy leaves alone the code that an
   /// <c>#if</c> leaves out of it, and another copy renames that code. A copy that compiles the code and leaves it alone
   /// binds the name to another member there, so the file has no single text. The copies' edits merge as
   /// <see cref="MergeEdits"/> says. A copy whose original text differs from the others' keeps the text that Roslyn
   /// gave it.
   /// </remarks>
   /// <exception cref="ToolException">Two copies of a file make edits that overlap or touch and give different text, or a
   /// copy that compiles the text of another copy's edit does not make it. Nothing is renamed then.</exception>
   private static async Task<Solution> MergeCopiesAsync(Solution solution, Solution renamed, ISymbol symbol, CancellationToken cancellationToken)
   {
      var result = renamed;
      var merged = new HashSet<DocumentId>();
      foreach (var documentId in renamed.GetChanges(solution).GetProjectChanges().SelectMany(changes => changes.GetChangedDocuments()))
      {
         var document = GetDocument(solution, documentId);
         var copies = GetCopies(solution, document);
         if (copies.Count < 2 || !merged.Add(documentId))
            continue;

         merged.UnionWith(copies);
         var text = await document.GetTextAsync(cancellationToken);
         var edits = new List<(DocumentId Copy, SyntaxNode Root, List<TextChange> Edits)>();
         var isShared = true;
         foreach (var copy in copies)
         {
            var original = GetDocument(solution, copy);
            if (!(await original.GetTextAsync(cancellationToken)).ContentEquals(text))
            {
               isShared = false;
               break;
            }

            if (await original.GetSyntaxRootAsync(cancellationToken) is not { } root)
            {
               isShared = false;
               break;
            }

            edits.Add((copy, root, WidenToTokens(text, root, await GetDocument(renamed, copy).GetTextChangesAsync(original, cancellationToken))));
         }

         if (!isShared)
            continue;

         var mergedText = MergeEdits(text, [.. edits.Select(copy => (copy.Root, (IReadOnlyList<TextChange>)copy.Edits))]) switch
         {
            CopyMerge.Merged { Edits: var mergedEdits } => text.WithChanges(mergedEdits),
            CopyMerge.Differ differ => throw new ToolException(
               ErrorCodes.NotSupported,
               $"Cannot rename {symbol.ToDisplayString()}: the projects that compile {document.FilePath} edit it differently at line {text.Lines.GetLinePosition(differ.Position).Line + 1}, so no single text of the file holds the rename of each project. Nothing was renamed."),
            CopyMerge.Unmade unmade => throw new ToolException(
               ErrorCodes.NotSupported,
               $"Cannot rename {symbol.ToDisplayString()}: at line {text.Lines.GetLinePosition(unmade.Position).Line + 1} of {document.FilePath}, project {GetDocument(solution, edits[unmade.Editor].Copy).Project.Name} renames a name that project {GetDocument(solution, edits[unmade.Copy].Copy).Project.Name} compiles and leaves alone, so no single text of the file holds the rename of each project. Nothing was renamed."),
            var other => throw new InvalidOperationException($"Unexpected merge result: {other}"),
         };
         foreach (var copy in copies)
            result = result.WithDocumentText(copy, mergedText);
      }

      return result;
   }

   /// <summary>
   /// Returns the edits that give every copy of a file the edits of all its copies.
   /// </summary>
   /// <remarks>
   /// The edits of all copies that overlap or touch form one group. Each copy that edits a group must give the group's
   /// span the same text, which then replaces the span. A copy without an edit in a group must leave the group's span
   /// out of its compilation under an <c>#if</c>. Every group is checked for different text before any copy is checked
   /// for a missing edit.
   /// </remarks>
   /// <param name="text">The original text of the file.</param>
   /// <param name="copies">The syntax root of each copy's original document, with the copy's edits as
   /// <see cref="WidenToTokens"/> returns them.</param>
   /// <returns>The edits that every copy takes, or the first conflict.</returns>
   internal static CopyMerge MergeEdits(SourceText text, IReadOnlyList<(SyntaxNode Root, IReadOnlyList<TextChange> Edits)> copies)
   {
      var edits = copies
         .SelectMany((copy, index) => copy.Edits.Select(edit => (Copy: index, Edit: edit)))
         .OrderBy(edit => edit.Edit.Span.Start)
         .ThenBy(edit => edit.Edit.Span.End)
         .ToList();
      var groups = new List<(TextSpan Span, List<(int Copy, TextChange Edit)> Edits)>();
      foreach (var edit in edits)
      {
         if (groups.Count > 0 && edit.Edit.Span.Start <= groups[^1].Span.End)
            groups[^1] = (TextSpan.FromBounds(groups[^1].Span.Start, Math.Max(groups[^1].Span.End, edit.Edit.Span.End)), [.. groups[^1].Edits, edit]);
         else
            groups.Add((edit.Edit.Span, [edit]));
      }

      var merged = new List<TextChange>();
      foreach (var (span, group) in groups)
      {
         var texts = group
            .GroupBy(edit => edit.Copy)
            .Select(copy => GetEditedText(text, span, copy.Select(edit => edit.Edit)))
            .Distinct()
            .ToList();
         if (texts.Count > 1)
            return new CopyMerge.Differ(group.Select(edit => edit.Edit).Distinct().ElementAt(1).Span.Start);

         merged.Add(new TextChange(span, texts[0]));
      }

      foreach (var (span, group) in groups)
      {
         for (var copy = 0; copy < copies.Count; copy++)
         {
            if (!group.Any(edit => edit.Copy == copy) && !IsInDisabledText(copies[copy].Root, span))
               return new CopyMerge.Unmade(span.Start, group.Min(edit => edit.Copy), copy);
         }
      }

      return new CopyMerge.Merged(merged);
   }

   /// <summary>
   /// The outcome of <see cref="MergeEdits"/>.
   /// </summary>
   internal abstract record CopyMerge
   {
      /// <summary>
      /// The edits that every copy takes, in the order of their spans.
      /// </summary>
      /// <param name="Edits">The edits of the original text.</param>
      public sealed record Merged(IReadOnlyList<TextChange> Edits) : CopyMerge;

      /// <summary>
      /// A group of edits that copies make differently.
      /// </summary>
      /// <param name="Position">The start of the second distinct edit of the group, in the original text.</param>
      public sealed record Differ(int Position) : CopyMerge;

      /// <summary>
      /// A group of edits that a copy compiles and does not make.
      /// </summary>
      /// <param name="Position">The start of the group's span, in the original text.</param>
      /// <param name="Editor">The index of the first copy that edits the group.</param>
      /// <param name="Copy">The index of the copy that leaves the group's text alone.</param>
      public sealed record Unmade(int Position, int Editor, int Copy) : CopyMerge;
   }

   /// <summary>
   /// Returns the text of <paramref name="span"/> with <paramref name="edits"/> applied, each of which lies inside the
   /// span, in the order of their spans.
   /// </summary>
   private static string GetEditedText(SourceText text, TextSpan span, IEnumerable<TextChange> edits)
   {
      var newText = new StringBuilder();
      var position = span.Start;
      foreach (var edit in edits)
      {
         newText.Append(text.ToString(TextSpan.FromBounds(position, edit.Span.Start))).Append(edit.NewText);
         position = edit.Span.End;
      }

      return newText.Append(text.ToString(TextSpan.FromBounds(position, span.End))).ToString();
   }

   /// <summary>
   /// Returns the edits of one copy of a file, each widened to the whole tokens of the original text that it touches,
   /// and joined with the edits whose widened spans overlap or touch it.
   /// </summary>
   /// <remarks>
   /// A text diff leaves out the characters that an edit shares with the old text, so it can split one token's edit
   /// differently in each copy, as <c>M</c> to <c>base.MN</c> in one copy and to <c>MN</c> in another. Whole tokens make
   /// such edits overlap, so <see cref="MergeEdits"/> compares the text that each copy gives them. An insertion widens
   /// to the token that ends where it starts and to the token that starts there. An edit keeps its own bound where it
   /// lies in trivia or a directive, as text that an <c>#if</c> leaves out of the copy does, so a widened edit never
   /// reaches a directive.
   /// </remarks>
   /// <param name="text">The original text of the file.</param>
   /// <param name="root">The syntax root of the copy's original document, as its project parses it.</param>
   /// <param name="edits">The copy's edits of <paramref name="text"/>.</param>
   internal static List<TextChange> WidenToTokens(SourceText text, SyntaxNode root, IEnumerable<TextChange> edits)
   {
      var groups = new List<(TextSpan Span, List<TextChange> Edits)>();
      foreach (var edit in edits.OrderBy(edit => edit.Span.Start))
      {
         var before = edit.Span.IsEmpty && edit.Span.Start > 0 ? root.FindToken(edit.Span.Start - 1, findInsideTrivia: true) : default;
         var start = IsCode(before) && before.Span.End == edit.Span.Start
            ? before.Span.Start
            : GetCodeToken(root, edit.Span.Start)?.Span.Start ?? edit.Span.Start;
         var end = GetCodeToken(root, edit.Span.IsEmpty ? edit.Span.Start : edit.Span.End - 1)?.Span.End ?? edit.Span.End;
         var span = TextSpan.FromBounds(Math.Min(edit.Span.Start, start), Math.Max(edit.Span.End, end));
         if (groups.Count > 0 && span.Start <= groups[^1].Span.End)
            groups[^1] = (TextSpan.FromBounds(groups[^1].Span.Start, Math.Max(groups[^1].Span.End, span.End)), [.. groups[^1].Edits, edit]);
         else
            groups.Add((span, [edit]));
      }

      return [.. groups.Select(group => new TextChange(group.Span, GetEditedText(text, group.Span, group.Edits)))];
   }

   /// <summary>
   /// Returns the token whose span holds <paramref name="position"/>, a token of a documentation comment included, or
   /// null when the position lies in other trivia or in a directive.
   /// </summary>
   private static SyntaxToken? GetCodeToken(SyntaxNode root, int position)
   {
      var token = root.FindToken(position, findInsideTrivia: true);
      return IsCode(token) && token.Span.Contains(position) ? token : null;
   }

   private static bool IsCode(SyntaxToken token) =>
      !token.IsKind(SyntaxKind.None) && token.Parent?.FirstAncestorOrSelf<DirectiveTriviaSyntax>(ascendOutOfTrivia: false) is null;

   /// <summary>
   /// Returns whether <paramref name="span"/> lies inside text that an <c>#if</c> leaves out of the compilation of
   /// <paramref name="root"/>.
   /// </summary>
   private static bool IsInDisabledText(SyntaxNode root, TextSpan span)
   {
      var trivia = root.FindTrivia(span.Start, findInsideTrivia: true);
      return trivia.IsKind(SyntaxKind.DisabledTextTrivia) && trivia.Span.Start <= span.Start && span.End <= trivia.Span.End;
   }

   /// <summary>
   /// The names that a rename keeps in one file, and the documents that hold a copy of the file.
   /// </summary>
   /// <param name="Documents">The documents of every project that compiles the file.</param>
   /// <param name="Names">The names, each as its span and its text, in source order.</param>
   private sealed record KeptFile(IReadOnlyList<DocumentId> Documents, List<(TextSpan Span, string Text)> Names);

   /// <summary>
   /// Returns the kept names of <see cref="ReferenceSearch.FindRenameNamesAsync"/>, by each document that holds a copy of
   /// a file with such names.
   /// </summary>
   /// <remarks>
   /// A copy of a file holds the names that any copy holds, as an <c>#if</c> can leave a name out of one project's
   /// copy. A copy whose project binds such a name to another member, which the rename does not reach, keeps it too. A
   /// name in a generated document, or at a location that holds no identifier of the symbol's name, is left out.
   /// </remarks>
   /// <exception cref="ToolException">The copies of a file differ in their text, or one copy keeps a name that another
   /// copy renames, as an <c>#if</c> can leave the hiding member out of one project.</exception>
   private static async Task<Dictionary<DocumentId, KeptFile>> FindKeptNamesAsync(
      Solution solution, ISymbol symbol, CancellationToken cancellationToken)
   {
      var names = await ReferenceSearch.FindRenameNamesAsync(symbol, solution, cancellationToken);
      var kept = new Dictionary<DocumentId, KeptFile>();
      foreach (var location in names.Kept)
      {
         if (solution.GetDocument(location.SourceTree) is not { } document
            || await document.GetSyntaxRootAsync(cancellationToken) is not { } root)
            continue;

         var token = root.FindToken(location.SourceSpan.Start, findInsideTrivia: true);
         if (!token.IsKind(SyntaxKind.IdentifierToken) || token.Span != location.SourceSpan || token.ValueText != GetIdentifier(symbol))
            continue;

         if (!kept.TryGetValue(document.Id, out var file))
         {
            file = new KeptFile(GetCopies(solution, document), []);
            var text = await document.GetTextAsync(cancellationToken);
            foreach (var documentId in file.Documents)
            {
               if (!(await GetTextAsync(solution, documentId, cancellationToken)).ContentEquals(text))
               {
                  throw new ToolException(
                     ErrorCodes.InternalError,
                     $"The projects that compile {document.FilePath} hold different texts of it, so the rename of {symbol.ToDisplayString()} cannot keep the names of the members that hide it");
               }

               kept[documentId] = file;
            }
         }

         if (!file.Names.Any(name => name.Span == token.Span))
            file.Names.Add((token.Span, token.Text));
      }

      foreach (var file in kept.Values.Distinct())
         file.Names.Sort((first, second) => first.Span.Start.CompareTo(second.Span.Start));

      foreach (var location in names.Renamed)
      {
         if (solution.GetDocument(location.SourceTree) is not { } document
            || !kept.TryGetValue(document.Id, out var file)
            || !file.Names.Any(name => name.Span == location.SourceSpan))
            continue;

         var line = (await document.GetTextAsync(cancellationToken)).Lines.GetLinePosition(location.SourceSpan.Start).Line + 1;
         throw new ToolException(
            ErrorCodes.NotSupported,
            $"Cannot rename {symbol.ToDisplayString()}: the name at line {line} of {document.FilePath ?? document.Name} keeps its name in one project, where it names a member that only hides {symbol.ToDisplayString()}, and takes the new name in project {document.Project.Name}, which compiles the same file. No single text of the file is right for both projects. Nothing was renamed.");
      }

      return kept;
   }

   /// <summary>
   /// Returns the documents of every project that compiles the document's file, the document included.
   /// </summary>
   /// <remarks>
   /// An additional document can share the file's path, as a project that lists a source file in AdditionalFiles does,
   /// and is left out.
   /// </remarks>
   private static IReadOnlyList<DocumentId> GetCopies(Solution solution, Document document) =>
      document.FilePath is { Length: > 0 } path
         ? [.. solution.GetDocumentIdsWithFilePath(path).Where(documentId => solution.GetDocument(documentId) is not null)]
         : [document.Id];

   /// <summary>
   /// Returns the symbol of <paramref name="marked"/> that <paramref name="symbol"/> of <paramref name="solution"/> is,
   /// found by its documentation ID in the project that declares it.
   /// </summary>
   private static async Task<ISymbol> FindSameSymbolAsync(Solution marked, Solution solution, ISymbol symbol, CancellationToken cancellationToken)
   {
      var declaration = symbol.Locations.FirstOrDefault(location => location.IsInSource);
      if (solution.GetDocument(declaration?.SourceTree) is not { } document
         || DocumentationCommentId.CreateDeclarationId(symbol) is not { } id
         || marked.GetProject(document.Project.Id) is not { } project
         || await project.GetCompilationAsync(cancellationToken) is not { } compilation
         || DocumentationCommentId.GetFirstSymbolForDeclarationId(id, compilation) is not { } same)
      {
         throw new InvalidOperationException($"The rename found no declaration of {symbol.ToDisplayString()} after it kept the names of the members that hide it");
      }

      return same;
   }

   /// <summary>
   /// Returns the identifier that names the symbol in source: the interface member's name for an explicit
   /// implementation, whose own name is qualified by the interface.
   /// </summary>
   private static string GetIdentifier(ISymbol symbol) => symbol switch
   {
      IMethodSymbol { ExplicitInterfaceImplementations: [var implemented, ..] } => implemented.Name,
      IPropertySymbol { ExplicitInterfaceImplementations: [var implemented, ..] } => implemented.Name,
      IEventSymbol { ExplicitInterfaceImplementations: [var implemented, ..] } => implemented.Name,
      _ => symbol.Name,
   };

   private static async Task<SourceText> GetTextAsync(Solution solution, DocumentId documentId, CancellationToken cancellationToken) =>
      await GetDocument(solution, documentId).GetTextAsync(cancellationToken);

   private static Document GetDocument(Solution solution, DocumentId documentId) =>
      solution.GetDocument(documentId) ?? throw new InvalidOperationException($"The solution holds no document {documentId}");

   private RenameFileChange CreateFileChange(
      Document document,
      Microsoft.CodeAnalysis.Text.SourceText oldText,
      List<Microsoft.CodeAnalysis.Text.TextChange> textChanges,
      ToolResultVerbosity verbosity)
   {
      if (verbosity == ToolResultVerbosity.Summary)
      {
         return new RenameFileChange
         {
            FilePath = _workspace.FormatPath(document.FilePath),
            ChangeCount = textChanges.Count
         };
      }

      var documentChanges = textChanges.Take(MaxChangesPerFileInPreview).Select(tc =>
      {
         var lineSpan = oldText.Lines.GetLinePositionSpan(tc.Span);

         if (verbosity == ToolResultVerbosity.Compact)
         {
            return new RenameChangeLocation
            {
               Line = lineSpan.Start.Line + 1,
               Column = lineSpan.Start.Character + 1
            };
         }

         // Full verbosity
         return new RenameChangeLocation
         {
            Line = lineSpan.Start.Line + 1,
            Column = lineSpan.Start.Character + 1,
            StartLine = lineSpan.Start.Line + 1,
            StartColumn = lineSpan.Start.Character + 1,
            EndLine = lineSpan.End.Line + 1,
            EndColumn = lineSpan.End.Character + 1,
            OldText = tc.Span.Length > 0 ? oldText.ToString(tc.Span) : "",
            NewText = tc.NewText
         };
      }).ToList();

      return new RenameFileChange
      {
         FilePath = _workspace.FormatPath(document.FilePath),
         ChangeCount = textChanges.Count,
         Changes = documentChanges,
         Truncated = textChanges.Count > MaxChangesPerFileInPreview
      };
   }
}

#region Result Types

/// <summary>
/// Result for RenameSymbolTool.
/// </summary>
public record RenameSymbolResponse
{
   [Description("Original name of the symbol.")]
   public required string SymbolName { get; init; }

   [Description("Kind of the symbol (class, method, property, etc.).")]
   public required SymbolKindDto SymbolKind { get; init; }

   [Description("New name for the symbol.")]
   public required string NewName { get; init; }

   [Description("Response detail level used.")]
   public ToolResultVerbosity? Verbosity { get; init; }

   [Description("Files affected by the rename.")]
   public required IReadOnlyList<RenameFileChange> Changes { get; init; }

   [Description("Whether this is a preview (changes not applied).")]
   public required bool Preview { get; init; }

   [Description("Whether changes were applied to files.")]
   public required bool Applied { get; init; }

   [Description("Total number of files affected.")]
   public required int TotalFiles { get; init; }

   [Description("Number of files included in Changes (may be limited by maxFiles).")]
   public int? FilesShown { get; init; }
}

/// <summary>
/// File change info for rename operation.
/// </summary>
public record RenameFileChange
{
   [Description("File path affected by the rename.")]
   public required string FilePath { get; init; }

   [Description("Number of text changes in this file.")]
   public required int ChangeCount { get; init; }

   [Description("Individual change locations. Only included at compact/full verbosity.")]
   public IReadOnlyList<RenameChangeLocation>? Changes { get; init; }

   [Description("Whether the changes list was truncated.")]
   public bool? Truncated { get; init; }
}

/// <summary>
/// Individual change location within a file.
/// </summary>
public record RenameChangeLocation
{
   [Description("Line number.")]
   public required int Line { get; init; }

   [Description("Column number.")]
   public required int Column { get; init; }

   [Description("Start line of the change span. Only at full verbosity.")]
   public int? StartLine { get; init; }

   [Description("Start column of the change span. Only at full verbosity.")]
   public int? StartColumn { get; init; }

   [Description("End line of the change span. Only at full verbosity.")]
   public int? EndLine { get; init; }

   [Description("End column of the change span. Only at full verbosity.")]
   public int? EndColumn { get; init; }

   [Description("Original text being replaced. Only at full verbosity.")]
   public string? OldText { get; init; }

   [Description("New text after rename. Only at full verbosity.")]
   public string? NewText { get; init; }
}

#endregion
