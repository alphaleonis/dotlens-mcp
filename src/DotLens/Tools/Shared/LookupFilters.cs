using DotLens.Infrastructure.SymbolLookup;
using Microsoft.CodeAnalysis;

namespace DotLens.Tools.Shared;

/// <summary>
/// Provides the lookup filters that several tools share.
/// </summary>
public static class LookupFilters
{
   /// <summary>
   /// Accepts the methods that <see cref="RoslynSymbolExtensions.IsCallableMethod(IMethodSymbol)"/> accepts.
   /// </summary>
   public static readonly LookupFilter<IMethodSymbol> CallableMethod = new(method => method.IsCallableMethod(), "a callable method");

   public static readonly LookupFilter<INamedTypeSymbol> ClassOrStruct =
      new(type => type.TypeKind is TypeKind.Class or TypeKind.Struct, "a class or struct");
}
