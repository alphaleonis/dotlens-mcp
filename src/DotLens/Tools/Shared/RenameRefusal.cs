using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;

namespace DotLens.Tools.Shared;

/// <summary>
/// Provides the refusals of rename_symbol that follow from the symbol and its lookup alone, which analyze_change_impact
/// reports as unsafe renames.
/// </summary>
internal static class RenameRefusal
{
   /// <summary>
   /// Returns why rename_symbol refuses to rename the symbol of <paramref name="target"/> before it renames anything.
   /// </summary>
   /// <remarks>
   /// rename_symbol's own lookup refuses a symbol from metadata with the same message, through
   /// <see cref="SymbolLookupService.FindSingleSourceSymbolAsync{TSymbol}(SymbolLookup, CancellationToken)"/>.
   /// </remarks>
   /// <returns>The message of the refusal, or null when the symbol does not stop the rename.</returns>
   public static async Task<string?> FindAsync(SymbolLookupResult<ISymbol> target, Solution solution, CancellationToken cancellationToken)
   {
      if (target is MetadataSymbolResult<ISymbol>)
         return SymbolLookupService.InMetadataMessage;

      var symbol = target.Symbol;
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

      return null;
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
}
