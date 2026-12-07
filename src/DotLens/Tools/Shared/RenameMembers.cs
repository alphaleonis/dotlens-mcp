namespace DotLens.Tools.Shared;

/// <summary>
/// The members that a rename of <paramref name="symbol"/> in <paramref name="solution"/> reaches.
/// </summary>
/// <remarks>
/// The checks of one rename share an instance, so they search the solution for the members once.
/// </remarks>
internal sealed class RenameMembers(ISymbol symbol, Solution solution)
{
   private IReadOnlyList<ISymbol>? _members;

   /// <inheritdoc cref="ReferenceSearch.FindRenameMembersAsync"/>
   public async Task<IReadOnlyList<ISymbol>> GetAsync(CancellationToken cancellationToken) =>
      _members ??= await ReferenceSearch.FindRenameMembersAsync(symbol, solution, cancellationToken);
}
