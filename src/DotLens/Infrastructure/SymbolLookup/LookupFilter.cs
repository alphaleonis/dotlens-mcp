using Microsoft.CodeAnalysis;

namespace DotLens.Infrastructure.SymbolLookup;

/// <summary>
/// A restriction on the symbols that a lookup accepts, with the text that names them in an error.
/// </summary>
/// <param name="Accepts">Returns whether the lookup accepts a symbol.</param>
/// <param name="Description">
/// The kinds of symbol that <paramref name="Accepts"/> accepts, with an article, such as "a method or property". It
/// completes the sentence "Expected …".
/// </param>
public sealed record LookupFilter<TSymbol>(Func<TSymbol, bool> Accepts, string Description) where TSymbol : ISymbol;
