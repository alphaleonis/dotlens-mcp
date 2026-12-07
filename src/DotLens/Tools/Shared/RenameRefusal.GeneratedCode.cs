namespace DotLens.Tools.Shared;

internal static partial class RenameRefusal
{
   /// <summary>
   /// Returns why rename_symbol refuses the rename of <paramref name="symbol"/> to <paramref name="newName"/>, when a
   /// generator still declares the old name after the rename and source no longer matches it.
   /// </summary>
   /// <remarks>
   /// The check covers types, methods, properties, events, namespaces and the type parameters of types. It takes a
   /// constructor or destructor as its type. Only a symbol with a declaration in a generated document, or a namespace
   /// that holds a type with one, calls <paramref name="renameAsync"/>. Its check then compiles each project that holds
   /// such a document, so the project's generators run on the renamed code. A generator that names its part after the
   /// source declaration follows the rename, and the old name then declares nothing.
   /// </remarks>
   /// <param name="renameAsync">Returns <paramref name="solution"/> with the symbol renamed, as rename_symbol renames
   /// it.</param>
   /// <returns>The message of the refusal, or null when the new name is the old one or the rename leaves no generated
   /// declaration behind.</returns>
   public static async Task<string?> FindKeptByGeneratorAsync(
      ISymbol symbol, string newName, Solution solution, Func<Task<Solution>> renameAsync, CancellationToken cancellationToken)
   {
      // The rename of a constructor or destructor renames its type.
      var renamedSymbol = symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor or MethodKind.Destructor, ContainingType: { } type }
         ? type
         : symbol;
      if (string.Equals(newName, renamedSymbol.Name, StringComparison.Ordinal))
         return null;

      return renamedSymbol switch
      {
         INamespaceSymbol { IsGlobalNamespace: false } renamedNamespace => await FindKeptTypeAsync(renamedNamespace, newName, solution, renameAsync, cancellationToken),
         ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Type } typeParameter => await FindKeptTypeParameterAsync(typeParameter, solution, renameAsync, cancellationToken),
         INamedTypeSymbol or IMethodSymbol or IPropertySymbol or IEventSymbol => await FindKeptPartAsync(renamedSymbol, solution, renameAsync, cancellationToken),
         _ => null,
      };
   }

   private static async Task<string?> FindKeptPartAsync(
      ISymbol symbol, Solution solution, Func<Task<Solution>> renameAsync, CancellationToken cancellationToken)
   {
      var projectIds = GetDeclarationLocations(symbol)
         .Select(location => location.SourceTree is { } tree ? solution.GetDocument(tree) : null)
         .OfType<SourceGeneratedDocument>()
         .Select(document => document.Project.Id)
         .Distinct()
         .ToList();
      if (projectIds.Count == 0 || DocumentationCommentId.CreateDeclarationId(symbol) is not { } declarationId)
         return null;

      var renamed = await renameAsync();

      foreach (var projectId in projectIds)
      {
         if (renamed.GetProject(projectId) is not { } project || await project.GetCompilationAsync(cancellationToken) is not { } compilation)
            continue;

         foreach (var declared in DocumentationCommentId.GetSymbolsForDeclarationId(declarationId, compilation))
         {
            foreach (var location in GetDeclarationLocations(declared))
            {
               if (location.SourceTree is { } tree && renamed.GetDocument(tree) is SourceGeneratedDocument)
                  return $"{symbol.ToDisplayString()} is partly declared in generated code, in {Path.GetFileName(tree.FilePath)}, and its generator keeps that part named {symbol.Name}, so after the rename the code would no longer compile. Nothing was renamed.";
            }
         }
      }

      return null;
   }

   private static async Task<string?> FindKeptTypeParameterAsync(
      ITypeParameterSymbol typeParameter, Solution solution, Func<Task<Solution>> renameAsync, CancellationToken cancellationToken)
   {
      if (typeParameter.ContainingType is not { } type || DocumentationCommentId.CreateDeclarationId(type) is not { } declarationId)
         return null;

      // A project that compiles another copy of the type's file has generated parts of its own.
      var projectIds = new List<ProjectId>();
      foreach (var projectId in typeParameter.Locations
         .Select(location => solution.GetDocument(location.SourceTree))
         .OfType<Document>()
         .SelectMany(document => document.GetLinkedDocumentIds().Add(document.Id))
         .Select(documentId => documentId.ProjectId)
         .Distinct())
      {
         if (await FindTypeAsync(declarationId, projectId, solution, cancellationToken) is { } declared && GetGeneratedDeclarations(declared, solution).Count > 0)
            projectIds.Add(projectId);
      }

      if (projectIds.Count == 0)
         return null;

      var renamed = await renameAsync();

      foreach (var projectId in projectIds)
      {
         if (await FindTypeAsync(declarationId, projectId, renamed, cancellationToken) is not { } declared)
            continue;

         foreach (var declaration in GetGeneratedDeclarations(declared, renamed))
         {
            if (await declaration.GetSyntaxAsync(cancellationToken) is TypeDeclarationSyntax { TypeParameterList.Parameters: var parameters }
               && parameters[typeParameter.Ordinal].Identifier.ValueText == typeParameter.Name)
            {
               return $"{typeParameter.Name} is a type parameter of {type.ToDisplayString()}, which is partly declared in generated code, in {Path.GetFileName(declaration.SyntaxTree.FilePath)}, and its generator keeps that part's type parameter named {typeParameter.Name}, so after the rename the code would no longer compile. Nothing was renamed.";
            }
         }
      }

      return null;
   }

   /// <summary>
   /// Returns why rename_symbol refuses to rename a namespace, when a generator keeps a type in the old namespace, and the
   /// rename moves a source part of the type or leaves a use of it in source without a target.
   /// </summary>
   /// <remarks>
   /// A rename edits the namespaces of one full name in every project, so the check covers the types of all projects. It
   /// counts a type's parts and uses in source before and after the rename, so a part or a use that still reaches the
   /// type, as through a generated global using, does not refuse the rename.
   /// </remarks>
   private static async Task<string?> FindKeptTypeAsync(
      INamespaceSymbol renamedNamespace, string newName, Solution solution, Func<Task<Solution>> renameAsync, CancellationToken cancellationToken)
   {
      var types = await FindGeneratedTypesAsync(renamedNamespace, solution, cancellationToken);
      if (types.Count == 0)
         return null;

      var renamed = await renameAsync();

      var keptTypes = new List<(INamedTypeSymbol Type, INamedTypeSymbol Kept, string Message)>();
      foreach (var (projectId, type) in types)
      {
         if (DocumentationCommentId.CreateDeclarationId(type) is not { } declarationId
            || await FindTypeAsync(declarationId, projectId, renamed, cancellationToken) is not { } kept
            || GetGeneratedDeclarations(kept, renamed) is not [var generated, ..])
            continue;

         var message = $"{renamedNamespace.ToDisplayString()} holds {type.ToDisplayString()}, which is declared in generated code, in {Path.GetFileName(generated.SyntaxTree.FilePath)}, and its generator keeps it in {type.ContainingNamespace.ToDisplayString()}, so the rename would separate it from the source that belongs to it or uses it. Nothing was renamed.";
         if (CountSourceDeclarations(kept, renamed) < CountSourceDeclarations(type, solution))
            return message;

         keptTypes.Add((type, kept, message));
      }

      foreach (var (type, kept, message) in keptTypes)
      {
         var uses = await CountSourceUsesAsync(type, solution, cancellationToken);
         if ((uses > 0 && await CountSourceUsesAsync(kept, renamed, cancellationToken) < uses)
            || await LosesNamespaceAsync(type.ContainingNamespace, renamedNamespace, newName, solution, renamed, cancellationToken))
            return message;
      }

      return null;
   }

   /// <summary>
   /// Returns the types in <paramref name="container"/>, or in a namespace nested in it, that generated documents declare,
   /// each with its project.
   /// </summary>
   /// <remarks>
   /// A type nested in another type is left out, as the generated document then also declares the outer type. So is a
   /// file-local type, which no source can declare or use.
   /// </remarks>
   private static async Task<List<(ProjectId ProjectId, INamedTypeSymbol Type)>> FindGeneratedTypesAsync(
      INamespaceSymbol container, Solution solution, CancellationToken cancellationToken)
   {
      var containerNames = GetNames(container);
      var types = new List<(ProjectId ProjectId, INamedTypeSymbol Type)>();
      foreach (var project in solution.Projects)
      {
         var found = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
         foreach (var document in await project.GetSourceGeneratedDocumentsAsync(cancellationToken))
         {
            if (await document.GetSyntaxRootAsync(cancellationToken) is not CompilationUnitSyntax root
               || await document.GetSemanticModelAsync(cancellationToken) is not { } model)
               continue;

            foreach (var declaration in root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
               .Where(node => node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax))
            {
               if (model.GetDeclaredSymbol(declaration, cancellationToken) is INamedTypeSymbol { IsFileLocal: false } type
                  && GetNames(type.ContainingNamespace).Take(containerNames.Count).SequenceEqual(containerNames)
                  && found.Add(type))
                  types.Add((project.Id, type));
            }
         }
      }

      return types;
   }

   /// <summary>
   /// Returns the type with the declaration ID that the project itself declares, or null when it declares none.
   /// </summary>
   private static async Task<INamedTypeSymbol?> FindTypeAsync(
      string declarationId, ProjectId projectId, Solution solution, CancellationToken cancellationToken)
   {
      if (solution.GetProject(projectId) is not { } project || await project.GetCompilationAsync(cancellationToken) is not { } compilation)
         return null;

      return DocumentationCommentId.GetSymbolsForDeclarationId(declarationId, compilation)
         .OfType<INamedTypeSymbol>()
         .FirstOrDefault(type => !type.IsFileLocal && SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly));
   }

   private static List<SyntaxReference> GetGeneratedDeclarations(INamedTypeSymbol type, Solution solution) =>
      [.. type.DeclaringSyntaxReferences.Where(declaration => solution.GetDocument(declaration.SyntaxTree) is SourceGeneratedDocument)];

   private static int CountSourceDeclarations(INamedTypeSymbol type, Solution solution) =>
      type.DeclaringSyntaxReferences.Count(declaration => solution.GetDocument(declaration.SyntaxTree) is not SourceGeneratedDocument);

   /// <summary>
   /// Returns the number of uses in source that find the type or one of its extension members by its name.
   /// </summary>
   /// <remarks>
   /// The call of an extension member needs the namespace of its class without naming the class.
   /// </remarks>
   private static async Task<int> CountSourceUsesAsync(INamedTypeSymbol type, Solution solution, CancellationToken cancellationToken)
   {
      var extensionMembers = type.GetTypeMembers()
         .Where(nested => nested.IsExtension)
         .SelectMany(block => block.GetMembers())
         .Concat(type.GetMembers().Where(member => member is IMethodSymbol { IsExtensionMethod: true }));
      var count = 0;
      foreach (var symbol in extensionMembers.Prepend(type))
         count += (await FindSourceUsesAsync(symbol, solution, cancellationToken)).Count;

      return count;
   }

   /// <summary>
   /// Returns the references to <paramref name="symbol"/> from code in source.
   /// </summary>
   /// <remarks>
   /// A name in a documentation comment, or in the text of a SuppressMessage attribute, does not stop the code from
   /// compiling.
   /// </remarks>
   private static async Task<List<SourceReference>> FindSourceUsesAsync(ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      var uses = new List<SourceReference>();
      foreach (var reference in await ReferenceSearch.FindReferencesAsync(symbol, solution, cancellationToken))
      {
         if (reference.Document is SourceGeneratedDocument || await reference.Document.GetSyntaxRootAsync(cancellationToken) is not { } root)
            continue;

         var token = root.FindToken(reference.Location.SourceSpan.Start, findInsideTrivia: true);
         if (!token.IsKind(SyntaxKind.StringLiteralToken) && token.Parent?.IsPartOfStructuredTrivia() != true)
            uses.Add(reference);
      }

      return uses;
   }

   /// <summary>
   /// Returns whether source refers to <paramref name="container"/>, or to a namespace between it and
   /// <paramref name="renamedNamespace"/>, in a project that has no namespace of the new name after the rename.
   /// </summary>
   /// <remarks>
   /// A namespace that only generated code declares keeps its old name, so a using directive for it would no longer
   /// compile.
   /// </remarks>
   private static async Task<bool> LosesNamespaceAsync(
      INamespaceSymbol container, INamespaceSymbol renamedNamespace, string newName, Solution solution, Solution renamed, CancellationToken cancellationToken)
   {
      var renamedDepth = GetNames(renamedNamespace).Count;
      for (var current = container; GetNames(current) is var names && names.Count >= renamedDepth; current = current.ContainingNamespace)
      {
         List<string> newNames = [.. names.Take(renamedDepth - 1), newName, .. names.Skip(renamedDepth)];
         foreach (var projectId in (await FindSourceUsesAsync(current, solution, cancellationToken)).Select(use => use.Document.Project.Id).Distinct())
         {
            if (renamed.GetProject(projectId) is not { } project || await project.GetCompilationAsync(cancellationToken) is not { } compilation)
               continue;

            var found = newNames.Aggregate(
               (INamespaceSymbol?)compilation.GlobalNamespace,
               (parent, name) => parent?.GetNamespaceMembers().FirstOrDefault(member => member.Name == name));
            if (found is null)
               return true;
         }
      }

      return false;
   }

   /// <summary>
   /// Returns the names of the namespaces from the outermost one to <paramref name="symbol"/>, none for the global
   /// namespace.
   /// </summary>
   private static List<string> GetNames(INamespaceSymbol symbol)
   {
      var names = new List<string>();
      for (var current = symbol; !current.IsGlobalNamespace; current = current.ContainingNamespace)
         names.Insert(0, current.Name);

      return names;
   }
}
