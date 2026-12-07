using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using DotLens.Infrastructure;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Operations;

namespace DotLens.Tools.Shared;

/// <summary>
/// A reference that find-references reports in source: the symbol it refers to and where.
/// </summary>
/// <param name="Definition">The searched symbol, or a symbol that find-references cascades to.</param>
/// <param name="Document">The document that holds the reference.</param>
/// <param name="Location">The reference's location in <paramref name="Document"/>.</param>
/// <param name="IsImplicit">Whether the code at the location uses the symbol without naming it, as a foreach calls
/// GetEnumerator.</param>
internal sealed record SourceReference(ISymbol Definition, Document Document, Location Location, bool IsImplicit);

/// <summary>
/// The names in source of the members that a rename reaches, see <see cref="ReferenceSearch.FindRenameNamesAsync"/>.
/// </summary>
/// <param name="Kept">The declarations and explicit uses of the members that relate to the renamed member only by
/// hiding. Only the declarations of members count, as an accessor's declaration names its keyword, and a backing
/// field's declaration is its property's name.</param>
/// <param name="Renamed">The declarations and explicit uses of the other members, or none when
/// <paramref name="Kept"/> is empty.</param>
internal sealed record RenameNames(IReadOnlyList<Location> Kept, IReadOnlyList<Location> Renamed);

/// <summary>
/// A member in source that a rename reaches, tied to a member from metadata, see
/// <see cref="ReferenceSearch.FindMetadataTieAsync"/>.
/// </summary>
/// <param name="Member">The member in source.</param>
/// <param name="MetadataMember">The member from metadata.</param>
/// <param name="Implementer">The type in source for which <paramref name="MetadataMember"/> implements
/// <paramref name="Member"/>, or null when <paramref name="Member"/> overrides or implements
/// <paramref name="MetadataMember"/>.</param>
internal sealed record MetadataTie(ISymbol Member, ISymbol MetadataMember, INamedTypeSymbol? Implementer);

/// <summary>
/// A reference that find-callers reports, with the member that it binds to when that is not the searched member.
/// </summary>
/// <param name="Location">The reference's location in source.</param>
/// <param name="Through">The member that the reference binds to, such as an interface member that the searched member
/// implements, or null when it binds to the searched member itself.</param>
internal sealed record CallSite(Location Location, ISymbol? Through);

/// <summary>
/// The code that refers to a symbol from inside one method, property, field or event.
/// </summary>
/// <param name="CallingSymbol">The method, property, field or event that holds the references, or null for top-level
/// statements.</param>
/// <param name="Sites">The references in source, in source order.</param>
internal sealed record SymbolCallers(ISymbol? CallingSymbol, List<CallSite> Sites)
{
   /// <summary>The locations of <see cref="Sites"/>, in source order.</summary>
   public IReadOnlyList<Location> Locations => [.. Sites.Select(site => site.Location)];
}

/// <summary>
/// Finds references and callers with <see cref="SymbolFinder"/>, with its indexer references in null-conditional
/// accesses replaced by a scan of the element bindings. Both searches also add the calls that the compiler inserts, see
/// <see cref="ImplicitCalls"/>, and list a site that both report once.
/// </summary>
/// <remarks>
/// <see cref="SymbolFinder"/> reports a use in a file that several projects compile once for each project and each
/// linked copy of the symbol. Both searches list such a use once, matched by <see cref="SiteComparer"/>.
/// <para>
/// <see cref="SymbolFinder"/> matches an indexer against the whole access after the <c>?</c> and reports it at that
/// access's start. So it misses the indexer in <c>a?[0] = v</c> and <c>a?[0].M()</c>, and reports the indexer of
/// <c>[1]</c> at the <c>[0]</c> of <c>a?[0][1]</c>. See <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Workspaces/Core/Portable/FindSymbols/FindReferences/Finders/PropertySymbolReferenceFinder.cs#L269-L286">ComputeConditionalAccessInformation</see>.
/// </para>
/// </remarks>
internal static class ReferenceSearch
{
   /// <summary>
   /// Returns the references in source to <paramref name="symbol"/> and to the symbols that find-references cascades to.
   /// </summary>
   /// <remarks>
   /// The references are those of <see cref="FindRenameScopeAsync"/>, except the Dispose calls of usings, see
   /// <see cref="IsAtUsingAsync"/>. A call that the compiler inserts and that binds to one of the definitions left
   /// counts as a written call there, see <see cref="FindInsertedReferencesAsync"/>, and a site that
   /// <see cref="SymbolFinder"/> reports is listed once. A delegate's constructor also has the creations with a
   /// target-typed new, see <see cref="FindTargetTypedDelegateCreationsAsync"/>, and a class's constructor the base
   /// calls of derived classes, see <see cref="FindBaseConstructorCallsAsync"/>.
   /// <para>
   /// For an event's add or remove accessor, the references are the uses of the event that run the accessor, see
   /// <see cref="RunsEventAccessor"/>, as <see cref="SymbolFinder"/> reports no use of the accessor itself.
   /// </para>
   /// <para>
   /// A use in a file that several projects compile is listed once for each symbol that it refers to, with the
   /// document and definition of the first project that reports it.
   /// </para>
   /// </remarks>
   public static async Task<IReadOnlyList<SourceReference>> FindReferencesAsync(
      ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      var eventAccessor = GetEventAccessor(symbol);
      var searchedMember = eventAccessor?.AssociatedSymbol ?? symbol;
      var referencedSymbols = (await FindRenameScopeAsync(searchedMember, solution, cancellationToken)).All;

      var references = new List<SourceReference>();
      var indexers = new List<IPropertySymbol>();
      foreach (var referenced in referencedSymbols)
      {
         var indexer = referenced.Definition is IPropertySymbol { IsIndexer: true } property ? property : null;
         if (indexer is not null)
            indexers.Add(indexer);

         foreach (var location in referenced.Locations)
         {
            if (!location.Location.IsInSource
               || await IsAtUsingAsync(location.Location, cancellationToken)
               || (referenced.Definition is IMethodSymbol { MethodKind: MethodKind.Constructor } && await IsAtConstructorWithoutBaseCallAsync(location.Location, cancellationToken))
               || (indexer is not null && await IsAtBindingAsync(location.Location, cancellationToken))
               || (eventAccessor is not null && !await RunsEventAccessorAsync(location.Document, location.Location, eventAccessor, cancellationToken)))
               continue;

            references.Add(new SourceReference(referenced.Definition, location.Document, location.Location, location.IsImplicit));
         }
      }

      var definitions = referencedSymbols.Select(referenced => referenced.Definition).ToList();
      foreach (var (document, _, location, isInserted) in await FindBaseConstructorCallsAsync(searchedMember, solution, cancellationToken))
         references.Add(new SourceReference(FindCalledDefinition(definitions, searchedMember) ?? searchedMember, document, location, IsImplicit: isInserted));

      foreach (var (document, _, location) in await FindTargetTypedDelegateCreationsAsync(searchedMember, solution, cancellationToken))
         references.Add(new SourceReference(FindCalledDefinition(definitions, searchedMember) ?? searchedMember, document, location, IsImplicit: true));

      var sites = new HashSet<Location>(references.Select(reference => reference.Location), SiteComparer.Instance);
      foreach (var (call, definition) in await FindInsertedReferencesAsync(definitions, solution, cancellationToken))
      {
         if (sites.Add(call.Location))
            references.Add(new SourceReference(definition, call.Document, call.Location, IsImplicit: true));
      }

      if (indexers.Count == 0)
         return DistinctReferences(references);

      foreach (var binding in await FindIndexerBindingsAsync(solution, indexers, cancellationToken))
      {
         var definition = indexers.FirstOrDefault(indexer => binding.Indexers.Any(bound => IsSameSymbol(bound, indexer)));
         if (definition is not null)
            references.Add(new SourceReference(definition, binding.Document, binding.Location, IsImplicit: false));
      }

      return DistinctReferences(references);
   }

   /// <summary>
   /// What find-references finds for a member, less the definitions that a rename of the member does not change, see
   /// <see cref="FindRenameScopeAsync"/>.
   /// </summary>
   /// <param name="All">Everything found, <paramref name="Linked"/> included.</param>
   /// <param name="Linked">What only the searches of the linked members' projects found.</param>
   private sealed record RenameScope(List<ReferencedSymbol> All, List<ReferencedSymbol> Linked);

   /// <summary>
   /// Returns what <see cref="SymbolFinder"/> finds for <paramref name="searchedMember"/>, with the uses of the members
   /// it links to in the projects that its search skips, less the definitions that a rename of it does not change.
   /// </summary>
   /// <remarks>
   /// A rename does not change the members that relate to the searched member only by hiding, see
   /// <see cref="FindHidingOnlyMembersAsync"/>, or the members that link to it only through a member from metadata, see
   /// <see cref="FindLinkedThroughMetadataAsync"/>.
   /// <para>
   /// <see cref="SymbolFinder"/> picks the projects to search from the searched member and the members it overrides or
   /// implements. It walks them in dependency order and adds the members it links in each project before it searches
   /// that project, see <see href="https://github.com/dotnet/roslyn/blob/51056aa6a1d0ca4efb249fddf463cbe2dc715ddc/src/Workspaces/Core/Portable/FindSymbols/FindReferences/FindReferencesSearchEngine.cs#L98-L157">FindReferencesSearchEngine</see>.
   /// A member below <see cref="GetOwnBaseMembers"/> of the searched member, see <see cref="IsBelow"/>, is linked in its
   /// own project before that project is searched, so each project that can refer to it is searched for it. Another
   /// linked member can be missed: with <c>Both : IA, IB</c>, a search of IA.M links IB.M only in Both's project, so it
   /// misses IB.M's uses in the projects that it skips or searches before Both's, such as IB's own. So each such member
   /// in source left after the rename rules is searched in the projects that can refer to it, see
   /// <see cref="GetSearchScope"/>, until those searches link no other such member.
   /// </para>
   /// </remarks>
   private static async Task<RenameScope> FindRenameScopeAsync(ISymbol searchedMember, Solution solution, CancellationToken cancellationToken)
   {
      var forms = WithExtensionBlockMember(searchedMember);
      var found = new List<ReferencedSymbol>();
      foreach (var searched in forms)
         found.AddRange(await SymbolFinder.FindReferencesAsync(searched, solution, cancellationToken));

      var unrenamed = await FindUnrenamedAsync(searchedMember, found, solution, cancellationToken);
      var linked = new List<ReferencedSymbol>();
      List<ISymbol>? tops = null;
      var below = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
      var searchedFor = new Dictionary<ISymbol, HashSet<ProjectId>>(SymbolEqualityComparer.Default);
      while (true)
      {
         var pending = new List<(ISymbol Member, HashSet<ProjectId> Projects)>();
         foreach (var definition in found.Concat(linked).Select(referenced => referenced.Definition))
         {
            var member = GetNamedMember(definition.OriginalDefinition);
            if (member is not (IMethodSymbol or IPropertySymbol or IEventSymbol) || !IsInSource(member) || below.Contains(member))
               continue;

            tops ??= [.. forms.SelectMany(form => GetOwnBaseMembers(GetNamedMember(form.OriginalDefinition)))];
            if (IsBelow(member, tops))
            {
               below.Add(member);
               continue;
            }

            if (IsAmong(member, unrenamed) || GetSearchScope(solution, [member], cancellationToken) is not { } projects)
               continue;

            if (searchedFor.TryGetValue(member, out var searched))
               projects.ExceptWith(searched);
            else
               searchedFor[member] = [];

            if (projects.Count > 0 && !pending.Any(entry => SymbolEqualityComparer.Default.Equals(entry.Member, member)))
               pending.Add((member, projects));
         }

         if (pending.Count == 0)
            break;

         foreach (var (member, projects) in pending)
         {
            searchedFor[member].UnionWith(projects);
            var documents = ImmutableHashSet.CreateBuilder<Document>();
            foreach (var project in projects.Select(solution.GetProject).OfType<Project>())
               documents.UnionWith([.. project.Documents, .. await project.GetSourceGeneratedDocumentsAsync(cancellationToken)]);

            linked.AddRange(await SymbolFinder.FindReferencesAsync(member, solution, documents.ToImmutable(), cancellationToken));
         }

         unrenamed = await FindUnrenamedAsync(searchedMember, [.. found, .. linked], solution, cancellationToken);
      }

      found.AddRange(linked);
      found.RemoveAll(IsUnrenamed);
      linked.RemoveAll(IsUnrenamed);
      return new RenameScope(found, linked);

      bool IsUnrenamed(ReferencedSymbol referenced) => IsAmong(GetNamedMember(referenced.Definition), unrenamed);
   }

   /// <summary>
   /// Returns <paramref name="member"/>, the members that it overrides, transitively, and the interface members that each
   /// of these implements through its own type.
   /// </summary>
   /// <remarks>
   /// It reads only the member's own types, as <c>FindImplementedInterfaceMembersAsync</c> on a member of object
   /// searches every class, see <see cref="BaseMemberCache"/>. It can leave out a member that <see cref="SymbolFinder"/> also starts from, which then only
   /// costs <see cref="FindRenameScopeAsync"/> a search that finds nothing new.
   /// </remarks>
   private static List<ISymbol> GetOwnBaseMembers(ISymbol member)
   {
      var bases = new List<ISymbol>();
      for (var current = member; current is not null; current = GetOverriddenMember(current)?.OriginalDefinition)
      {
         bases.Add(current);
         bases.AddRange(GetExplicitImplementations(current).Select(implemented => implemented.OriginalDefinition));
         if (current.ContainingType is not { } type)
            continue;

         foreach (var candidate in type.AllInterfaces.SelectMany(implemented => implemented.GetMembers(current.Name)))
         {
            if (SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(candidate)?.OriginalDefinition, current))
               bases.Add(candidate.OriginalDefinition);
         }
      }

      return bases;

      static IEnumerable<ISymbol> GetExplicitImplementations(ISymbol member) => member switch
      {
         IMethodSymbol method => method.ExplicitInterfaceImplementations,
         IPropertySymbol property => property.ExplicitInterfaceImplementations,
         IEventSymbol @event => @event.ExplicitInterfaceImplementations,
         _ => [],
      };
   }

   /// <summary>
   /// Returns whether <paramref name="member"/> is one of <paramref name="tops"/>, or overrides or implements one of them
   /// through its own type, transitively.
   /// </summary>
   /// <remarks>
   /// It reads only the override chain and the interfaces of each type on it, so it needs no search of the solution. A
   /// member that implements an interface member only through a derived type, as Base.M does for
   /// <c>Derived : Base, IFoo</c>, is not below it.
   /// </remarks>
   private static bool IsBelow(ISymbol member, IReadOnlyList<ISymbol> tops)
   {
      for (var current = member; current is not null; current = GetOverriddenMember(current)?.OriginalDefinition)
      {
         if (IsAmong(current, tops) || tops.Any(top => ImplementsThroughOwnType(current, top)))
            return true;
      }

      return false;

      static bool ImplementsThroughOwnType(ISymbol member, ISymbol interfaceMember)
      {
         if (member.ContainingType is not { } type || interfaceMember.ContainingType is not { TypeKind: TypeKind.Interface } owner)
            return false;

         foreach (var implemented in type.AllInterfaces.Where(candidate => IsSameSymbol(candidate, owner)))
         {
            foreach (var candidate in implemented.GetMembers(interfaceMember.Name).Where(candidate => IsSameSymbol(candidate, interfaceMember)))
            {
               if (SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(candidate)?.OriginalDefinition, member))
                  return true;
            }
         }

         return false;
      }
   }

   private static async Task<List<ISymbol>> FindUnrenamedAsync(
      ISymbol searchedMember, IReadOnlyList<ReferencedSymbol> found, Solution solution, CancellationToken cancellationToken)
   {
      var cascaded = found.Select(referenced => referenced.Definition).ToList();
      return
      [
         .. await FindHidingOnlyMembersAsync(searchedMember, cascaded, solution, cancellationToken),
         .. await FindLinkedThroughMetadataAsync(searchedMember, cascaded, solution, cancellationToken),
      ];
   }

   /// <summary>
   /// Returns the names in source that only the searches of the linked members' projects of
   /// <see cref="FindRenameScopeAsync"/> find: the declarations of the members found and their written uses.
   /// </summary>
   /// <remarks>
   /// A name can also be one that Roslyn's rename changes, as the declaration of a linked member. A symbol without
   /// <see cref="HasHierarchyAsync"/> links to no member, and needs no search.
   /// </remarks>
   public static async Task<IReadOnlyList<Location>> FindLinkedRenameNamesAsync(ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      var names = new List<Location>();
      if (!await HasHierarchyAsync(symbol, solution, cancellationToken))
         return names;

      foreach (var referenced in (await FindRenameScopeAsync(symbol, solution, cancellationToken)).Linked)
      {
         if (IsSameSymbol(GetNamedMember(referenced.Definition), referenced.Definition))
            names.AddRange(referenced.Definition.Locations.Where(location => location.IsInSource));

         names.AddRange(referenced.Locations.Where(location => !location.IsImplicit && location.Location.IsInSource).Select(location => location.Location));
      }

      return names;
   }

   /// <summary>
   /// Returns the calls that the compiler inserts and that bind to one of <paramref name="definitions"/>, each with the
   /// definition it refers to, see <see cref="FindCalledDefinition"/>.
   /// </summary>
   /// <remarks>
   /// An inserted call refers to the member it binds to, as a written call there would. The scan covers the shapes of
   /// every definition, as a using on a type parameter binds to IDisposable.Dispose, which the definitions of an
   /// implementation of it hold.
   /// </remarks>
   private static async Task<List<(ImplicitCall Call, ISymbol Definition)>> FindInsertedReferencesAsync(
      IReadOnlyList<ISymbol> definitions, Solution solution, CancellationToken cancellationToken)
   {
      List<ISymbol> members = [.. definitions.Select(definition => GetMemberTarget(definition.OriginalDefinition))];
      var shapes = await GetInsertedCallShapesAsync(members, solution, cancellationToken);
      if (shapes == ImplicitCallShapes.None)
         return [];

      var calls = new List<(ImplicitCall Call, ISymbol Definition)>();
      foreach (var call in await FindImplicitCallsAsync(solution, members, shapes, cancellationToken))
      {
         if (FindCalledDefinition(definitions, GetMemberTarget(call.Member)) is { } definition)
            calls.Add((call, definition));
      }

      return calls;
   }

   /// <summary>
   /// Returns the kinds of code that can call one of <paramref name="members"/> without naming it, see
   /// <see cref="ImplicitCalls.GetShapes"/>.
   /// </summary>
   /// <remarks>
   /// The Add of a class is decided by its derived classes, see <see cref="ImplicitCalls.GetAddBaseClass"/>.
   /// </remarks>
   private static async Task<ImplicitCallShapes> GetInsertedCallShapesAsync(
      IEnumerable<ISymbol> members, Solution solution, CancellationToken cancellationToken)
   {
      var shapes = ImplicitCallShapes.None;
      foreach (var member in members)
      {
         shapes |= ImplicitCalls.GetShapes(member);
         if (ImplicitCalls.GetAddBaseClass(member) is { } owner
            && (await SymbolFinder.FindDerivedClassesAsync(owner, solution, transitive: true, cancellationToken: cancellationToken)).Any(ImplicitCalls.IsEnumerable))
            shapes |= ImplicitCalls.CollectionAddShapes;
      }

      return shapes;
   }

   /// <summary>
   /// Finds the members in source, other than the one a call binds to, whose find-callers search lists the call: the
   /// members that the bound member overrides or implements, its overrides and implementations, the members that share
   /// one of those with it, and for an inserted Dispose or DisposeAsync call, the re-implementations of the interface
   /// member.
   /// </summary>
   /// <remarks>
   /// A member counts when <see cref="CallRules"/> for it counts the call, as find-callers decides. One finder keeps the
   /// searches of each member, so it serves the calls of one method.
   /// </remarks>
   internal sealed class CallTargets(Solution solution)
   {
      private readonly Dictionary<ISymbol, List<ISymbol>> _hierarchies = new(SymbolEqualityComparer.Default);
      private readonly BaseMemberCache _baseMembers = new();
      private readonly Dictionary<ISymbol, CallRules> _rules = new(SymbolEqualityComparer.Default);
      private readonly Dictionary<ISymbol, List<ISymbol>> _shared = new(SymbolEqualityComparer.Default);
      private readonly Reimplementations _reimplementations = new(solution);

      /// <summary>
      /// Returns the members in source that override or implement <paramref name="member"/>, and their overrides in
      /// turn, abstract ones included, whose find-callers search lists the call at <paramref name="location"/>.
      /// </summary>
      /// <param name="member">The member that the call binds to.</param>
      /// <param name="location">Where find-callers reports the call.</param>
      /// <param name="cancellationToken">The token to cancel the search.</param>
      /// <returns>The members, or an empty list when nothing can override or implement the member, or the call is made
      /// through base.</returns>
      public async Task<List<ISymbol>> FindOverridesAndImplementationsAsync(ISymbol member, Location location, CancellationToken cancellationToken)
      {
         // CallRules counts a call through base for none of these members, so the search is skipped.
         var called = GetMemberTarget(member.OriginalDefinition);
         if (!CanBeOverridden(called) || await IsThroughBaseAsync(location, cancellationToken))
            return [];

         var hierarchy = await GetHierarchyAsync(called, cancellationToken);
         var listed = new List<ISymbol>();
         var seen = new HashSet<ISymbol>(DeclarationComparer.Instance) { called };
         foreach (var candidate in hierarchy.Where(candidate => candidate.Locations.Any(site => site.IsInSource) && seen.Add(candidate)))
         {
            if (await ListsCallUnderAsync(candidate, member, location, cancellationToken))
               listed.Add(candidate);
         }

         return listed;
      }

      /// <summary>
      /// Returns the members in source that <paramref name="member"/> overrides or implements, and theirs in turn, whose
      /// find-callers search lists the call at <paramref name="location"/>.
      /// </summary>
      /// <param name="member">The member that the call binds to.</param>
      /// <param name="location">Where find-callers reports the call.</param>
      /// <param name="cancellationToken">The token to cancel the search.</param>
      /// <returns>The members in the order of <see cref="GetBaseMembersAsync"/>, or an empty list when none is in source or
      /// none lists the call, as for a call through base.</returns>
      public async Task<List<ISymbol>> FindBaseMembersAsync(ISymbol member, Location location, CancellationToken cancellationToken)
      {
         var called = GetMemberTarget(member.OriginalDefinition);
         var listed = new List<ISymbol>();
         var seen = new HashSet<ISymbol>(DeclarationComparer.Instance) { called };
         foreach (var found in await GetBaseMembersAsync(called, _baseMembers, solution, cancellationToken))
         {
            var candidate = GetMemberTarget(found.OriginalDefinition);
            if (candidate.Locations.Any(site => site.IsInSource)
               && seen.Add(candidate)
               && await ListsCallUnderAsync(candidate, member, location, cancellationToken))
               listed.Add(candidate);
         }

         return listed;
      }

      /// <summary>
      /// Returns the members in source that share an override or implementation with <paramref name="member"/>, see
      /// <see cref="FindSharedMembersAsync"/>, whose find-callers search lists the call at <paramref name="location"/>.
      /// </summary>
      /// <param name="member">The member that the call binds to.</param>
      /// <param name="location">Where find-callers reports the call.</param>
      /// <param name="cancellationToken">The token to cancel the search.</param>
      /// <returns>The members, or an empty list when nothing can override or implement the member, or the call is made
      /// through base.</returns>
      public async Task<List<ISymbol>> FindSharingMembersAsync(ISymbol member, Location location, CancellationToken cancellationToken)
      {
         var called = GetMemberTarget(member.OriginalDefinition);
         if (!CanBeOverridden(called) || await IsThroughBaseAsync(location, cancellationToken))
            return [];

         if (!_shared.TryGetValue(called, out var shared))
            _shared[called] = shared = await FindSharedMembersAsync(called, await GetHierarchyAsync(called, cancellationToken), _baseMembers, solution, cancellationToken);

         var listed = new List<ISymbol>();
         foreach (var candidate in shared.Where(IsInSource))
         {
            if (await ListsCallUnderAsync(candidate, member, location, cancellationToken))
               listed.Add(candidate);
         }

         return listed;
      }

      /// <summary>
      /// Returns the members of <see cref="Reimplementations.FindAsync"/> for an inserted Dispose or DisposeAsync call
      /// whose find-callers search lists the call at <paramref name="location"/>.
      /// </summary>
      /// <param name="interfaceMember">The interface member that the compiler calls.</param>
      /// <param name="receiver">The static type of the value that the call disposes.</param>
      /// <param name="location">Where find-callers reports the call.</param>
      /// <param name="cancellationToken">The token to cancel the search.</param>
      public async Task<List<ISymbol>> FindReimplementationsAsync(
         IMethodSymbol interfaceMember, ITypeSymbol? receiver, Location location, CancellationToken cancellationToken)
      {
         var listed = new List<ISymbol>();
         foreach (var candidate in await _reimplementations.FindAsync(interfaceMember, receiver, cancellationToken))
         {
            if (await ListsCallUnderAsync(candidate, interfaceMember, location, cancellationToken))
               listed.Add(candidate);
         }

         return listed;
      }

      private async Task<List<ISymbol>> GetHierarchyAsync(ISymbol called, CancellationToken cancellationToken)
      {
         if (!_hierarchies.TryGetValue(called, out var hierarchy))
            _hierarchies[called] = hierarchy = await FindHierarchyMembersAsync(called, solution, cancellationToken);

         return hierarchy;
      }

      private async Task<bool> ListsCallUnderAsync(ISymbol candidate, ISymbol member, Location location, CancellationToken cancellationToken)
      {
         if (!_rules.TryGetValue(candidate, out var rules))
            _rules[candidate] = rules = new CallRules(candidate, solution, _baseMembers);

         return await rules.CountsAsync(member, location, cancellationToken);
      }
   }

   /// <summary>
   /// Returns what <paramref name="search"/> finds in the projects that can refer to <paramref name="symbol"/>: those
   /// that declare it and those that depend on them, or every project for a symbol from metadata, see
   /// <see cref="GetSearchScope"/>.
   /// </summary>
   /// <remarks>
   /// A search of several projects with one assembly name returns only one of the types they declare with one name, so
   /// each such project is searched apart from the others.
   /// </remarks>
   private static async Task<List<T>> SearchProjectsAsync<T>(
      Solution solution, ISymbol symbol, Func<IImmutableSet<Project>, Task<IEnumerable<T>>> search, CancellationToken cancellationToken)
   {
      var scope = GetSearchScope(solution, [symbol], cancellationToken);
      var projects = scope is null ? solution.Projects : scope.Select(solution.GetProject).OfType<Project>();
      var rounds = projects
         .GroupBy(project => project.AssemblyName, StringComparer.Ordinal)
         .SelectMany(group => group.Select((project, index) => (project, index)))
         .GroupBy(entry => entry.index, entry => entry.project);
      var found = new List<T>();
      foreach (var round in rounds)
         found.AddRange(await search(ImmutableHashSet.CreateRange(round)));

      return found;
   }

   /// <summary>
   /// Returns the members that implement <paramref name="member"/>, an interface member, in the projects that can refer
   /// to it, see <see cref="SearchProjectsAsync{T}"/>.
   /// </summary>
   /// <remarks>
   /// They include the implementations in the types of <see cref="FindPlatformSubtypesAsync"/>.
   /// </remarks>
   private static async Task<List<ISymbol>> FindImplementationsAsync(ISymbol member, Solution solution, CancellationToken cancellationToken)
   {
      var implementations = await SearchProjectsAsync(solution, member, projects => SymbolFinder.FindImplementationsAsync(member, solution, projects, cancellationToken), cancellationToken);
      if (member.ContainingType is not { } contract)
         return implementations;

      foreach (var type in await FindPlatformSubtypesAsync(contract.OriginalDefinition, solution, cancellationToken))
      {
         var implemented = type.AllInterfaces
            .Where(candidate => IsSameSymbol(candidate, contract))
            .SelectMany(candidate => candidate.GetMembers(member.Name))
            .Where(candidate => IsSameSymbol(candidate, member));
         implementations.AddRange(implemented.Select(type.FindImplementationForInterfaceMember).OfType<ISymbol>());
      }

      return implementations;
   }

   /// <summary>
   /// Returns what <c>SymbolFinder.FindOverridesAsync</c> finds for <paramref name="member"/> in the projects that can
   /// refer to it, see <see cref="SearchProjectsAsync{T}"/>.
   /// </summary>
   /// <remarks>
   /// They include the overrides in the types of <see cref="FindPlatformSubtypesAsync"/>.
   /// </remarks>
   private static async Task<List<ISymbol>> FindOverridesAsync(ISymbol member, Solution solution, CancellationToken cancellationToken)
   {
      var overrides = await SearchProjectsAsync(solution, member, projects => SymbolFinder.FindOverridesAsync(member, solution, projects, cancellationToken), cancellationToken);
      if (member.ContainingType is not { } owner)
         return overrides;

      foreach (var type in await FindPlatformSubtypesAsync(owner.OriginalDefinition, solution, cancellationToken))
         overrides.AddRange(type.GetMembers(member.Name).Where(candidate => OverridesMember(candidate, member)));

      return overrides;
   }

   /// <summary>
   /// Returns the types in source that derive from <paramref name="definition"/>, a type of the .NET platform, or the
   /// classes and structs that implement it, through the copy of any target framework, see <see cref="GetPlatformId"/>.
   /// </summary>
   /// <returns>The types, or an empty list when the type is no platform type.</returns>
   /// <remarks>
   /// SymbolFinder does not match the copies of one platform type to each other, so a search from the copy of one
   /// target framework misses the types that derive from or implement another's, see
   /// CrossFrameworkFixtureTests.OutgoingCalls_CallOnAFrameworkInterfaceMember_ListsTheImplementationsOfTheOtherProject.
   /// </remarks>
   private static async Task<List<INamedTypeSymbol>> FindPlatformSubtypesAsync(
      INamedTypeSymbol definition, Solution solution, CancellationToken cancellationToken)
   {
      if (GetPlatformId(definition) is null)
         return [];

      var subtypes = new List<INamedTypeSymbol>();
      foreach (var project in solution.Projects.Where(project => project.SupportsCompilation))
      {
         if (await project.GetCompilationAsync(cancellationToken) is not { } compilation)
            continue;

         subtypes.AddRange(compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type, cancellationToken)
            .OfType<INamedTypeSymbol>()
            .Where(candidate => definition.TypeKind == TypeKind.Interface
               ? candidate.TypeKind is TypeKind.Class or TypeKind.Struct && candidate.AllInterfaces.Any(known => IsSameSymbol(known, definition))
               : DerivesFrom(candidate, definition)));
      }

      return subtypes;
   }

   /// <summary>
   /// Returns <paramref name="called"/>, its implementations and their overrides, abstract ones included.
   /// </summary>
   private static async Task<List<ISymbol>> FindHierarchyMembersAsync(ISymbol called, Solution solution, CancellationToken cancellationToken)
   {
      var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { called };
      List<ISymbol> direct = [called];
      if (called.ContainingType is { TypeKind: TypeKind.Interface })
         direct.AddRange((await FindImplementationsAsync(called, solution, cancellationToken)).Select(implementation => implementation.OriginalDefinition).Where(seen.Add));

      // FindOverridesAsync is transitive, so the overrides it returns need no search of their own. When nothing
      // overrides the member, it also returns the members that hide it with new and their overrides.
      var members = new List<ISymbol>(direct);
      foreach (var member in direct.Where(member => member is { IsVirtual: true } or { IsAbstract: true } or { IsOverride: true }))
         members.AddRange((await FindOverridesAsync(member, solution, cancellationToken)).Select(found => found.OriginalDefinition).Where(found => OverridesMember(found, member)).Where(seen.Add));

      return [.. members.Select(member => GetMemberTarget(member))];
   }

   private static bool CanBeOverridden(ISymbol member) =>
      member is { IsVirtual: true } or { IsAbstract: true } or { IsOverride: true, IsSealed: false };

   /// <summary>
   /// Returns the members outside the hierarchy of <paramref name="target"/> that an override or implementation of it in
   /// source also overrides or implements, each as <see cref="GetMemberTarget"/> gives it.
   /// </summary>
   /// <param name="target">The member, as <see cref="GetMemberTarget"/> gives it.</param>
   /// <param name="hierarchy">The members of <see cref="FindHierarchyMembersAsync"/> for <paramref name="target"/>.</param>
   /// <param name="baseMembers">The cache of <see cref="GetBaseMembersAsync"/>.</param>
   /// <param name="solution">The solution to search.</param>
   /// <param name="cancellationToken">The token to cancel the search.</param>
   /// <remarks>
   /// A call that binds to such a member runs the shared override or implementation on a value of its type, so
   /// find-callers on <paramref name="target"/> lists the call, and find-callers on the member lists the calls that bind
   /// to <paramref name="target"/>. As <c>Pool : PoolBase, IDisposable</c> overrides PoolBase.Dispose with the
   /// Dispose that implements IDisposable.Dispose, PoolBase.Dispose and IDisposable.Dispose share it. The members
   /// that <paramref name="target"/> overrides or implements, and those in <paramref name="hierarchy"/>, are its own.
   /// </remarks>
   private static async Task<List<ISymbol>> FindSharedMembersAsync(
      ISymbol target, List<ISymbol> hierarchy, BaseMemberCache baseMembers, Solution solution, CancellationToken cancellationToken)
   {
      List<ISymbol> own = [.. hierarchy, .. await GetBaseMembersAsync(target, baseMembers, solution, cancellationToken)];

      // IsAmong compares documentation comment IDs once symbol equality fails, so the set settles most lookups first.
      var ownDefinitions = new HashSet<ISymbol>(own.Select(member => member.OriginalDefinition), SymbolEqualityComparer.Default);
      var shared = new List<ISymbol>();
      foreach (var member in hierarchy.Where(member => IsInSource(member) && !IsSameSymbol(member, target)))
      {
         foreach (var baseMember in await GetBaseMembersAsync(member, baseMembers, solution, cancellationToken))
         {
            var candidate = GetMemberTarget(baseMember.OriginalDefinition);
            if (!ownDefinitions.Contains(candidate.OriginalDefinition) && !IsAmong(candidate, own) && !IsAmong(candidate, shared))
               shared.Add(candidate);
         }
      }

      return shared;
   }

   /// <summary>
   /// Finds the members that the classes in source derived from a class map an interface member to, when that class's
   /// own implementation differs: the members that re-implement it, and their overrides. Each search is kept by class
   /// and interface member.
   /// </summary>
   /// <remarks>
   /// An inserted Dispose or DisposeAsync call on a value of a class binds to the class's implementation, see
   /// <see cref="ImplicitCalls.BindDispose"/>. Through the interface member, the call runs a re-implementation when the
   /// value is of the derived class, or an override of it when the value is of a class that overrides it. So
   /// find-callers on the re-implementation and on its overrides lists the call. A written call of the class's member
   /// names that member and runs no re-implementation.
   /// </remarks>
   internal sealed class Reimplementations(Solution solution)
   {
      private readonly Dictionary<ISymbol, Dictionary<ISymbol, List<ISymbol>>> _byType = new(SymbolEqualityComparer.Default);

      /// <summary>
      /// Returns the members in source that a class derived from <paramref name="receiver"/> maps
      /// <paramref name="interfaceMember"/> to, other than the implementation of <paramref name="receiver"/> itself,
      /// and their overrides in source, transitively.
      /// </summary>
      /// <returns>The members' original definitions, or an empty list when the receiver is no class.</returns>
      public async Task<List<ISymbol>> FindAsync(IMethodSymbol interfaceMember, ITypeSymbol? receiver, CancellationToken cancellationToken)
      {
         if (receiver is not INamedTypeSymbol { TypeKind: TypeKind.Class } type)
            return [];

         if (!_byType.TryGetValue(type.OriginalDefinition, out var byMember))
            _byType[type.OriginalDefinition] = byMember = new Dictionary<ISymbol, List<ISymbol>>(SymbolEqualityComparer.Default);

         if (!byMember.TryGetValue(interfaceMember.OriginalDefinition, out var found))
            byMember[interfaceMember.OriginalDefinition] = found = await SearchAsync(interfaceMember, type, cancellationToken);

         return found;
      }

      private async Task<List<ISymbol>> SearchAsync(IMethodSymbol interfaceMember, INamedTypeSymbol type, CancellationToken cancellationToken)
      {
         var own = type.FindImplementationForInterfaceMember(interfaceMember);
         var found = new List<ISymbol>();
         foreach (var derived in await SymbolFinder.FindDerivedClassesAsync(type.OriginalDefinition, solution, transitive: true, cancellationToken: cancellationToken))
         {
            var mapped = derived.AllInterfaces
               .Where(contract => IsSameSymbol(contract, interfaceMember.ContainingType))
               .SelectMany(contract => contract.GetMembers(interfaceMember.Name))
               .Where(candidate => IsSameSymbol(candidate, interfaceMember))
               .Select(derived.FindImplementationForInterfaceMember)
               .OfType<ISymbol>();
            foreach (var implementation in mapped)
            {
               if (IsInSource(derived)
                  && IsInSource(implementation)
                  && (own is null || !IsSameSymbol(implementation, own))
                  && !IsAmong(implementation, found))
                  found.Add(implementation.OriginalDefinition);
            }
         }

         // A class that overrides a re-implementation inherits the interface mapping to it, so the mapping names the
         // re-implementation and not the override that runs.
         foreach (var reimplementation in found.Where(CanBeOverridden).ToList())
         {
            foreach (var overriding in await FindOverridesAsync(reimplementation, solution, cancellationToken))
            {
               var candidate = overriding.OriginalDefinition;
               if (IsInSource(candidate) && OverridesMember(candidate, reimplementation) && !IsAmong(candidate, found))
                  found.Add(candidate);
            }
         }

         return found;
      }
   }

   /// <summary>
   /// Returns the names in source of the members that a rename of <paramref name="symbol"/> reaches: those that it must
   /// leave alone, the members of <see cref="FindHidingOnlyMembersAsync"/>, and those that it changes.
   /// </summary>
   /// <remarks>
   /// Find-references cascades to a hiding member only through a virtual, abstract or override member, see
   /// <see cref="FindHierarchyMembersAsync"/>, which an interface member reaches through its implementations. So a
   /// symbol without <see cref="HasHierarchyAsync"/> has no names to keep, and needs no find-references search.
   /// </remarks>
   public static async Task<RenameNames> FindRenameNamesAsync(ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      if (!await HasHierarchyAsync(symbol, solution, cancellationToken))
         return new RenameNames([], []);

      var referencedSymbols = (await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken)).ToList();
      var hidingOnly = await FindHidingOnlyMembersAsync(symbol, referencedSymbols.Select(referenced => referenced.Definition), solution, cancellationToken);
      if (hidingOnly.Count == 0)
         return new RenameNames([], []);

      var kept = new List<Location>();
      var renamed = new List<Location>();
      foreach (var referenced in referencedSymbols)
      {
         var names = IsAmong(GetNamedMember(referenced.Definition), hidingOnly) ? kept : renamed;
         if (IsSameSymbol(GetNamedMember(referenced.Definition), referenced.Definition))
            names.AddRange(referenced.Definition.Locations.Where(location => location.IsInSource));

         names.AddRange(referenced.Locations.Where(location => !location.IsImplicit && location.Location.IsInSource).Select(location => location.Location));
      }

      return new RenameNames(kept, renamed);
   }

   /// <summary>
   /// Returns whether <paramref name="symbol"/> is a method, property or event that is virtual, abstract, an override, an
   /// interface member or an implementation of one, so that find-references can cascade from it to other members.
   /// </summary>
   private static async Task<bool> HasHierarchyAsync(ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      var member = GetNamedMember(symbol.OriginalDefinition);
      return CanBeHidden(member)
         && (member is not { IsVirtual: false, IsAbstract: false, IsOverride: false, ContainingType.TypeKind: not TypeKind.Interface }
            || (await SymbolFinder.FindImplementedInterfaceMembersAsync(member, solution, cancellationToken: cancellationToken)).Any());
   }

   /// <summary>
   /// Returns the nearest member from metadata that <paramref name="member"/> overrides or implements.
   /// </summary>
   /// <returns>The first such member in the order of <see cref="GetBaseMembersAsync"/>, which also follows the members in
   /// source, or null when every member that it overrides or implements is in source.</returns>
   public static async Task<ISymbol?> FindMetadataBaseMemberAsync(ISymbol member, Solution solution, CancellationToken cancellationToken) =>
      (await GetBaseMembersAsync(member, new BaseMemberCache(), solution, cancellationToken))
         .FirstOrDefault(baseMember => !baseMember.Locations.Any(location => location.IsInSource));

   /// <summary>
   /// Returns the methods, properties and events that a rename of <paramref name="symbol"/> reaches through overriding or
   /// interface implementation, the symbol included, those from metadata too.
   /// </summary>
   /// <remarks>
   /// The members are those of <see cref="FindRenameScopeAsync"/>. A file that several projects compile gives the copy of
   /// each project.
   /// </remarks>
   /// <returns>The members, or none when the symbol has no <see cref="HasHierarchyAsync"/>.</returns>
   public static async Task<IReadOnlyList<ISymbol>> FindRenameMembersAsync(ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      if (!await HasHierarchyAsync(symbol, solution, cancellationToken))
         return [];

      return
      [
         .. (await FindRenameScopeAsync(symbol, solution, cancellationToken)).All
            .Select(referenced => GetNamedMember(referenced.Definition.OriginalDefinition))
            .Where(member => member is IMethodSymbol or IPropertySymbol or IEventSymbol)
            .Distinct(SymbolEqualityComparer.Default),
      ];
   }

   /// <summary>
   /// Returns the first member in source among <paramref name="members"/>, the members of
   /// <see cref="FindRenameMembersAsync"/>, that overrides or implements a member from metadata, or that a member from
   /// metadata implements for a type in source.
   /// </summary>
   /// <remarks>
   /// A member from metadata stays among the members only as such a tie, see <see cref="FindLinkedThroughMetadataAsync"/>,
   /// so members without one need no search of the ties. The members are taken in their order, and each one's members
   /// from metadata in the order of <see cref="GetBaseMembersAsync"/>.
   /// </remarks>
   /// <returns>The tie, or null when no member has one.</returns>
   public static async Task<MetadataTie?> FindMetadataTieAsync(IReadOnlyList<ISymbol> members, Solution solution, CancellationToken cancellationToken)
   {
      if (members.All(IsInSource))
         return null;

      var baseMembers = new BaseMemberCache();
      foreach (var member in members.Where(IsInSource))
      {
         if ((await GetBaseMembersAsync(member, baseMembers, solution, cancellationToken)).FirstOrDefault(baseMember => !IsInSource(baseMember)) is { } metadataBase)
            return new MetadataTie(member, metadataBase, Implementer: null);

         if (await FindMetadataImplementationAsync(member, solution, cancellationToken) is { } tie)
            return tie;
      }

      return null;
   }

   /// <summary>
   /// Returns the first type in source for which a member from metadata implements <paramref name="member"/>, with
   /// that member.
   /// </summary>
   /// <returns>The tie, or null when <paramref name="member"/> is not an interface member or no such type exists.</returns>
   private static async Task<MetadataTie?> FindMetadataImplementationAsync(ISymbol member, Solution solution, CancellationToken cancellationToken)
   {
      if (member.ContainingType is not { TypeKind: TypeKind.Interface } owner)
         return null;

      foreach (var type in await SymbolFinder.FindImplementationsAsync(owner, solution, cancellationToken: cancellationToken))
      {
         if (!IsInSource(type))
            continue;

         foreach (var implemented in type.AllInterfaces.Where(candidate => IsSameSymbol(candidate, owner)))
         {
            foreach (var candidate in implemented.GetMembers(member.Name).Where(candidate => IsSameSymbol(candidate, member)))
            {
               if (type.FindImplementationForInterfaceMember(candidate) is { } implementation && !IsInSource(implementation))
                  return new MetadataTie(member, implementation, type);
            }
         }
      }

      return null;
   }

   /// <summary>
   /// Returns the members among <paramref name="definitions"/>, the symbols that find-references cascades to from
   /// <paramref name="symbol"/>, that relate to it only by hiding, with the members related to those.
   /// </summary>
   /// <remarks>
   /// When nothing overrides a virtual member, find-references also cascades to the members that hide it with new, see
   /// <see cref="FindHierarchyMembersAsync"/>, and on from them to their overrides and interface members.
   /// <para>
   /// The searched member's family is the searched member and the definitions that override or implement a family
   /// member, or that a family member overrides or implements. A definition outside the family hides when it is a class
   /// member of the kind and name of a family member of a class that its class derives from, or the other way round.
   /// The result holds those definitions and the definitions outside the family that relate to them in turn.
   /// </para>
   /// </remarks>
   private static async Task<List<ISymbol>> FindHidingOnlyMembersAsync(
      ISymbol symbol, IEnumerable<ISymbol> definitions, Solution solution, CancellationToken cancellationToken)
   {
      var searched = GetNamedMember(symbol.OriginalDefinition);
      if (!CanBeHidden(searched))
         return [];

      var members = definitions.Select(definition => GetNamedMember(definition.OriginalDefinition)).ToList();
      if (!HasHidingPair([searched, .. members]))
         return [];

      var outside = new List<ISymbol>();
      foreach (var member in members)
      {
         if (!IsSameSymbol(member, searched) && !IsAmong(member, outside))
            outside.Add(member);
      }

      var baseMembers = new BaseMemberCache();
      var family = await TakeRelatedAsync([searched], outside, baseMembers, solution, cancellationToken);
      List<ISymbol> hiding = [.. outside.Where(member => member is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol or IEventSymbol
         && family.Any(relative => HidesOrIsHiddenBy(member, relative)))];
      outside.RemoveAll(member => IsAmong(member, hiding));
      return await TakeRelatedAsync(hiding, outside, baseMembers, solution, cancellationToken);

      static bool HidesOrIsHiddenBy(ISymbol member, ISymbol relative) =>
         member.ContainingType is { TypeKind: TypeKind.Class } memberType
         && relative.ContainingType is { TypeKind: TypeKind.Class } relativeType
         && member.Kind == relative.Kind
         && member.Name == relative.Name
         && (DerivesFrom(memberType, relativeType) || DerivesFrom(relativeType, memberType));
   }

   /// <summary>
   /// Returns whether one of <paramref name="members"/> has the kind and name of another in a base class of its own
   /// class, and does not override it, which any member that relates by hiding needs.
   /// </summary>
   /// <remarks>
   /// It reads only the members and their base classes, so a search whose cascade holds no such pair skips the
   /// searches of the family. Classes compare by documentation ID, as two projects can hold their own symbols of one
   /// class.
   /// </remarks>
   private static bool HasHidingPair(IReadOnlyList<ISymbol> members)
   {
      var typeIds = new Dictionary<INamedTypeSymbol, string?>(SymbolEqualityComparer.Default);
      var classMembers = members.Where(member => member.ContainingType is { TypeKind: TypeKind.Class }).ToList();
      var byKey = classMembers.ToLookup(member => (GetTypeId(member.ContainingType), member.Kind, member.Name));
      foreach (var member in classMembers)
      {
         for (var type = member.ContainingType.BaseType; type is not null; type = type.BaseType)
         {
            if (byKey[(GetTypeId(type), member.Kind, member.Name)].Any(baseMember => !OverridesMember(member, baseMember)))
               return true;
         }
      }

      return false;

      string? GetTypeId(INamedTypeSymbol type)
      {
         var definition = type.OriginalDefinition;
         if (!typeIds.TryGetValue(definition, out var id))
            typeIds[definition] = id = definition.GetDocumentationCommentId();

         return id;
      }
   }

   /// <summary>
   /// Returns <paramref name="seeds"/> with the members of <paramref name="candidates"/> that override or implement them,
   /// or that they override or implement, transitively. It removes the members it returns from <paramref name="candidates"/>.
   /// </summary>
   private static async Task<List<ISymbol>> TakeRelatedAsync(
      List<ISymbol> seeds, List<ISymbol> candidates, BaseMemberCache baseMembers, Solution solution, CancellationToken cancellationToken)
   {
      var related = new List<ISymbol>(seeds);
      for (var index = 0; index < related.Count; index++)
      {
         var member = related[index];
         var memberBases = await GetBaseMembersAsync(member, baseMembers, solution, cancellationToken);
         foreach (var candidate in candidates.ToList())
         {
            if (OverridesMember(candidate, member)
               || OverridesMember(member, candidate)
               || IsAmong(candidate, memberBases)
               || IsAmong(member, await GetBaseMembersAsync(candidate, baseMembers, solution, cancellationToken)))
            {
               related.Add(candidate);
               candidates.Remove(candidate);
            }
         }
      }

      return related;
   }

   /// <summary>
   /// Returns the definitions that find-references cascades to from <paramref name="symbol"/> only through a member from
   /// metadata, as from an override of object.ToString to the other overrides of object.ToString. A rename of the
   /// searched member does not reach them, as it cannot rename the member from metadata.
   /// </summary>
   /// <remarks>
   /// The links start at the searched member. From each linked member, they continue to the members that it overrides
   /// or implements, transitively. They continue to the members that override or implement a linked member only from the
   /// searched member or from a member in source. So a member from metadata that the searched member overrides stays
   /// linked, and the calls bound to it stay.
   /// <para>
   /// The result holds the definitions outside the links that are from metadata or that override or implement a member
   /// from metadata, and the definitions that relate to them in turn. Other definitions outside the links stay.
   /// </para>
   /// </remarks>
   private static async Task<List<ISymbol>> FindLinkedThroughMetadataAsync(
      ISymbol symbol, IReadOnlyList<ISymbol> definitions, Solution solution, CancellationToken cancellationToken)
   {
      List<ISymbol> searched = [.. WithExtensionBlockMember(symbol).Select(member => GetNamedMember(member.OriginalDefinition))];
      if (!searched.Any(IsMethodPropertyOrEvent))
         return [];

      var outside = new List<ISymbol>();
      var byId = new Dictionary<string, List<ISymbol>>(StringComparer.Ordinal);
      foreach (var definition in definitions.Select(definition => GetNamedMember(definition.OriginalDefinition)))
      {
         if (!IsMethodPropertyOrEvent(definition) || IsAmong(definition, searched))
            continue;

         // IsSameSymbol matches only symbols with one documentation ID, so each is compared within its ID's group.
         var id = definition.GetDocumentationCommentId() ?? "";
         if (!byId.TryGetValue(id, out var sameId))
            byId[id] = sameId = [];

         if (!IsAmong(definition, sameId))
         {
            sameId.Add(definition);
            outside.Add(definition);
         }
      }

      // A link through metadata passes a member from metadata, which the cascade lists among its definitions.
      if (outside.All(IsInSource))
         return [];

      var baseMembers = new BaseMemberCache();
      var linked = new List<ISymbol>(searched);
      for (var index = 0; index < linked.Count; index++)
      {
         var member = linked[index];
         var continuesDown = index < searched.Count || IsInSource(member);
         var memberBases = await GetBaseMembersAsync(member, baseMembers, solution, cancellationToken);
         foreach (var candidate in outside.ToList())
         {
            if (IsAmong(candidate, memberBases) || (continuesDown && await IsBelowAsync(candidate, member)))
            {
               linked.Add(candidate);
               outside.Remove(candidate);
            }
         }
      }

      var throughMetadata = outside.Where(member => !IsInSource(member)).ToList();
      var undecided = outside.Where(IsInSource).ToList();
      for (var grew = true; grew;)
      {
         grew = false;
         foreach (var candidate in undecided.ToList())
         {
            if (await IsAboveThroughMetadataAsync(candidate) || await IsBelowThroughMetadataAsync(candidate))
            {
               throughMetadata.Add(candidate);
               undecided.Remove(candidate);
               grew = true;
            }
         }
      }

      return throughMetadata;

      // The override chain decides most candidates without a search of the solution.
      async Task<bool> IsAboveThroughMetadataAsync(ISymbol candidate)
      {
         for (var current = GetOverriddenMember(candidate); current is not null; current = GetOverriddenMember(current))
         {
            if (!IsInSource(current) || IsAmong(current, throughMetadata))
               return true;
         }

         return (await GetBaseMembersAsync(candidate, baseMembers, solution, cancellationToken))
            .Any(baseMember => !IsInSource(baseMember) || IsAmong(baseMember, throughMetadata));
      }

      async Task<bool> IsBelowThroughMetadataAsync(ISymbol candidate)
      {
         foreach (var member in throughMetadata.ToList())
         {
            if (await IsBelowAsync(member, candidate))
               return true;
         }

         return false;
      }

      // Returns whether candidate overrides or implements member, transitively.
      async Task<bool> IsBelowAsync(ISymbol candidate, ISymbol member)
      {
         if (member.ContainingType is not { TypeKind: TypeKind.Interface })
            return CanBeOverridden(member) && OverridesMember(candidate, member);

         return IsAmong(member, await GetBaseMembersAsync(candidate, baseMembers, solution, cancellationToken));
      }

      static bool CanBeOverridden(ISymbol member) =>
         member.ContainingType is { IsSealed: false }
         && member is { IsVirtual: true } or { IsAbstract: true } or { IsOverride: true, IsSealed: false };

      static bool IsMethodPropertyOrEvent(ISymbol member) => member is IMethodSymbol or IPropertySymbol or IEventSymbol;
   }

   /// <summary>
   /// Returns whether the symbol is a method, property or event that find-references can cascade from to the members
   /// that hide another member, see <see cref="FindHidingOnlyMembersAsync"/>.
   /// </summary>
   private static bool CanBeHidden(ISymbol symbol) =>
      symbol is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation } or IPropertySymbol or IEventSymbol;

   private static bool IsAmong(ISymbol symbol, IEnumerable<ISymbol> symbols) => symbols.Any(known => IsSameSymbol(known, symbol));

   private static bool IsInSource(ISymbol symbol) => symbol.Locations.Any(location => location.IsInSource);

   /// <summary>
   /// Returns the property or event of an accessor or a backing field, or the symbol itself for any other symbol.
   /// </summary>
   private static ISymbol GetNamedMember(ISymbol symbol) => symbol switch
   {
      IMethodSymbol
      {
         MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove or MethodKind.EventRaise,
         AssociatedSymbol: { } owner,
      } => owner,
      IFieldSymbol { AssociatedSymbol: (IPropertySymbol or IEventSymbol) and var associated } => associated,
      _ => symbol,
   };

   private static bool DerivesFrom(INamedTypeSymbol type, INamedTypeSymbol baseType)
   {
      for (var current = type.BaseType; current is not null; current = current.BaseType)
      {
         if (IsSameSymbol(current, baseType))
            return true;
      }

      return false;
   }

   /// <summary>
   /// Returns whether <paramref name="member"/> overrides <paramref name="baseMember"/>, directly or through the members
   /// it overrides in turn, see <see cref="IsSameSymbol"/>.
   /// </summary>
   private static bool OverridesMember(ISymbol member, ISymbol baseMember)
   {
      for (var current = GetOverriddenMember(member); current is not null; current = GetOverriddenMember(current))
      {
         if (IsSameSymbol(current, baseMember))
            return true;
      }

      return false;
   }

   /// <summary>
   /// Decides by declarations alone whether a call that binds to a member of the searched member's hierarchy counts as a
   /// call of the searched member.
   /// </summary>
   /// <param name="symbol">The searched member.</param>
   /// <param name="solution">The solution to search.</param>
   /// <param name="baseMembers">The cache of <see cref="GetBaseMembersAsync"/>.</param>
   /// <remarks>
   /// A call through <c>base</c> runs exactly the member it names, see <see cref="IsThroughBaseAsync"/>. So it counts
   /// only when it binds to the searched member. A call of a member that only hides the searched member, or that the
   /// searched member only hides, counts for neither. A call that binds to a static member always counts.
   /// </remarks>
   private sealed class CallRules(ISymbol symbol, Solution solution, BaseMemberCache baseMembers)
   {
      private readonly Dictionary<ISymbol, bool> _hidingOnly = new(SymbolEqualityComparer.Default);

      /// <summary>
      /// The member that the calls are compared with: the member of <see cref="GetMemberTarget"/>, or the property of a
      /// set accessor, as find-references cascades from the accessor to the property.
      /// </summary>
      private readonly ISymbol _target = GetAccessorOwner(GetMemberTarget(symbol.OriginalDefinition));

      /// <summary>
      /// Returns whether the call at <paramref name="location"/>, which binds to <paramref name="called"/>, counts as a
      /// call of the searched member.
      /// </summary>
      /// <remarks>
      /// The rules compare definitions, as an inserted call can bind to a constructed generic method, see
      /// FindCallers_GenericInterpolatedStringHandlers_ListEachSiteUnderTheMembersThatItsHandlerTypeRuns.
      /// </remarks>
      public async Task<bool> CountsAsync(ISymbol called, Location location, CancellationToken cancellationToken)
      {
         if (_target is not (IMethodSymbol or IPropertySymbol or IEventSymbol) || called is not (IMethodSymbol or IPropertySymbol or IEventSymbol))
            return true;

         var member = GetMemberTarget(GetAccessorOwner(called.OriginalDefinition));
         if (IsSameSymbol(member, _target) || member.IsStatic)
            return true;

         return !await IsThroughBaseAsync(location, cancellationToken) && !await IsRelatedOnlyByHidingAsync(member, _target, cancellationToken);
      }

      /// <summary>
      /// Returns whether <paramref name="member"/>, a member that find-references cascades to from the searched member,
      /// relates to <paramref name="target"/> only by hiding.
      /// </summary>
      /// <remarks>
      /// Find-references cascades to the members that hide a member with new, see <see cref="FindHierarchyMembersAsync"/>.
      /// A class member and a member of the same kind and name in a class derived from its class relate only by hiding
      /// when neither overrides the other. A class member that hides a member of a base class relates to an interface
      /// member only when it, a member it overrides or one of its overrides implements the interface member.
      /// </remarks>
      private async Task<bool> IsRelatedOnlyByHidingAsync(ISymbol member, ISymbol target, CancellationToken cancellationToken)
      {
         if (!_hidingOnly.TryGetValue(member, out var hidingOnly))
            _hidingOnly[member] = hidingOnly = await FindWhetherRelatedOnlyByHidingAsync(member, target, cancellationToken);

         return hidingOnly;
      }

      private async Task<bool> FindWhetherRelatedOnlyByHidingAsync(ISymbol member, ISymbol target, CancellationToken cancellationToken)
      {
         if (member.ContainingType is not { TypeKind: TypeKind.Class } memberType
            || member.Kind != target.Kind
            || IsSameSymbol(member, target)
            || OverridesMember(member, target)
            || OverridesMember(target, member))
            return false;

         if (target.ContainingType is { TypeKind: TypeKind.Class } targetType)
            return member.Name == target.Name && (DerivesFrom(memberType, targetType) || DerivesFrom(targetType, memberType));

         if (target.ContainingType is not { TypeKind: TypeKind.Interface } || !HidesBaseMember(member, memberType))
            return false;

         var overrides = (await FindOverridesAsync(member, solution, cancellationToken)).Where(found => OverridesMember(found, member));
         var related = new List<ISymbol>();
         for (ISymbol? current = member; current is not null; current = GetOverriddenMember(current))
            related.Add(current);

         foreach (var candidate in related.Concat(overrides))
         {
            if ((await GetBaseMembersAsync(candidate, baseMembers, solution, cancellationToken)).Any(baseMember => IsSameSymbol(baseMember, target)))
               return false;
         }

         return true;

         static bool HidesBaseMember(ISymbol member, INamedTypeSymbol memberType)
         {
            for (var current = memberType.BaseType; current is not null; current = current.BaseType)
            {
               if (current.GetMembers(member.Name).Any(hidden => hidden.Kind == member.Kind && !OverridesMember(member, hidden)))
                  return true;
            }

            return false;
         }
      }
   }

   /// <summary>
   /// Returns the member that a use of <paramref name="member"/> compares as: the property of a get accessor, or the
   /// symbol of <see cref="GetCallTarget"/>.
   /// </summary>
   private static ISymbol GetMemberTarget(ISymbol member) =>
      member is IMethodSymbol { MethodKind: MethodKind.PropertyGet, AssociatedSymbol: IPropertySymbol property } ? property : GetCallTarget(member);

   private static ISymbol? GetOverriddenMember(ISymbol member) => member switch
   {
      IMethodSymbol method => method.OverriddenMethod,
      IPropertySymbol property => property.OverriddenProperty,
      IEventSymbol @event => @event.OverriddenEvent,
      _ => null,
   };

   private static ISymbol GetAccessorOwner(ISymbol member) =>
      member is IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet, AssociatedSymbol: IPropertySymbol property }
         ? property
         : member;

   /// <summary>
   /// Returns whether the member access or element access at <paramref name="location"/> is made through <c>base</c>,
   /// which binds it to exactly the member it names.
   /// </summary>
   private static async Task<bool> IsThroughBaseAsync(Location location, CancellationToken cancellationToken)
   {
      if (location.SourceTree is not { } tree)
         return false;

      var start = location.SourceSpan.Start;
      var token = (await tree.GetRootAsync(cancellationToken)).FindToken(start);
      for (var node = token.Parent; node is not null; node = node.Parent)
      {
         switch (node)
         {
            case MemberAccessExpressionSyntax access:
               return access.Expression is BaseExpressionSyntax && access.Name.Span.Contains(start);
            case ElementAccessExpressionSyntax access:
               return access.Expression is BaseExpressionSyntax && access.ArgumentList.SpanStart == start;
            case StatementSyntax or MemberDeclarationSyntax:
               return false;
         }
      }

      return false;
   }

   /// <summary>
   /// Returns the definition that a call to <paramref name="called"/> refers to, or null when it refers to none of them.
   /// </summary>
   /// <remarks>
   /// A use of a property refers to its get accessor when the definitions hold only the accessor.
   /// </remarks>
   private static ISymbol? FindCalledDefinition(IReadOnlyList<ISymbol> definitions, ISymbol called)
   {
      var target = GetCallTarget(called);
      return definitions.FirstOrDefault(definition => definition.Kind == target.Kind && IsSameSymbol(GetCallTarget(definition), target))
         ?? (called is IPropertySymbol { GetMethod: { } getter }
            ? definitions.FirstOrDefault(definition => IsSameSymbol(definition, getter))
            : null);
   }

   /// <summary>
   /// Returns the symbol that an implicit call compares as: the implementation of a method, see
   /// <see cref="GetImplementation"/>, or the symbol itself.
   /// </summary>
   private static ISymbol GetCallTarget(ISymbol symbol) => symbol is IMethodSymbol method ? GetImplementation(method) : symbol;

   /// <summary>
   /// A call that the compiler inserts, with the document and the semantic model that hold it, see
   /// <see cref="ImplicitCallSite"/>.
   /// </summary>
   private sealed record ImplicitCall(
      Document Document, SemanticModel Model, Location Location, ISymbol Member, IMethodSymbol? InterfaceMember, ITypeSymbol? Receiver, bool IsRun);

   /// <summary>
   /// Returns the calls of the given shapes that the compiler inserts, in the projects whose code can refer to
   /// <paramref name="definitions"/>. Each document is read once.
   /// </summary>
   private static async Task<List<ImplicitCall>> FindImplicitCallsAsync(
      Solution solution, IEnumerable<ISymbol> definitions, ImplicitCallShapes shapes, CancellationToken cancellationToken)
   {
      var scope = GetSearchScope(solution, definitions, cancellationToken);
      var calls = new List<ImplicitCall>();
      foreach (var project in solution.Projects.Where(project => project.SupportsCompilation && (scope is null || scope.Contains(project.Id))))
      {
         IEnumerable<Document> documents = [.. project.Documents, .. await project.GetSourceGeneratedDocumentsAsync(cancellationToken)];
         foreach (var document in documents)
         {
            if (await document.GetSyntaxRootAsync(cancellationToken) is not { } root)
               continue;

            var candidates = ImplicitCalls.FindCandidates(root, shapes);
            if ((candidates.Count == 0 && !ImplicitCalls.NeedsOperations(shapes))
               || await document.GetSemanticModelAsync(cancellationToken) is not { } model)
               continue;

            foreach (var site in ImplicitCalls.Find(model, root, candidates, shapes, cancellationToken))
               calls.Add(new ImplicitCall(document, model, site.Location, site.Member, site.InterfaceMember, site.Receiver, site.IsRun));
         }
      }

      return calls;
   }

   /// <summary>
   /// Returns the static method behind a reduced extension method or an extension block member, or the method itself,
   /// so that each form of one method compares as the same symbol.
   /// </summary>
   private static IMethodSymbol GetImplementation(IMethodSymbol method) =>
      method.ReducedFrom ?? method.AssociatedExtensionImplementation ?? method;

   /// <summary>
   /// Returns the symbols to search for <paramref name="symbol"/>: the symbol, and the extension block member that the
   /// compiler implements with it when it is such an implementation method.
   /// </summary>
   /// <remarks>
   /// Find-references on the implementation method of a generic extension block does not cascade to the block member,
   /// so it misses the deconstructions and the awaits that call the member.
   /// </remarks>
   private static IReadOnlyList<ISymbol> WithExtensionBlockMember(ISymbol symbol)
   {
      if (symbol is not IMethodSymbol { IsStatic: true, ContainingType: { IsStatic: true } holder } method)
         return [symbol];

      var member = holder.GetTypeMembers()
         .Where(type => type.IsExtension)
         .SelectMany(block => block.GetMembers())
         .OfType<IMethodSymbol>()
         .FirstOrDefault(candidate => candidate.AssociatedExtensionImplementation is { } implementation
            && SymbolEqualityComparer.Default.Equals(implementation.OriginalDefinition, method.OriginalDefinition));
      return member is null ? [symbol] : [symbol, member];
   }

   private static List<SourceReference> DistinctReferences(List<SourceReference> references)
   {
      var definitionsBySite = new Dictionary<Location, List<ISymbol>>(SiteComparer.Instance);
      var distinct = new List<SourceReference>();
      foreach (var reference in references)
      {
         if (!definitionsBySite.TryGetValue(reference.Location, out var definitions))
            definitionsBySite[reference.Location] = definitions = [];
         else if (definitions.Any(definition => IsLinkedCopy(definition, reference.Definition)))
            continue;

         definitions.Add(reference.Definition);
         distinct.Add(reference);
      }

      return distinct;
   }

   /// <summary>
   /// Returns whether two symbols are one declaration: the same symbol, or copies of it in projects that compile its file.
   /// </summary>
   /// <remarks>
   /// A local or a parameter has no documentation ID, so its copies match by name and declaration.
   /// </remarks>
   private static bool IsLinkedCopy(ISymbol first, ISymbol second) =>
      IsSameSymbol(first, second)
      || (first.Kind == second.Kind && first.Name == second.Name && HaveSameDeclaration(first, second));

   /// <summary>
   /// Returns the methods, properties, fields and events whose code refers to <paramref name="symbol"/>, with the
   /// references inside each.
   /// </summary>
   /// <remarks>
   /// The search follows the inheritance hierarchy one way from <paramref name="symbol"/>, to the members it overrides
   /// or implements and to the members that override or implement it, and also to the members that share an override or
   /// implementation with it, see <see cref="FindSharedMembersAsync"/>. A use of one of those members counts as
   /// <see cref="CallRules"/> says, and carries that member as <see cref="CallSite.Through"/>, see
   /// <see cref="GetDirectForms"/>. A use that the compiler inserts counts as a written call to the member it binds to,
   /// see <see cref="FindInsertedCallsInHierarchyAsync"/>. So does the Dispose call of a using, which find-references
   /// can report under another member, see <see cref="IsAtUsingAsync"/>. An inserted Dispose or DisposeAsync call that
   /// binds to a class's implementation also counts for a re-implementation of the interface member, see
   /// <see cref="Reimplementations"/>. A foreach that the compiler runs by index counts as no call of the enumerator
   /// members it binds to, see <see cref="ImplicitCalls.LoopsByIndex"/>.
   /// Code that names a type counts only as <see cref="CountsAsCallAsync"/> says. A delegate's constructor also has the
   /// creations with a target-typed new, see <see cref="FindTargetTypedDelegateCreationsAsync"/>, and a class's
   /// constructor the base calls of derived classes, see <see cref="FindBaseConstructorCallsAsync"/>.
   /// For an accessor, a reference counts only when it gets or sets the value with that accessor, or adds or removes a
   /// handler with it.
   /// A use in a file that several projects compile is listed once, under the calling symbol of the first project
   /// that reports it. A use in an initializer or in top-level statements counts under the member that declares it,
   /// see <see cref="GetDeclaredMember"/>.
   /// </remarks>
   public static async Task<IReadOnlyList<SymbolCallers>> FindCallersAsync(
      ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      // SymbolFinder.FindCallersAsync lists no use of an event accessor, see RoslynCallerParityTests. So the search runs
      // on the event and keeps the uses that run the accessor.
      var eventAccessor = GetEventAccessor(symbol);
      var searchedMember = eventAccessor?.AssociatedSymbol ?? symbol;

      var callerInfos = new List<SymbolCallerInfo>();
      foreach (var searched in WithExtensionBlockMember(searchedMember))
         callerInfos.AddRange(await SymbolFinder.FindCallersAsync(searched, solution, cancellationToken));

      var baseMembers = new BaseMemberCache();
      var target = GetMemberTarget(searchedMember.OriginalDefinition);
      var shared = CanBeOverridden(target)
         ? await FindSharedMembersAsync(target, await FindHierarchyMembersAsync(target, solution, cancellationToken), baseMembers, solution, cancellationToken)
         : [];
      foreach (var member in shared)
      {
         // SymbolFinder also reports the calls of the shared member's overrides and implementations, which run no member
         // of the searched member's hierarchy unless they are shared members too, searched on their own.
         if (GetSharedSearchForm(searchedMember, member) is { } form)
            callerInfos.AddRange((await SymbolFinder.FindCallersAsync(form, solution, cancellationToken)).Where(callerInfo => IsSameMember(callerInfo.CalledSymbol, member)));
      }

      var rules = new CallRules(searchedMember, solution, baseMembers);
      var directForms = GetDirectForms(symbol);
      var callers = new CallerList();
      var sites = new HashSet<Location>(SiteComparer.Instance);
      var models = new Dictionary<SyntaxTree, SemanticModel>();
      foreach (var callerInfo in callerInfos)
      {
         var isIndexer = GetIndexer(callerInfo.CalledSymbol) is not null;
         var through = callerInfo.CalledSymbol is ITypeSymbol ? null : GetThrough(symbol, directForms, callerInfo.CalledSymbol);
         var calls = new List<CallSite>();
         foreach (var location in callerInfo.Locations)
         {
            // A site makes several calls, so one that the rules drop leaves the site to the others.
            if (!location.IsInSource
               || sites.Contains(location)
               || await IsAtUsingAsync(location, cancellationToken)
               || !await CountsAsCallAsync(symbol, callerInfo.CalledSymbol, location, cancellationToken)
               || (isIndexer && await IsAtBindingAsync(location, cancellationToken))
               || (eventAccessor is not null && !await RunsEventAccessorAsync(solution, callerInfo.CallingSymbol, location, eventAccessor, models, cancellationToken))
               || await IsAtLoopByIndexAsync(solution, callerInfo.CallingSymbol, callerInfo.CalledSymbol, location, models, cancellationToken)
               || !await rules.CountsAsync(callerInfo.CalledSymbol, location, cancellationToken))
               continue;

            sites.Add(location);
            calls.Add(new CallSite(location, through));
         }

         if (calls.Count > 0)
            callers.Add(callerInfo.CallingSymbol, calls);
      }

      if (GetIndexer(symbol.OriginalDefinition) is { } indexer)
      {
         var indexerBases = await GetBaseMembersAsync(indexer, baseMembers, solution, cancellationToken);
         List<IPropertySymbol> sharedIndexers = [.. shared.Select(GetIndexer).OfType<IPropertySymbol>()];
         foreach (var binding in await FindIndexerBindingsAsync(solution, [indexer, .. indexerBases, .. sharedIndexers], cancellationToken))
         {
            var bound = await FindCalledMemberAsync(binding.Indexers, indexer, baseMembers, solution, cancellationToken)
               ?? binding.Indexers.FirstOrDefault(candidate => IsAmong(candidate, sharedIndexers));
            if (bound is null
               || (symbol is IMethodSymbol accessor && !UsesAccessor(binding.Syntax, bound, accessor))
               || !await rules.CountsAsync(bound, binding.Location, cancellationToken)
               || !sites.Add(binding.Location))
               continue;

            if (GetCallingSymbol(binding.Model, binding.Syntax.SpanStart, cancellationToken) is { } callingSymbol)
               callers.Add(callingSymbol, [new CallSite(binding.Location, GetThrough(symbol, directForms, bound))]);
         }
      }

      // Each of these calls binds to the searched constructor.
      var constructorCalls = (await FindBaseConstructorCallsAsync(symbol, solution, cancellationToken))
         .Select(call => (call.Document, call.Model, call.Location))
         .Concat(await FindTargetTypedDelegateCreationsAsync(symbol, solution, cancellationToken));
      foreach (var (_, model, location) in constructorCalls)
      {
         if (sites.Add(location) && GetCallingSymbol(model, location.SourceSpan.Start, cancellationToken) is { } callingSymbol)
            callers.Add(callingSymbol, [new CallSite(location, Through: null)]);
      }

      foreach (var (call, called, bound) in await FindInsertedCallsInHierarchyAsync(symbol, shared, baseMembers, solution, cancellationToken))
      {
         // A site makes several calls, so one that the rules drop leaves the site to the others.
         if (sites.Contains(call.Location) || !await rules.CountsAsync(called, call.Location, cancellationToken))
            continue;

         sites.Add(call.Location);
         if (GetCallingSymbol(call.Model, call.Location.SourceSpan.Start, cancellationToken) is { } callingSymbol)
            callers.Add(callingSymbol, [new CallSite(call.Location, GetThrough(symbol, directForms, bound))]);
      }

      return callers.ToSourceOrderedList();
   }

   /// <summary>
   /// Returns the calls that the compiler inserts and that find-callers on <paramref name="symbol"/> follows, each with
   /// the member that the rules of <see cref="CallRules"/> compare and the member that the call goes through, as
   /// <see cref="GetMemberTarget"/> gives it.
   /// </summary>
   /// <param name="symbol">The searched member.</param>
   /// <param name="shared">The members of <see cref="FindSharedMembersAsync"/> for the searched member.</param>
   /// <param name="baseMembers">The cache of <see cref="GetBaseMembersAsync"/>.</param>
   /// <param name="solution">The solution to search.</param>
   /// <param name="cancellationToken">The token to cancel the search.</param>
   /// <remarks>
   /// The calls are those that bind to the members find-callers follows for a written call: the symbol, the members it
   /// overrides or implements, the members that override or implement it, see <see cref="FindCalledMemberAsync"/>, and
   /// the members of <paramref name="shared"/>. A Dispose or DisposeAsync call that binds to a type's implementation
   /// also counts through the interface member when the symbol re-implements that member or overrides a member that
   /// does, see <see cref="Reimplementations"/>. The scan covers the shapes of the symbol, of each member it overrides or
   /// implements and of the shared members, as the shapes follow the names that the compiler looks members up by, and
   /// the members below the symbol share those names, see <see cref="GetInsertedCallShapesAsync"/>.
   /// </remarks>
   private static async Task<List<(ImplicitCall Call, ISymbol Called, ISymbol Bound)>> FindInsertedCallsInHierarchyAsync(
      ISymbol symbol, List<ISymbol> shared, BaseMemberCache baseMembers, Solution solution, CancellationToken cancellationToken)
   {
      var target = GetMemberTarget(symbol.OriginalDefinition);
      List<ISymbol> members = [target, .. await GetBaseMembersAsync(target, baseMembers, solution, cancellationToken), .. shared];
      var shapes = await GetInsertedCallShapesAsync(members, solution, cancellationToken);
      if (shapes == ImplicitCallShapes.None)
         return [];

      var reimplementations = new Reimplementations(solution);
      var calls = new List<(ImplicitCall Call, ISymbol Called, ISymbol Bound)>();
      foreach (var call in (await FindImplicitCallsAsync(solution, members, shapes, cancellationToken)).Where(call => call.IsRun))
      {
         var called = GetMemberTarget(call.Member);
         if (await FindCalledMemberAsync([called], target, baseMembers, solution, cancellationToken) is { } bound)
            calls.Add((call, call.Member, bound));
         else if (shared.FirstOrDefault(member => IsSameSymbol(member, called)) is { } sharedMember)
            calls.Add((call, call.Member, sharedMember));
         else if (call.InterfaceMember is { } interfaceMember
            && MapsFrom(target, interfaceMember)
            && IsAmong(target, await reimplementations.FindAsync(interfaceMember, call.Receiver, cancellationToken)))
            calls.Add((call, interfaceMember, interfaceMember));
      }

      return calls;

      // A member that a type maps an interface member to has its name or implements it explicitly.
      static bool MapsFrom(ISymbol member, IMethodSymbol interfaceMember) =>
         member is IMethodSymbol method
         && (method.Name == interfaceMember.Name || method.ExplicitInterfaceImplementations.Any(implemented => IsSameSymbol(implemented, interfaceMember)));
   }

   /// <summary>
   /// Returns the symbol to search for the calls of <paramref name="shared"/>, a member of
   /// <see cref="FindSharedMembersAsync"/>: its get accessor in a search for a get accessor, or the member itself.
   /// </summary>
   /// <returns>The symbol, or null when the shared property has no get accessor.</returns>
   private static ISymbol? GetSharedSearchForm(ISymbol searchedMember, ISymbol shared) =>
      searchedMember is IMethodSymbol { MethodKind: MethodKind.PropertyGet } && shared is IPropertySymbol property ? property.GetMethod : shared;

   /// <summary>
   /// Returns whether a call that binds to <paramref name="called"/> binds to <paramref name="member"/>, with an accessor
   /// matching its property, as <see cref="CallRules"/> compares members.
   /// </summary>
   private static bool IsSameMember(ISymbol called, ISymbol member) =>
      IsSameSymbol(GetMemberTarget(GetAccessorOwner(called.OriginalDefinition)), GetMemberTarget(GetAccessorOwner(member.OriginalDefinition)));

   /// <summary>
   /// Returns the forms of <paramref name="symbol"/> that a direct call of it binds to: the symbol, the extension block
   /// member that it implements, the static method behind an extension method, and the property or event of an
   /// accessor. See <see cref="GetThrough"/>.
   /// </summary>
   private static List<ISymbol> GetDirectForms(ISymbol symbol) =>
      [.. WithExtensionBlockMember(symbol).SelectMany(form => new[] { form, GetCallTarget(form), GetAssociatedMember(form) })];

   /// <summary>
   /// Returns the member that a call binding to <paramref name="called"/> goes through, or null when it is one of
   /// <paramref name="directForms"/> or a copy of one in another project that compiles its file.
   /// </summary>
   /// <remarks>
   /// When <paramref name="symbol"/> is a property accessor and the call binds to a property, the call goes through that
   /// property's accessor of the same kind, the member that SymbolFinder.FindCallersAsync reports for a written use, see
   /// RoslynCallerParityTests. When <paramref name="symbol"/> is an event accessor and the call binds to an event, the
   /// call goes through that event's accessor of the same kind.
   /// </remarks>
   private static ISymbol? GetThrough(ISymbol symbol, List<ISymbol> directForms, ISymbol called)
   {
      ISymbol[] calledForms = [called, GetCallTarget(called), GetAssociatedMember(called)];
      if (calledForms.Any(calledForm => directForms.Any(form => IsSameSymbol(form, calledForm))))
         return null;

      return (symbol, called.OriginalDefinition) switch
      {
         (IMethodSymbol { MethodKind: MethodKind.PropertyGet }, IPropertySymbol { GetMethod: { } getter }) => getter,
         (IMethodSymbol { MethodKind: MethodKind.PropertySet }, IPropertySymbol { SetMethod: { } setter }) => setter,
         (IMethodSymbol { MethodKind: MethodKind.EventAdd }, IEventSymbol { AddMethod: { } adder }) => adder,
         (IMethodSymbol { MethodKind: MethodKind.EventRemove }, IEventSymbol { RemoveMethod: { } remover }) => remover,
         (_, var definition) => definition,
      };
   }

   /// <summary>
   /// Returns the searched add or remove accessor of an event, or null for any other symbol.
   /// </summary>
   private static IMethodSymbol? GetEventAccessor(ISymbol symbol) =>
      symbol is IMethodSymbol { MethodKind: MethodKind.EventAdd or MethodKind.EventRemove, AssociatedSymbol: IEventSymbol } accessor ? accessor : null;

   /// <summary>
   /// Returns whether the event use at <paramref name="location"/>, in the member <paramref name="callingSymbol"/>, runs
   /// an accessor of the kind of <paramref name="accessor"/>, see <see cref="RunsEventAccessor"/>.
   /// </summary>
   /// <param name="solution">The solution that holds the use.</param>
   /// <param name="callingSymbol">The member that holds the use, whose project compiles it.</param>
   /// <param name="location">The name of the event at the use, where find-references reports it.</param>
   /// <param name="accessor">The searched add or remove accessor.</param>
   /// <param name="models">The semantic models of the trees checked so far, one for each tree.</param>
   /// <param name="cancellationToken">The token to cancel the check.</param>
   private static async Task<bool> RunsEventAccessorAsync(
      Solution solution,
      ISymbol callingSymbol,
      Location location,
      IMethodSymbol accessor,
      Dictionary<SyntaxTree, SemanticModel> models,
      CancellationToken cancellationToken) =>
      location.SourceTree is { } tree
      && await GetModelAsync(solution, callingSymbol, tree, models, cancellationToken) is { } model
      && RunsEventAccessor(model, await tree.GetRootAsync(cancellationToken), location, accessor, cancellationToken);

   /// <summary>
   /// Returns whether <paramref name="location"/> is the foreach keyword of a loop that binds to
   /// <paramref name="referenced"/> but makes no call of it, see <see cref="IsUnrunEnumeratorMember"/>.
   /// </summary>
   internal static async Task<bool> IsAtLoopByIndexAsync(
      Document document, Location location, ISymbol referenced, CancellationToken cancellationToken) =>
      await FindForEachAtAsync(location, cancellationToken) is { } forEach
      && await document.GetSemanticModelAsync(cancellationToken) is { } model
      && model.SyntaxTree == forEach.SyntaxTree
      && IsUnrunEnumeratorMember(model, forEach, referenced);

   /// <summary>
   /// Returns whether <paramref name="location"/> is the foreach keyword of a loop that binds to
   /// <paramref name="called"/> but makes no call of it, see <see cref="IsUnrunEnumeratorMember"/>.
   /// </summary>
   private static async Task<bool> IsAtLoopByIndexAsync(
      Solution solution,
      ISymbol callingSymbol,
      ISymbol called,
      Location location,
      Dictionary<SyntaxTree, SemanticModel> models,
      CancellationToken cancellationToken) =>
      await FindForEachAtAsync(location, cancellationToken) is { } forEach
      && await GetModelAsync(solution, callingSymbol, forEach.SyntaxTree, models, cancellationToken) is { } model
      && IsUnrunEnumeratorMember(model, forEach, called);

   /// <summary>
   /// Returns the foreach statement whose foreach keyword <paramref name="location"/> is, or null.
   /// </summary>
   private static async Task<CommonForEachStatementSyntax?> FindForEachAtAsync(Location location, CancellationToken cancellationToken)
   {
      if (location.SourceTree is not { } tree)
         return null;

      var token = (await tree.GetRootAsync(cancellationToken)).FindToken(location.SourceSpan.Start);
      return token.IsKind(SyntaxKind.ForEachKeyword) && token.Span == location.SourceSpan ? token.Parent as CommonForEachStatementSyntax : null;
   }

   /// <summary>
   /// Returns whether <paramref name="forEach"/> binds to <paramref name="referenced"/> but makes no call of it, see
   /// <see cref="ImplicitCalls.GetUnrunEnumeratorMembers"/>.
   /// </summary>
   /// <remarks>
   /// An accessor counts as its property. SymbolFinder can report a loop in a file that several projects compile under
   /// the member of another project's target framework, so <see cref="IsSameSymbol"/> compares the members.
   /// </remarks>
   private static bool IsUnrunEnumeratorMember(SemanticModel model, CommonForEachStatementSyntax forEach, ISymbol referenced) =>
      ImplicitCalls.GetUnrunEnumeratorMembers(model, forEach).Any(member => IsSameSymbol(member, GetAccessorOwner(referenced)));

   /// <summary>
   /// Returns the semantic model of <paramref name="tree"/> in the compilation of <paramref name="callingSymbol"/>, from
   /// <paramref name="models"/> or added to it.
   /// </summary>
   /// <returns>The model, or null when that compilation does not hold the tree.</returns>
   private static async Task<SemanticModel?> GetModelAsync(
      Solution solution, ISymbol callingSymbol, SyntaxTree tree, Dictionary<SyntaxTree, SemanticModel> models, CancellationToken cancellationToken)
   {
      if (models.TryGetValue(tree, out var model))
         return model;

      if (solution.GetProject(callingSymbol.ContainingAssembly, cancellationToken) is not { } project
         || await project.GetCompilationAsync(cancellationToken) is not { } compilation
         || !compilation.ContainsSyntaxTree(tree))
         return null;

      // The document's model keeps the method bodies it has bound for the next search.
      return models[tree] = await FindDocumentAsync(project, tree, cancellationToken) is { } document
         && await document.GetSemanticModelAsync(cancellationToken) is { } documentModel
            ? documentModel
            : compilation.GetSemanticModel(tree);
   }

   /// <summary>
   /// Returns whether the event use at <paramref name="location"/> in <paramref name="document"/> runs an accessor of
   /// the kind of <paramref name="accessor"/>, see <see cref="RunsEventAccessor"/>.
   /// </summary>
   private static async Task<bool> RunsEventAccessorAsync(
      Document document, Location location, IMethodSymbol accessor, CancellationToken cancellationToken) =>
      await document.GetSemanticModelAsync(cancellationToken) is { } model
      && RunsEventAccessor(model, await model.SyntaxTree.GetRootAsync(cancellationToken), location, accessor, cancellationToken);

   /// <summary>
   /// Returns whether the event use at <paramref name="location"/> runs an accessor of the kind of
   /// <paramref name="accessor"/>: the add accessor as the target of <c>+=</c>, or the remove accessor as the target of
   /// <c>-=</c>.
   /// </summary>
   /// <param name="model">The semantic model of the tree that holds the use.</param>
   /// <param name="root">The root of that tree.</param>
   /// <param name="location">The name of the event at the use, where find-references reports it.</param>
   /// <param name="accessor">The searched add or remove accessor.</param>
   /// <param name="cancellationToken">The token to cancel the check.</param>
   private static bool RunsEventAccessor(
      SemanticModel model, SyntaxNode root, Location location, IMethodSymbol accessor, CancellationToken cancellationToken)
   {
      var token = root.FindToken(location.SourceSpan.Start);
      var access = token.Parent switch
      {
         { Parent: MemberAccessExpressionSyntax member } name when member.Name == name => member,
         { Parent: MemberBindingExpressionSyntax binding } name when binding.Name == name => binding,
         var name => name,
      };
      if (access is null)
         return false;

      // The event reference of a parenthesized target is the outermost parenthesized expression.
      while (access.Parent is ParenthesizedExpressionSyntax parenthesized)
         access = parenthesized;

      return model.GetOperation(access, cancellationToken) is IEventReferenceOperation { Parent: IEventAssignmentOperation assignment }
         && assignment.EventReference.Syntax == access
         && assignment.Adds == (accessor.MethodKind == MethodKind.EventAdd);
   }

   private static ISymbol GetAssociatedMember(ISymbol member) =>
      member is IMethodSymbol { AssociatedSymbol: (IPropertySymbol or IEventSymbol) and var owner } ? owner : member;

   /// <summary>
   /// Returns the base constructor calls in derived classes that bind to <paramref name="symbol"/> and that
   /// <see cref="SymbolFinder"/> misses: those in primary constructors' base lists, and those that the compiler inserts,
   /// see <see cref="ImplicitCalls.FindImplicitBaseCall"/>.
   /// </summary>
   /// <returns>
   /// Each call with the document and the semantic model that hold it, and whether the compiler inserts it, or an empty
   /// list when the symbol is no constructor of a class. A base list's call sits at the name of its base type.
   /// </returns>
   /// <remarks>
   /// SymbolFinder.FindCallersAsync lists none of these calls. SymbolFinder.FindReferencesAsync misses those that name
   /// the base type through an alias and those without syntax, but reports the call inserted in a written constructor.
   /// Only a class that derives directly from the constructor's type can call it this way. A base list's call that does
   /// not resolve counts for its candidates, as in <see cref="FindIndexerBindingsAsync"/>. The calls of object's
   /// constructor that the compiler inserts are left out, as every class without a written base call makes one.
   /// </remarks>
   private static async Task<List<(Document Document, SemanticModel Model, Location Location, bool IsInserted)>> FindBaseConstructorCallsAsync(
      ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      if (symbol is not IMethodSymbol { MethodKind: MethodKind.Constructor, ContainingType: { TypeKind: TypeKind.Class } type } constructor)
         return [];

      // An inserted call passes no arguments.
      var findsInserted = type.SpecialType != SpecialType.System_Object
         && constructor.Parameters.All(parameter => parameter.IsOptional || parameter.IsParams);
      var calls = new List<(Document Document, SemanticModel Model, Location Location, bool IsInserted)>();
      var typeDeclarations = new Dictionary<ProjectId, (Compilation Compilation, Dictionary<TypeDeclarationSyntax, (Document Document, SemanticModel Model)> Declarations)>();
      foreach (var derived in await SymbolFinder.FindDerivedClassesAsync(type.OriginalDefinition, solution, transitive: false, cancellationToken: cancellationToken))
      {
         if (solution.GetProject(derived.ContainingAssembly, cancellationToken) is not { } project
            || await project.GetCompilationAsync(cancellationToken) is not { } compilation)
            continue;

         var models = new Dictionary<SyntaxTree, (Document Document, SemanticModel Model)?>();
         foreach (var reference in derived.DeclaringSyntaxReferences)
         {
            if (await reference.GetSyntaxAsync(cancellationToken) is not TypeDeclarationSyntax declaration
               || await GetModelAsync(reference.SyntaxTree) is not (var document, var model))
               continue;

            if (declaration.BaseList?.Types.FirstOrDefault() is PrimaryConstructorBaseTypeSyntax baseType)
            {
               var symbolInfo = model.GetSymbolInfo(baseType, cancellationToken);
               if ((symbolInfo.Symbol is { } resolved ? [resolved] : symbolInfo.CandidateSymbols).Any(bound => IsSameSymbol(bound, symbol)))
                  calls.Add((document, model, GetNameLocation(baseType.Type), IsInserted: false));
            }
            else if (findsInserted)
            {
               if (!typeDeclarations.TryGetValue(project.Id, out var pending))
                  typeDeclarations.Add(project.Id, pending = (compilation, []));
               pending.Declarations[declaration] = (document, model);
            }
         }

         if (!findsInserted)
            continue;

         foreach (var written in derived.InstanceConstructors.Where(candidate => !candidate.IsImplicitlyDeclared))
         {
            foreach (var reference in (written.PartialImplementationPart ?? written).DeclaringSyntaxReferences)
            {
               if (await reference.GetSyntaxAsync(cancellationToken) is ConstructorDeclarationSyntax declaration
                  && await GetModelAsync(reference.SyntaxTree) is (var document, var model))
                  AddInserted(document, model, declaration);
            }
         }

         async Task<(Document Document, SemanticModel Model)?> GetModelAsync(SyntaxTree tree)
         {
            if (!models.TryGetValue(tree, out var found))
            {
               models[tree] = found = compilation.ContainsSyntaxTree(tree) && await FindDocumentAsync(project, tree, cancellationToken) is { } document
                  ? (document, compilation.GetSemanticModel(tree))
                  : null;
            }

            return found;
         }
      }

      foreach (var (compilation, declarations) in typeDeclarations.Values)
      {
         foreach (var (declaration, call) in ImplicitCalls.FindImplicitBaseCalls(compilation, declarations.Keys, cancellationToken))
         {
            if (IsSameSymbol(call.Call.TargetMethod, symbol))
               calls.Add((declarations[declaration].Document, declarations[declaration].Model, call.Site.GetLocation(), IsInserted: true));
         }
      }

      // FindDerivedClassesAsync returns the classes in no fixed order.
      return [.. calls
         .OrderBy(call => call.Location.SourceTree?.FilePath, StringComparer.Ordinal)
         .ThenBy(call => call.Location.SourceSpan.Start)];

      void AddInserted(Document document, SemanticModel model, SyntaxNode declaration)
      {
         if (ImplicitCalls.FindImplicitBaseCall(model, declaration, cancellationToken) is { } call && IsSameSymbol(call.Call.TargetMethod, symbol))
            calls.Add((document, model, call.Site.GetLocation(), IsInserted: true));
      }
   }

   /// <summary>
   /// Returns the creations with a target-typed new, <c>D d = new(M)</c>, of the delegate whose constructor
   /// <paramref name="symbol"/> is.
   /// </summary>
   /// <returns>
   /// Each creation at its new keyword, with the document and the semantic model that hold it, or an empty list when the
   /// symbol is no constructor of a delegate.
   /// </returns>
   /// <remarks>
   /// SymbolFinder reports none of these creations, as they name neither the constructor nor the delegate type. A
   /// file that several projects compile gives one creation for each project.
   /// </remarks>
   private static async Task<List<(Document Document, SemanticModel Model, Location Location)>> FindTargetTypedDelegateCreationsAsync(
      ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      if (symbol is not IMethodSymbol { MethodKind: MethodKind.Constructor, ContainingType: { TypeKind: TypeKind.Delegate } createdDelegate })
         return [];

      var scope = GetSearchScope(solution, [createdDelegate], cancellationToken);
      var creations = new List<(Document Document, SemanticModel Model, Location Location)>();
      foreach (var project in solution.Projects.Where(project => project.SupportsCompilation && (scope is null || scope.Contains(project.Id))))
      {
         IEnumerable<Document> documents = [.. project.Documents, .. await project.GetSourceGeneratedDocumentsAsync(cancellationToken)];
         foreach (var document in documents)
         {
            if (await document.GetSyntaxRootAsync(cancellationToken) is not { } root)
               continue;

            var candidates = root.DescendantNodes().OfType<ImplicitObjectCreationExpressionSyntax>().ToList();
            if (candidates.Count == 0 || await document.GetSemanticModelAsync(cancellationToken) is not { } model)
               continue;

            foreach (var creation in candidates)
            {
               if (model.GetOperation(creation, cancellationToken) is IDelegateCreationOperation { Type: { } created }
                  && IsSameSymbol(created, createdDelegate))
                  creations.Add((document, model, creation.NewKeyword.GetLocation()));
            }
         }
      }

      return creations;
   }

   private static async Task<Document?> FindDocumentAsync(Project project, SyntaxTree tree, CancellationToken cancellationToken)
   {
      if (project.GetDocument(tree) is { } document)
         return document;

      foreach (var generated in await project.GetSourceGeneratedDocumentsAsync(cancellationToken))
      {
         if (await generated.GetSyntaxTreeAsync(cancellationToken) == tree)
            return generated;
      }

      return null;
   }

   private static Location GetNameLocation(TypeSyntax type) => type switch
   {
      QualifiedNameSyntax name => name.Right.Identifier.GetLocation(),
      AliasQualifiedNameSyntax name => name.Name.Identifier.GetLocation(),
      SimpleNameSyntax name => name.Identifier.GetLocation(),
      _ => type.GetLocation(),
   };

   /// <summary>
   /// Groups references under the member that declares their calling symbol, one entry for each member in the order
   /// the members are first added. See <see cref="GetDeclaredMember"/>.
   /// </summary>
   /// <remarks>
   /// The copies of a member in projects that compile its file share one entry, see <see cref="DeclarationComparer"/>.
   /// </remarks>
   private sealed class CallerList
   {
      private readonly List<SymbolCallers> _callers = [];
      private readonly Dictionary<ISymbol, SymbolCallers> _byMember = new(DeclarationComparer.Instance);
      private SymbolCallers? _topLevelStatements;

      public void Add(ISymbol callingSymbol, IEnumerable<CallSite> sites)
      {
         var member = GetDeclaredMember(callingSymbol);
         var caller = member is null ? _topLevelStatements : _byMember.GetValueOrDefault(member);
         if (caller is null)
         {
            caller = new SymbolCallers(member, []);
            _callers.Add(caller);
            if (member is null)
               _topLevelStatements = caller;
            else
               _byMember[member] = caller;
         }

         caller.Sites.AddRange(sites);
      }

      /// <summary>
      /// Returns the callers, with the references of each sorted by file path and then by position in the file.
      /// </summary>
      public List<SymbolCallers> ToSourceOrderedList()
      {
         foreach (var caller in _callers)
         {
            caller.Sites.Sort((first, second) =>
               string.Compare(first.Location.SourceTree?.FilePath, second.Location.SourceTree?.FilePath, StringComparison.Ordinal) is var byPath and not 0
                  ? byPath
                  : first.Location.SourceSpan.Start.CompareTo(second.Location.SourceSpan.Start));
         }

         return _callers;
      }
   }

   /// <summary>
   /// Compares symbols as declarations in source: the same symbol, or symbols of one kind, name and documentation ID
   /// declared at the same span of one file path.
   /// </summary>
   /// <remarks>
   /// The copies of a declaration in each project that compiles its file match, whatever the projects' assembly names.
   /// The ID keeps apart the members that the compiler declares at their type's location, as a record's two Equals. The
   /// ID alone does not decide, because local functions with one name in one type share an ID, and so do the members
   /// of projects with one assembly name.
   /// </remarks>
   internal sealed class DeclarationComparer : IEqualityComparer<ISymbol>
   {
      public static readonly DeclarationComparer Instance = new();

      public bool Equals(ISymbol? first, ISymbol? second) =>
         ReferenceEquals(first, second)
         || (first is not null
            && second is not null
            && (SymbolEqualityComparer.Default.Equals(first, second)
               || (first.Kind == second.Kind
                  && first.Name == second.Name
                  && first.GetDocumentationCommentId() == second.GetDocumentationCommentId()
                  && HaveSameDeclaration(first, second))));

      // Equal symbols share a documentation ID, and the ID keeps apart the members of one name in many types.
      public int GetHashCode(ISymbol symbol) => HashCode.Combine(symbol.Kind, symbol.Name, symbol.GetDocumentationCommentId());
   }

   /// <summary>
   /// Returns the member that declares the code of <paramref name="symbol"/>, a calling symbol that find-callers reports.
   /// </summary>
   /// <returns>
   /// The property or event of a backing field that the compiler generates, null for the method that the compiler
   /// generates for top-level statements, or the symbol itself.
   /// </returns>
   /// <remarks>
   /// The compiler holds the initializer of an auto-property or a field-like event in its backing field, and
   /// top-level statements in a method of their own. Neither has a declaration in source.
   /// </remarks>
   private static ISymbol? GetDeclaredMember(ISymbol symbol) => symbol switch
   {
      IFieldSymbol { AssociatedSymbol: { } member } => member,
      _ when symbol.IsTopLevelStatementsEntryPoint() => null,
      _ => symbol,
   };

   /// <summary>
   /// Compares source locations as uses: the same span of one file, in any project that compiles the file.
   /// </summary>
   /// <remarks>
   /// Paths compare as in <see cref="HaveSameDeclaration"/>. A location in a document without a path matches only
   /// locations in the same syntax tree.
   /// </remarks>
   internal sealed class SiteComparer : IEqualityComparer<Location>
   {
      public static readonly SiteComparer Instance = new();

      public bool Equals(Location? first, Location? second) =>
         ReferenceEquals(first, second)
         || (first is not null
            && second is not null
            && first.SourceSpan == second.SourceSpan
            && (first.SourceTree == second.SourceTree
               || (first.SourceTree is { FilePath.Length: > 0 } tree
                  && second.SourceTree is { } other
                  && PathUtils.NameSameFile(tree, other))));

      // Paths that name one file can differ in letter case, see PathUtils.NameSameFile.
      public int GetHashCode(Location location) => HashCode.Combine(
         location.SourceSpan,
         location.SourceTree is { FilePath.Length: > 0 } tree
            ? StringComparer.OrdinalIgnoreCase.GetHashCode(tree.FilePath)
            : RuntimeHelpers.GetHashCode(location.SourceTree));
   }

   private sealed record IndexerBinding(
      Document Document, SemanticModel Model, ElementBindingExpressionSyntax Syntax, Location Location, IReadOnlyList<IPropertySymbol> Indexers);

   /// <summary>
   /// Returns each element binding that binds to an indexer, with the indexers it binds to, in the projects whose code
   /// can refer to <paramref name="definitions"/>.
   /// </summary>
   /// <remarks>
   /// A binding that does not resolve lists the candidate indexers, as find-references matches candidates too.
   /// </remarks>
   private static async Task<List<IndexerBinding>> FindIndexerBindingsAsync(
      Solution solution, IEnumerable<ISymbol> definitions, CancellationToken cancellationToken)
   {
      var scope = GetSearchScope(solution, definitions, cancellationToken);
      var bindings = new List<IndexerBinding>();
      foreach (var project in solution.Projects.Where(project => project.SupportsCompilation && (scope is null || scope.Contains(project.Id))))
      {
         IEnumerable<Document> documents = [.. project.Documents, .. await project.GetSourceGeneratedDocumentsAsync(cancellationToken)];
         foreach (var document in documents)
         {
            if (await document.GetSyntaxRootAsync(cancellationToken) is not { } root)
               continue;

            var syntaxes = root.DescendantNodes().OfType<ElementBindingExpressionSyntax>().ToList();
            if (syntaxes.Count == 0 || await document.GetSemanticModelAsync(cancellationToken) is not { } model)
               continue;

            foreach (var syntax in syntaxes)
            {
               var symbolInfo = model.GetSymbolInfo(syntax, cancellationToken);
               var indexers = (symbolInfo.Symbol is { } resolved ? [resolved] : symbolInfo.CandidateSymbols)
                  .OfType<IPropertySymbol>()
                  .Where(property => property.IsIndexer)
                  .ToList();
               if (indexers.Count > 0)
               {
                  // Find-references reports an indexer as an empty span at its opening bracket.
                  var location = root.SyntaxTree.GetLocation(new TextSpan(syntax.SpanStart, 0));
                  bindings.Add(new IndexerBinding(document, model, syntax, location, indexers));
               }
            }
         }
      }

      return bindings;
   }

   /// <summary>
   /// Returns the projects that declare <paramref name="symbols"/> and the projects that depend on them, or null when
   /// a symbol comes from metadata, which every project can refer to.
   /// </summary>
   /// <remarks>
   /// A file compiled into several projects, as for each target framework, declares the symbol in each of them. A
   /// project that compiles against a built copy of a declaring project refers to the copy, not to the symbol.
   /// </remarks>
   private static HashSet<ProjectId>? GetSearchScope(Solution solution, IEnumerable<ISymbol> symbols, CancellationToken cancellationToken)
   {
      var dependencyGraph = solution.GetProjectDependencyGraph();
      var scope = new HashSet<ProjectId>();
      foreach (var symbol in symbols)
      {
         if (symbol.ContainingAssembly is not { } assembly || solution.GetProject(assembly, cancellationToken) is not { } project)
            return null;

         var declaringProjects = symbol.Locations
            .Select(location => location.SourceTree?.FilePath)
            .OfType<string>()
            .Where(filePath => filePath.Length > 0)
            .SelectMany(filePath => solution.GetDocumentIdsWithFilePath(filePath))
            .Select(documentId => documentId.ProjectId)
            .Append(project.Id);
         foreach (var projectId in declaringProjects)
         {
            scope.Add(projectId);
            scope.UnionWith(dependencyGraph.GetProjectsThatTransitivelyDependOnThisProject(projectId));
         }
      }

      return scope;
   }

   /// <summary>
   /// Returns whether <paramref name="location"/> is the using keyword of a using statement or declaration.
   /// </summary>
   /// <remarks>
   /// Find-references reports the Dispose call of a using statement there under the implementation of the type of the
   /// resource's value, so it lists <c>using (IDisposable d = new R())</c> under R's Dispose. It reports no call of an
   /// explicit implementation. So the searches skip these sites and take each using's call from the scan, see
   /// <see cref="ImplicitCallShapes.Using"/>.
   /// </remarks>
   private static async Task<bool> IsAtUsingAsync(Location location, CancellationToken cancellationToken)
   {
      if (location.SourceTree is not { } tree)
         return false;

      var token = (await tree.GetRootAsync(cancellationToken)).FindToken(location.SourceSpan.Start);
      return token.IsKind(SyntaxKind.UsingKeyword)
         && token.Span == location.SourceSpan
         && token.Parent is UsingStatementSyntax or LocalDeclarationStatementSyntax;
   }

   /// <summary>
   /// Returns whether <paramref name="location"/> is the name of a constructor declaration that calls no base
   /// constructor: a static constructor, or the defining declaration of a partial constructor.
   /// </summary>
   /// <remarks>
   /// Find-references reports a base constructor call at both, as it does at an instance constructor without an
   /// initializer, see FindCallersAndFindReferences_BaseConstructorCalledImplicitly_ListEachImplicitBaseConstructorCallOnce.
   /// A partial constructor makes its call in its implementing declaration.
   /// </remarks>
   private static async Task<bool> IsAtConstructorWithoutBaseCallAsync(Location location, CancellationToken cancellationToken)
   {
      if (location.SourceTree is not { } tree)
         return false;

      var token = (await tree.GetRootAsync(cancellationToken)).FindToken(location.SourceSpan.Start);
      return token.Span == location.SourceSpan
         && token.Parent is ConstructorDeclarationSyntax constructor
         && constructor.Identifier == token
         && (constructor.Modifiers.Any(SyntaxKind.StaticKeyword)
            || (constructor.Modifiers.Any(SyntaxKind.PartialKeyword) && constructor is { Body: null, ExpressionBody: null }));
   }

   /// <summary>
   /// Returns whether a reference to <paramref name="referenced"/> at <paramref name="location"/> counts as a call in
   /// a search for <paramref name="searched"/>.
   /// </summary>
   /// <remarks>
   /// A reference to a member always counts here. Code that names a type counts only in a search for a delegate's
   /// constructor, and only as a creation written with new, <c>new D(M)</c>. SymbolFinder cascades from a delegate's
   /// constructor, Invoke, BeginInvoke and EndInvoke to the delegate type, and reports those creations with the code
   /// that only names the type, see FindCallers_SourceDelegateInvoke_ListsOnlyTheInvocations,
   /// FindCallers_DelegateConstructor_ListsEachCreationWrittenWithNewLikeAClassConstructor,
   /// AnalyzeMethod_DelegateConstructor_ListsEachCreationWrittenWithNewLikeAClassConstructor and
   /// AnalyzeMethod_DelegateAsyncInvoke_ListsNoCodeThatNamesTheType.
   /// </remarks>
   internal static async Task<bool> CountsAsCallAsync(
      ISymbol searched, ISymbol referenced, Location location, CancellationToken cancellationToken) =>
      referenced is not ITypeSymbol
      || (searched is IMethodSymbol { MethodKind: MethodKind.Constructor, ContainingType: { TypeKind: TypeKind.Delegate } createdDelegate }
         && IsSameSymbol(referenced.OriginalDefinition, createdDelegate.OriginalDefinition)
         && await IsCreatedTypeNameAsync(location, cancellationToken));

   /// <summary>
   /// Returns whether <paramref name="location"/> is the name of the type that a creation written with new creates.
   /// </summary>
   private static async Task<bool> IsCreatedTypeNameAsync(Location location, CancellationToken cancellationToken)
   {
      if (location.SourceTree is not { } tree)
         return false;

      var token = (await tree.GetRootAsync(cancellationToken)).FindToken(location.SourceSpan.Start);
      if (token.Span != location.SourceSpan || token.Parent is not SimpleNameSyntax name)
         return false;

      TypeSyntax type = name.Parent switch
      {
         QualifiedNameSyntax qualified when qualified.Right == name => qualified,
         AliasQualifiedNameSyntax alias when alias.Name == name => alias,
         _ => name,
      };
      return type.Parent is ObjectCreationExpressionSyntax creation && creation.Type == type;
   }

   /// <summary>
   /// Returns whether <paramref name="location"/> starts a member binding or an element binding, the access after a
   /// <c>?</c>.
   /// </summary>
   private static async Task<bool> IsAtBindingAsync(Location location, CancellationToken cancellationToken)
   {
      if (location.SourceTree is not { } tree)
         return false;

      var token = (await tree.GetRootAsync(cancellationToken)).FindToken(location.SourceSpan.Start);
      return token.Parent is MemberBindingExpressionSyntax
         or BracketedArgumentListSyntax { Parent: ElementBindingExpressionSyntax };
   }

   /// <summary>
   /// Returns whether two symbols are the same declaration, ignoring type arguments.
   /// </summary>
   /// <remarks>
   /// Two compilations can each hold their own instance of one symbol, so the documentation IDs decide, within one
   /// assembly, within one declaration in a file that several projects compile, or between two symbols of the .NET
   /// platform, see <see cref="GetPlatformId"/>. Symbols of other assemblies with one ID stay apart.
   /// </remarks>
   internal static bool IsSameSymbol(ISymbol first, ISymbol second)
   {
      var firstDefinition = first.OriginalDefinition;
      var secondDefinition = second.OriginalDefinition;
      return SymbolEqualityComparer.Default.Equals(firstDefinition, secondDefinition)
         || (GetPlatformId(firstDefinition) is { } platformId && platformId == GetPlatformId(secondDefinition))
         || (firstDefinition.GetDocumentationCommentId() is { } id
            && id == secondDefinition.GetDocumentationCommentId()
            && (firstDefinition.ContainingAssembly?.Identity.Name == secondDefinition.ContainingAssembly?.Identity.Name
               || HaveSameDeclaration(firstDefinition, secondDefinition)));
   }

   /// <summary>
   /// Returns the identity that every target framework's copy of a .NET platform symbol shares: its documentation ID.
   /// </summary>
   /// <returns>The ID of the symbol's original definition, or null when the symbol is not a platform symbol, see
   /// <see cref="IsPlatformSymbol"/>.</returns>
   /// <remarks>
   /// Two reference assemblies can declare one framework symbol, as netstandard and System.Runtime both declare
   /// IDisposable, and a project of each target framework sees the symbol through its own. Both are one symbol at run
   /// time.
   /// </remarks>
   internal static string? GetPlatformId(ISymbol symbol) =>
      symbol.OriginalDefinition is var definition && IsPlatformSymbol(definition) ? definition.GetDocumentationCommentId() : null;

   /// <summary>
   /// The public key tokens that sign the assemblies of the .NET platform: ECMA for mscorlib, Microsoft for the
   /// reference assemblies of .NET, the open-source key for netstandard and packages such as Microsoft.Bcl.AsyncInterfaces,
   /// and System.Private.CoreLib's own.
   /// </summary>
   private static readonly ImmutableHashSet<string> PlatformKeyTokens =
      ["b77a5c561934e089", "b03f5f7f11d50a3a", "cc7b13ffcd2ddd51", "7cec85d7bea7798e"];

   /// <summary>
   /// Returns whether an assembly of the .NET platform declares the symbol from metadata, in a type that code outside the
   /// assembly can name.
   /// </summary>
   /// <remarks>
   /// The platform declares each public type name once, and each other platform assembly that declares the name forwards
   /// it there at run time, as the netstandard facade of .NET forwards IDisposable to System.Runtime. Assemblies of other
   /// publishers can declare different types with one name, as System.Interactive.Async 3 declared IAsyncEnumerator.
   /// </remarks>
   private static bool IsPlatformSymbol(ISymbol definition)
   {
      if (definition.Locations.Any(location => location.IsInSource)
         || definition.ContainingAssembly?.Identity.PublicKeyToken is not { IsDefaultOrEmpty: false } token
         || !PlatformKeyTokens.Contains(Convert.ToHexStringLower(token.AsSpan())))
         return false;

      for (var type = definition as INamedTypeSymbol ?? definition.ContainingType; type is not null; type = type.ContainingType)
      {
         if (type.DeclaredAccessibility != Accessibility.Public)
            return false;
      }

      return true;
   }

   /// <summary>
   /// Returns whether the two symbols are declared at the same span of one file path.
   /// </summary>
   /// <remarks>
   /// Paths compare by <see cref="PathUtils.NameSameFile(SyntaxTree, SyntaxTree)"/>.
   /// </remarks>
   internal static bool HaveSameDeclaration(ISymbol first, ISymbol second) =>
      first.Locations.Any(location =>
         location.SourceTree is { FilePath.Length: > 0 } tree
         && second.Locations.Any(other =>
            other.SourceSpan == location.SourceSpan
            && other.SourceTree is { } otherTree
            && PathUtils.NameSameFile(otherTree, tree)));

   /// <summary>
   /// Returns the indexer that <paramref name="symbol"/> is or that it is an accessor of, or null when it is neither.
   /// </summary>
   private static IPropertySymbol? GetIndexer(ISymbol symbol) => symbol switch
   {
      IPropertySymbol { IsIndexer: true } indexer => indexer,
      IMethodSymbol { AssociatedSymbol: IPropertySymbol { IsIndexer: true } indexer } => indexer,
      _ => null,
   };

   /// <summary>
   /// Returns the first of <paramref name="candidates"/>, the members that a use binds to, that find-callers on
   /// <paramref name="target"/> follows: the target itself, a member it overrides or implements, or a member that
   /// overrides or implements it.
   /// </summary>
   /// <returns>The member, or null when the use refers to none of them.</returns>
   private static async Task<T?> FindCalledMemberAsync<T>(
      IEnumerable<T> candidates,
      ISymbol target,
      BaseMemberCache baseMembers,
      Solution solution,
      CancellationToken cancellationToken)
      where T : class, ISymbol
   {
      var targetBases = await GetBaseMembersAsync(target, baseMembers, solution, cancellationToken);
      foreach (var candidate in candidates)
      {
         if (IsSameSymbol(candidate, target) || targetBases.Any(baseMember => IsSameSymbol(candidate, baseMember)))
            return candidate;

         var candidateBases = await GetBaseMembersAsync(candidate, baseMembers, solution, cancellationToken);
         if (candidateBases.Any(baseMember => IsSameSymbol(baseMember, target)))
            return candidate;
      }

      return null;
   }

   /// <summary>
   /// Returns the members that <paramref name="member"/> overrides or implements, and theirs in turn, with each
   /// result kept in <paramref name="cache"/>.
   /// </summary>
   /// <returns>The members nearest first, each step taking the overridden member before the interface members. It lists
   /// the members that <see cref="IsSameSymbol"/> matches once, as callers compare with that method.</returns>
   private static async Task<List<ISymbol>> GetBaseMembersAsync(
      ISymbol member, BaseMemberCache cache, Solution solution, CancellationToken cancellationToken)
   {
      var key = member.OriginalDefinition;
      if (cache.Bases.TryGetValue(key, out var cached))
         return cached;

      var bases = new List<ISymbol>();
      var pending = new Queue<ISymbol>([key]);
      while (pending.TryDequeue(out var current))
      {
         if (!cache.Direct.TryGetValue(current, out var direct))
         {
            direct = GetOverriddenMember(current) is { } overridden ? [overridden] : [];
            direct.AddRange(await SymbolFinder.FindImplementedInterfaceMembersAsync(current, solution, cancellationToken: cancellationToken));
            cache.Direct[current] = direct;
         }

         foreach (var baseMember in direct.Where(baseMember => !bases.Any(known => IsSameSymbol(known, baseMember))))
         {
            bases.Add(baseMember);
            pending.Enqueue(baseMember);
         }
      }

      cache.Bases[key] = bases;
      return bases;
   }

   /// <summary>
   /// The results of <see cref="GetBaseMembersAsync"/> within one query.
   /// </summary>
   /// <remarks>
   /// Every override of a member walks that member's bases too, so each member's search for the interface members it
   /// implements runs once per query. Roslyn's search for a public member of a class also searches each class derived
   /// from it, so the search for a member of object covers every class, see
   /// https://github.com/dotnet/roslyn/blob/60137637498c2fa681e6ad0cb79417bce5b03300/src/Workspaces/Core/Portable/FindSymbols/SymbolFinder_Hierarchy.cs#L141-L220.
   /// </remarks>
   private sealed class BaseMemberCache
   {
      /// <summary>
      /// The members that each member overrides or implements, and theirs in turn, by original definition.
      /// </summary>
      public Dictionary<ISymbol, List<ISymbol>> Bases { get; } = new(SymbolEqualityComparer.Default);

      /// <summary>
      /// The members that each member overrides or implements directly.
      /// </summary>
      public Dictionary<ISymbol, List<ISymbol>> Direct { get; } = new(SymbolEqualityComparer.Default);
   }

   /// <summary>
   /// Returns whether the element binding gets or sets the value of <paramref name="indexer"/> with an accessor of the
   /// kind of <paramref name="accessor"/>.
   /// </summary>
   /// <remarks>
   /// The binding sets the value as an assignment's target, and gets it unless the assignment is a simple one. An
   /// indexer that returns by reference has only a getter.
   /// </remarks>
   private static bool UsesAccessor(ElementBindingExpressionSyntax binding, IPropertySymbol indexer, IMethodSymbol accessor)
   {
      var isAssigned = binding.Parent is AssignmentExpressionSyntax assignment && assignment.Left == binding && !indexer.ReturnsByRef;
      var isSimplyAssigned = isAssigned && binding.Parent.IsKind(SyntaxKind.SimpleAssignmentExpression);
      return accessor.MethodKind switch
      {
         MethodKind.PropertyGet => !isSimplyAssigned,
         MethodKind.PropertySet => isAssigned,
         _ => throw new InvalidOperationException($"Unexpected accessor kind: {accessor.MethodKind}"),
      };
   }

   /// <summary>
   /// Returns the calling symbol of the code at <paramref name="position"/>, as find-callers reports it, or null when
   /// the position is outside all members.
   /// </summary>
   /// <remarks>
   /// An accessor counts as its property or event, and a lambda as the member that holds it. The modifier of a method or
   /// a local function, such as the async keyword where the builder calls sit, counts as that function. The name of a
   /// constructor counts as the constructor, and the name of a type as its primary or implicitly declared constructor,
   /// where the base call that the compiler inserts sits. The name of a primary constructor's base type counts as that
   /// constructor.
   /// </remarks>
   private static ISymbol? GetCallingSymbol(SemanticModel model, int position, CancellationToken cancellationToken)
   {
      var token = model.SyntaxTree.GetRoot(cancellationToken).FindToken(position);
      SyntaxNode? function = token.Parent switch
      {
         MethodDeclarationSyntax method when method.Modifiers.Contains(token) => method,
         LocalFunctionStatementSyntax local when local.Modifiers.Contains(token) => local,
         ConstructorDeclarationSyntax constructor when constructor.Identifier == token => constructor,
         _ => null,
      };
      if (function is not null)
         return model.GetDeclaredSymbol(function, cancellationToken);

      var declaration = token.Parent switch
      {
         TypeDeclarationSyntax named when named.Identifier == token => named,
         _ => token.Parent?.FirstAncestorOrSelf<PrimaryConstructorBaseTypeSyntax>() is { } baseType && baseType.Type.Span.Contains(token.Span)
            ? baseType.Parent?.Parent as TypeDeclarationSyntax
            : null,
      };
      if (declaration is not null && model.GetDeclaredSymbol(declaration, cancellationToken) is INamedTypeSymbol type)
      {
         return declaration.ParameterList is not null
            ? type.GetPrimaryConstructor(declaration, cancellationToken)
            : type.InstanceConstructors.FirstOrDefault(constructor => constructor is { IsImplicitlyDeclared: true, Parameters: [] });
      }

      for (var current = model.GetEnclosingSymbol(position, cancellationToken); current is not null; current = current.ContainingSymbol)
      {
         switch (current)
         {
            case IFieldSymbol or IPropertySymbol:
               return current;
            case IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove or MethodKind.EventRaise } accessor:
               return accessor.AssociatedSymbol;
            case IMethodSymbol { MethodKind: not MethodKind.AnonymousFunction }:
               return current;
         }
      }

      return null;
   }
}
