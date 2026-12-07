using System.Collections.Immutable;
using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;

namespace DotLens.Tools.Shared;

/// <summary>
/// Provides the refusals of rename_symbol that follow from the symbol, its lookup, the members its rename reaches and the
/// code its rename gives, which analyze_change_impact reports as unsafe renames.
/// </summary>
internal static class RenameRefusal
{
   /// <summary>
   /// Returns why rename_symbol refuses to rename the symbol of <paramref name="target"/> before it renames anything.
   /// </summary>
   /// <remarks>
   /// rename_symbol's own lookup refuses a symbol from metadata with the same message, through
   /// <see cref="SymbolLookupService.SelectSingleSourceSymbolAsync{TSymbol}"/>. rename_symbol calls
   /// <see cref="FindWithoutDeclaration"/> before that selection.
   /// </remarks>
   /// <returns>The message of the refusal, or null when the symbol does not stop the rename.</returns>
   public static async Task<string?> FindAsync(SymbolLookupResult<ISymbol> target, Solution solution, CancellationToken cancellationToken)
   {
      if (FindWithoutDeclaration(target.Symbol) is { } withoutDeclaration)
         return withoutDeclaration;

      if (target is MetadataSymbolResult<ISymbol>)
         return SymbolLookupService.InMetadataMessage;

      var symbol = target.Symbol;
      if (FindImplicit(symbol) is { } implicitSymbol)
         return implicitSymbol;

      if (FindOnlyGeneratedFile(symbol, solution) is { } generatedFile)
         return $"{symbol.ToDisplayString()} is declared only in generated code, in {generatedFile}, which a rename does not edit, so its uses would no longer compile. Nothing was renamed.";

      if (symbol is INamedTypeSymbol { IsExtension: true } extension)
         return $"{RoslynHelpers.GetExtensionBlockName(extension)} is an extension block, which has no name to rename. Rename its receiver parameter or its members instead.";

      if (symbol is IMethodSymbol
         {
            MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove,
            AssociatedSymbol: { } owner,
         } accessor)
      {
         return $"{accessor.Name} is an accessor of {RoslynHelpers.GetName(owner)}, which takes its name from it. Rename {RoslynHelpers.GetName(owner)} instead.";
      }

      // A member from metadata keeps its name, so a renamed member would no longer override or implement it.
      if (symbol is IMethodSymbol or IPropertySymbol or IEventSymbol
         && await ReferenceSearch.FindMetadataBaseMemberAsync(symbol, solution, cancellationToken) is { } metadataMember)
      {
         return GetMetadataBaseMessage(symbol, metadataMember);
      }

      if (await ReferenceSearch.FindMetadataTieAsync(symbol, solution, cancellationToken) is { } tie)
         return GetMetadataTieMessage(symbol, tie);

      return null;
   }

   /// <summary>
   /// Returns why rename_symbol refuses <paramref name="symbol"/>, which the language provides without a declaration.
   /// </summary>
   /// <remarks>
   /// The lookup gives such a symbol as one from metadata, so a caller checks it before anything that refuses a symbol
   /// from metadata.
   /// </remarks>
   /// <returns>The message of the refusal, or null when the symbol is not a discard or dynamic.</returns>
   public static string? FindWithoutDeclaration(ISymbol symbol) => symbol switch
   {
      IDiscardSymbol => "_ is a discard, which has no declaration to rename.",
      ITypeSymbol { TypeKind: TypeKind.Dynamic } => "dynamic is a built-in type, which has no declaration to rename.",
      _ => null,
   };

   /// <summary>
   /// Returns why rename_symbol refuses <paramref name="symbol"/>, which the compiler supplies for its owner, or an indexer.
   /// </summary>
   /// <remarks>
   /// A symbol that the compiler supplies has the locations of its owner, so a refusal that reads a symbol's locations
   /// comes after this one.
   /// </remarks>
   /// <returns>The message of the refusal, or null when the symbol is none of these.</returns>
   private static string? FindImplicit(ISymbol symbol) => symbol switch
   {
      IParameterSymbol { IsThis: true } instance =>
         $"this and base refer to the instance of {instance.Type.ToDisplayString()}, which has no declaration to rename.",
      IParameterSymbol
      {
         IsImplicitlyDeclared: true,
         Name: "value",
         ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove } accessor,
      } => $"value is the implicit parameter of {accessor.ToDisplayString()}, which has no declaration to rename.",
      IFieldSymbol { IsImplicitlyDeclared: true, AssociatedSymbol: IPropertySymbol property } =>
         $"field is the implicit backing field of {property.ToDisplayString()}, which has no declaration to rename.",
      IPropertySymbol { IsIndexer: true } indexer => $"{indexer.ToDisplayString()} is an indexer, which has no name to rename.",
      _ => null,
   };

   /// <summary>
   /// Returns the file name of the first declaration of <paramref name="symbol"/>, when every declaration of it in source is
   /// in a generated document.
   /// </summary>
   /// <remarks>
   /// The other part of a partial method, property or event counts as a declaration.
   /// </remarks>
   /// <returns>The file name, or null when the symbol has no declaration in source or one in a regular document.</returns>
   internal static string? FindOnlyGeneratedFile(ISymbol symbol, Solution solution)
   {
      string? first = null;
      foreach (var location in GetDeclarationLocations(symbol))
      {
         if (location.SourceTree is not { } tree)
            continue;

         if (solution.GetDocument(tree) is not SourceGeneratedDocument)
            return null;

         first ??= Path.GetFileName(tree.FilePath);
      }

      return first;
   }

   /// <summary>
   /// Returns why rename_symbol refuses the rename of <paramref name="symbol"/> to <paramref name="newName"/>, when a
   /// generator still declares part of it under its old name after the rename.
   /// </summary>
   /// <remarks>
   /// The check covers types, methods, properties and events, and takes a constructor or destructor as its type. Only a
   /// symbol with a declaration in a generated document calls <paramref name="renameAsync"/>. Its check then
   /// compiles each project that holds such a document, so the project's generators run on the renamed code. A generator
   /// that names its part after the source declaration follows the rename, and the old name then declares nothing.
   /// </remarks>
   /// <param name="renameAsync">Returns <paramref name="solution"/> with the symbol renamed, as rename_symbol renames
   /// it.</param>
   /// <returns>The message of the refusal, or null when the symbol has no declaration in a generated document, the new
   /// name is the old one, or no generated document declares the old name after the rename.</returns>
   public static async Task<string?> FindKeptByGeneratorAsync(
      ISymbol symbol, string newName, Solution solution, Func<Task<Solution>> renameAsync, CancellationToken cancellationToken)
   {
      // The rename of a constructor or destructor renames its type.
      var renamedSymbol = symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor or MethodKind.Destructor, ContainingType: { } type }
         ? type
         : symbol;
      if (renamedSymbol is not (INamedTypeSymbol or IMethodSymbol or IPropertySymbol or IEventSymbol))
         return null;

      var projectIds = GetDeclarationLocations(renamedSymbol)
         .Select(location => location.SourceTree is { } tree ? solution.GetDocument(tree) : null)
         .OfType<SourceGeneratedDocument>()
         .Select(document => document.Project.Id)
         .Distinct()
         .ToList();
      if (projectIds.Count == 0
         || string.Equals(newName, renamedSymbol.Name, StringComparison.Ordinal)
         || DocumentationCommentId.CreateDeclarationId(renamedSymbol) is not { } declarationId)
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
                  return $"{renamedSymbol.ToDisplayString()} is partly declared in generated code, in {Path.GetFileName(tree.FilePath)}, and its generator keeps that part named {renamedSymbol.Name}, so after the rename the code would no longer compile. Nothing was renamed.";
            }
         }
      }

      return null;
   }

   /// <summary>
   /// Returns the locations of <paramref name="symbol"/> and, for a partial method, property or event, of its other part.
   /// </summary>
   private static ImmutableArray<Location> GetDeclarationLocations(ISymbol symbol)
   {
      ISymbol? otherPart = symbol switch
      {
         IMethodSymbol method => method.PartialImplementationPart ?? method.PartialDefinitionPart,
         IPropertySymbol property => property.PartialImplementationPart ?? property.PartialDefinitionPart,
         IEventSymbol @event => @event.PartialImplementationPart ?? @event.PartialDefinitionPart,
         _ => null,
      };
      return otherPart is null ? symbol.Locations : symbol.Locations.AddRange(otherPart.Locations);
   }

   /// <summary>
   /// Returns the message that refuses the rename of <paramref name="symbol"/>, which also renames the member of
   /// <paramref name="tie"/>.
   /// </summary>
   private static string GetMetadataTieMessage(ISymbol symbol, MetadataTie tie)
   {
      var name = symbol.ToDisplayString();
      var memberName = tie.Member.ToDisplayString();
      var metadataName = tie.MetadataMember.ToDisplayString();
      var isSymbol = ReferenceSearch.IsSameSymbol(tie.Member, symbol);
      if (tie.Implementer is { } implementer)
      {
         var typeName = implementer.ToDisplayString();
         var tieText = isSymbol
            ? $"{metadataName} implements it for {typeName}."
            : $"it would also rename {memberName}, which {metadataName} implements for {typeName}.";
         var reason = HasDefaultImplementation(tie.Member, implementer)
            ? $"Under another name, a call of {memberName} on a {typeName} would run a default implementation of {memberName}, not {metadataName}."
            : $"Under another name, {memberName} would have no implementation in {typeName}, so the code would not compile.";
         return $"Cannot rename {name}: {tieText} {metadataName} is declared in metadata and keeps its name. {reason} Nothing was renamed.";
      }

      if (isSymbol)
         return GetMetadataBaseMessage(symbol, tie.MetadataMember);

      var verb = tie.MetadataMember.ContainingType is { TypeKind: TypeKind.Interface } ? "implements" : "overrides";
      return $"Cannot rename {name}: it would also rename {memberName}, which {verb} {metadataName}. {metadataName} is declared in metadata and keeps its name. {GetReason(tie.Member, tie.MetadataMember)} Nothing was renamed.";
   }

   /// <summary>
   /// Returns whether <paramref name="interfaceMember"/> has a body, or an interface of <paramref name="type"/> implements
   /// it with one, which then implements it for <paramref name="type"/> under another name.
   /// </summary>
   private static bool HasDefaultImplementation(ISymbol interfaceMember, INamedTypeSymbol type) =>
      !interfaceMember.IsAbstract
      || type.AllInterfaces.SelectMany(implemented => implemented.GetMembers()).Any(member => !member.IsAbstract && GetExplicitImplementations(member).Any(implemented => ReferenceSearch.IsSameSymbol(implemented, interfaceMember)));

   private static IEnumerable<ISymbol> GetExplicitImplementations(ISymbol member) => member switch
   {
      IMethodSymbol method => method.ExplicitInterfaceImplementations,
      IPropertySymbol property => property.ExplicitInterfaceImplementations,
      IEventSymbol @event => @event.ExplicitInterfaceImplementations,
      _ => [],
   };

   /// <summary>
   /// Returns the message that refuses the rename of <paramref name="symbol"/>, which overrides or implements
   /// <paramref name="metadataMember"/>, a member from metadata.
   /// </summary>
   private static string GetMetadataBaseMessage(ISymbol symbol, ISymbol metadataMember)
   {
      var verb = metadataMember.ContainingType is { TypeKind: TypeKind.Interface } ? "implements" : "overrides";
      return $"Cannot rename {symbol.ToDisplayString()}: it {verb} {metadataMember.ToDisplayString()}, which is declared in metadata and keeps its name. {GetReason(symbol, metadataMember)} Nothing was renamed.";
   }

   /// <summary>
   /// Returns why <paramref name="member"/> breaks under another name, as it overrides or implements
   /// <paramref name="metadataMember"/>, a member from metadata.
   /// </summary>
   /// <remarks>
   /// An implicit implementation can compile under another name, as when its class inherits another implementation of
   /// the member, so the reason for it does not say that the code would not compile.
   /// </remarks>
   private static string GetReason(ISymbol member, ISymbol metadataMember)
   {
      var name = member.ToDisplayString();
      var baseName = metadataMember.ToDisplayString();
      return member switch
      {
         IMethodSymbol { ExplicitInterfaceImplementations.Length: > 0 }
            or IPropertySymbol { ExplicitInterfaceImplementations.Length: > 0 }
            or IEventSymbol { ExplicitInterfaceImplementations.Length: > 0 } =>
            "An explicit implementation must have the name of the member it implements, so the code would not compile.",
         _ when metadataMember.ContainingType is { TypeKind: TypeKind.Interface } => $"Under another name, {name} would no longer implement {baseName}.",
         _ => $"Under another name, {name} would no longer override {baseName}, so the code would not compile.",
      };
   }
}
