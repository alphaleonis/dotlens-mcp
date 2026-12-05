using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using DotLens.Infrastructure;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Operations;
using Bindings = System.Collections.Immutable.ImmutableDictionary<Microsoft.CodeAnalysis.ITypeParameterSymbol, Microsoft.CodeAnalysis.ITypeSymbol>;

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
   /// Each reference that <see cref="SymbolFinder"/> reports counts, except those that <see cref="UseScope.References"/>
   /// leaves out and the Dispose calls of usings, see <see cref="IsAtUsingAsync"/>. A call that the compiler inserts and
   /// that binds to one of the definitions left counts as a written call there, see
   /// <see cref="FindInsertedReferencesAsync"/>, and a site that <see cref="SymbolFinder"/> reports is listed once.
   /// <para>
   /// For an event's add or remove accessor, the references are the uses of the event that run the accessor, see
   /// <see cref="RunsEventAccessor"/>, as <see cref="SymbolFinder"/> reports no use of the accessor itself.
   /// </para>
   /// <para>
   /// A use in a file that several projects compile is listed once for each symbol that it refers to, with the
   /// document and definition of the first project that reports it.
   /// </para>
   /// </remarks>
   public static Task<IReadOnlyList<SourceReference>> FindReferencesAsync(
      ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      var eventAccessor = GetEventAccessor(symbol);
      var filter = new DispatchFilter(eventAccessor?.AssociatedSymbol ?? symbol, solution, DispatchRule.Implicit, UseScope.References);
      return FindReferencesAsync(filter, eventAccessor, solution, cancellationToken);
   }

   /// <summary>
   /// Returns the references in source to <paramref name="symbol"/> and to the symbols that find-references cascades to,
   /// filtered by <see cref="DispatchRule.All"/>.
   /// </summary>
   public static Task<IReadOnlyList<SourceReference>> FindDispatchedReferencesAsync(
      ISymbol symbol, Solution solution, CancellationToken cancellationToken) =>
      FindReferencesAsync(new DispatchFilter(symbol, solution, DispatchRule.All, UseScope.Calls), eventAccessor: null, solution, cancellationToken);

   /// <summary>
   /// Returns the references to the filter's symbol. The filter decides which uses reach the symbol only for
   /// <see cref="UseScope.Calls"/>, and a non-null <paramref name="eventAccessor"/> keeps only the uses that run it.
   /// </summary>
   private static async Task<IReadOnlyList<SourceReference>> FindReferencesAsync(
      DispatchFilter filter, IMethodSymbol? eventAccessor, Solution solution, CancellationToken cancellationToken)
   {
      var referencedSymbols = new List<ReferencedSymbol>();
      foreach (var searched in WithExtensionBlockMember(filter.Symbol))
         referencedSymbols.AddRange(await SymbolFinder.FindReferencesAsync(searched, solution, cancellationToken));

      foreach (var (copy, documents) in await filter.FindTargetBaseCopiesAsync(cancellationToken))
      {
         referencedSymbols.AddRange((await SymbolFinder.FindReferencesAsync(copy, solution, documents, cancellationToken))
            .Where(referenced => IsSameSymbol(referenced.Definition, copy)));
      }

      if (filter.Scope == UseScope.References)
      {
         var cascaded = referencedSymbols.Select(referenced => referenced.Definition).ToList();
         List<ISymbol> unrenamed =
         [
            .. await FindHidingOnlyMembersAsync(filter.Symbol, cascaded, solution, cancellationToken),
            .. await FindLinkedThroughMetadataAsync(filter.Symbol, cascaded, solution, cancellationToken),
         ];
         referencedSymbols.RemoveAll(referenced => IsAmong(GetNamedMember(referenced.Definition), unrenamed));
      }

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
               || (filter.Scope == UseScope.References && await IsAtUsingAsync(location.Location, cancellationToken))
               || (indexer is not null && await IsAtBindingAsync(location.Location, cancellationToken))
               || (eventAccessor is not null && !await RunsEventAccessorAsync(location.Document, location.Location, eventAccessor, cancellationToken))
               || (filter.Scope == UseScope.Calls && !await filter.ReachesAsync(referenced.Definition, location, cancellationToken)))
               continue;

            references.Add(new SourceReference(referenced.Definition, location.Document, location.Location, location.IsImplicit));
         }
      }

      var definitions = referencedSymbols.Select(referenced => referenced.Definition).ToList();
      foreach (var (document, _, location) in await FindPrimaryConstructorBaseCallsAsync(filter.Symbol, solution, cancellationToken))
         references.Add(new SourceReference(FindCalledDefinition(definitions, filter.Symbol) ?? filter.Symbol, document, location, IsImplicit: false));

      if (filter.Scope == UseScope.References)
      {
         var sites = new HashSet<Location>(references.Select(reference => reference.Location), SiteComparer.Instance);
         foreach (var (call, definition) in await FindInsertedReferencesAsync(definitions, solution, cancellationToken))
         {
            if (sites.Add(call.Location))
               references.Add(new SourceReference(definition, call.Document, call.Location, IsImplicit: true));
         }
      }
      else
      {
         foreach (var (call, bound) in await FindImplicitCallsInHierarchyAsync(filter, solution, cancellationToken))
            references.Add(new SourceReference(FindCalledDefinition(definitions, bound) ?? bound, call.Document, call.Location, IsImplicit: true));
      }

      if (indexers.Count == 0)
         return DistinctReferences(references);

      foreach (var binding in await FindIndexerBindingsAsync(solution, indexers, cancellationToken))
      {
         var definition = indexers.FirstOrDefault(indexer => binding.Indexers.Any(bound => IsSameSymbol(bound, indexer)));
         if (definition is not null
            && (filter.Scope == UseScope.References || await filter.ReachesExplicitlyAsync(definition, binding.Document, binding.Location, cancellationToken)))
            references.Add(new SourceReference(definition, binding.Document, binding.Location, IsImplicit: false));
      }

      return DistinctReferences(references);
   }

   /// <summary>
   /// Returns the calls that the compiler inserts and that reach the searched member of a
   /// <see cref="UseScope.Calls"/> search, see <see cref="DispatchFilter"/>, each with the member it binds to.
   /// </summary>
   /// <remarks>
   /// A site that makes several such calls, such as the awaiters of MoveNextAsync and DisposeAsync in one await
   /// foreach, is listed once.
   /// </remarks>
   private static async Task<List<(ImplicitCall Call, ISymbol Bound)>> FindImplicitCallsInHierarchyAsync(
      DispatchFilter filter, Solution solution, CancellationToken cancellationToken)
   {
      var shapes = ImplicitCalls.GetShapes(filter.Target);
      if (ImplicitCalls.GetAddBaseClass(filter.Target) is { } owner
         && (await SymbolFinder.FindDerivedClassesAsync(owner, solution, transitive: true, cancellationToken: cancellationToken)).Any(ImplicitCalls.IsEnumerable))
         shapes |= ImplicitCalls.CollectionAddShapes;

      if (shapes == ImplicitCallShapes.None)
         return [];

      var sites = new HashSet<Location>(SiteComparer.Instance);
      var calls = new List<(ImplicitCall Call, ISymbol Bound)>();
      foreach (var call in await FindImplicitCallsAsync(solution, [filter.Target, .. await filter.GetTargetBasesAsync(cancellationToken)], shapes, cancellationToken))
      {
         var receivers = call.Receiver is null ? [] : new[] { call.Receiver };
         var values = call.HasExactReceiver ? ReceiverValues.Exact : ReceiverValues.Converted;
         if (await filter.FindReachedAsync(call.Member, receivers, values, call.Model.Compilation, cancellationToken) is { } bound && sites.Add(call.Location))
            calls.Add((call, bound));
      }

      return calls;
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
   /// Returns the members in source that a call of <paramref name="member"/>, which the compiler inserts on a value of
   /// one of <paramref name="receivers"/>, can run: those to which a type that such a value can have dispatches the call.
   /// </summary>
   /// <param name="member">The member that the call binds to.</param>
   /// <param name="receivers">The static types of the values that the call can be made on, or none when they are not known.</param>
   /// <param name="compilation">The compilation of the code that makes the call, see <see cref="SearchContext"/>.</param>
   /// <param name="solution">The solution to search.</param>
   /// <param name="cancellationToken">The token to cancel the search.</param>
   /// <param name="exactReceivers">Whether each value has exactly a receiver type, as a handler that the compiler creates.</param>
   /// <remarks>
   /// A value's type is a class or struct that is not abstract: the receiver type itself, or a type that derives from it
   /// or implements it in a project that can refer to it, and for a type parameter, a type of its constraints that the
   /// parameter can hold, see <see cref="CanHold"/>. A ref struct is such a type only for itself or a type parameter, see
   /// <see cref="CanHoldRefStruct"/>. An interface member dispatches through the type's implementation
   /// for each construction of the interface that converts to the receiver's, and a virtual or abstract class member
   /// through the type's nearest override. A call with no known receiver type can run every such member. Find-callers
   /// also lists such a call under each member that one of these members overrides or implements.
   /// </remarks>
   internal static async Task<List<ISymbol>> FindInsertedCallTargetsAsync(
      ISymbol member,
      IReadOnlyList<ITypeSymbol> receivers,
      Compilation compilation,
      Solution solution,
      CancellationToken cancellationToken,
      bool exactReceivers = false)
   {
      var called = GetMemberTarget(member.OriginalDefinition);
      if (called is not ({ IsVirtual: true } or { IsAbstract: true } or { IsOverride: true, IsSealed: false }))
         return IsInSource(called) ? [called] : [];

      var reached = new List<ISymbol>();
      if (receivers.Count == 0)
         reached.AddRange(await FindRunnableMembersAsync(called, solution, cancellationToken));

      foreach (var receiver in receivers)
      {
         var types = exactReceivers
            ? receiver is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct, IsAbstract: false } exact ? [exact] : []
            : (await FindValueTypesAsync(receiver, compilation, solution, cancellationToken)).Where(type => CanHoldRefStruct(receiver, type));
         foreach (var type in types)
         {
            IEnumerable<ISymbol?> slots = called.ContainingType is { TypeKind: TypeKind.Interface } contract
               ? GetConstructions(receiver, contract).SelectMany(construction => FindImplementations(type, called, construction, compilation, cancellationToken))
               : [called];

            // An interface member fills its slot itself, and a class member runs as the type's override.
            foreach (var slot in slots.OfType<ISymbol>())
            {
               if ((slot.ContainingType is { TypeKind: TypeKind.Interface } ? slot : FindOverride(type, slot)) is { } runs)
                  reached.Add(GetMemberTarget(runs.OriginalDefinition));
            }
         }
      }

      // Copies of a member in projects that compile its file share a declaration, but members that only share a
      // documentation ID, as in projects with one assembly name, stay apart.
      var seen = new HashSet<ISymbol>(DeclarationComparer.Instance);
      return [.. reached.Where(IsInSource).Where(seen.Add)];
   }

   /// <summary>
   /// Finds the members in source, other than the one a call binds to, whose find-callers search lists the call: the
   /// members that the bound member overrides or implements, and its overrides and implementations.
   /// </summary>
   /// <remarks>
   /// A member counts when <see cref="CallRules"/> for it counts the call, as find-callers decides. One finder keeps the
   /// searches of each member, so it serves the calls of one method.
   /// </remarks>
   internal sealed class CallTargets(Solution solution)
   {
      private readonly Dictionary<ISymbol, List<ISymbol>> _hierarchies = new(SymbolEqualityComparer.Default);
      private readonly Dictionary<ISymbol, List<ISymbol>> _baseMembers = new(SymbolEqualityComparer.Default);
      private readonly Dictionary<ISymbol, CallRules> _rules = new(SymbolEqualityComparer.Default);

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
         if (called is not ({ IsVirtual: true } or { IsAbstract: true } or { IsOverride: true, IsSealed: false })
            || await IsThroughBaseAsync(location, cancellationToken))
            return [];

         if (!_hierarchies.TryGetValue(called, out var hierarchy))
            _hierarchies[called] = hierarchy = await FindHierarchyMembersAsync(called, solution, cancellationToken);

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

      private async Task<bool> ListsCallUnderAsync(ISymbol candidate, ISymbol member, Location location, CancellationToken cancellationToken)
      {
         if (!_rules.TryGetValue(candidate, out var rules))
            _rules[candidate] = rules = new CallRules(candidate, solution, _baseMembers);

         return await rules.CountsAsync(member, location, cancellationToken);
      }
   }

   /// <summary>
   /// Returns the constructions of <paramref name="contract"/> that a value of <paramref name="receiver"/> has: the
   /// receiver itself, the interfaces it implements, or those of the constraints of a type parameter, through the
   /// constraints of each type parameter that constrains it.
   /// </summary>
   private static List<INamedTypeSymbol> GetConstructions(ITypeSymbol receiver, INamedTypeSymbol contract)
   {
      var constructions = new List<INamedTypeSymbol>();
      var visited = new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default);
      Add(receiver);
      return constructions;

      void Add(ITypeSymbol type)
      {
         if (type is ITypeParameterSymbol parameter)
         {
            if (visited.Add(parameter))
            {
               foreach (var constraint in parameter.ConstraintTypes)
                  Add(constraint);
            }

            return;
         }

         IEnumerable<INamedTypeSymbol> types = type is INamedTypeSymbol named ? [named, .. named.AllInterfaces] : type.AllInterfaces;
         constructions.AddRange(types.Where(candidate => IsSameSymbol(candidate, contract)));
      }
   }

   /// <summary>
   /// Returns the members of <paramref name="type"/> that implement <paramref name="interfaceMember"/> for each
   /// construction of its interface that converts to <paramref name="construction"/>.
   /// </summary>
   private static IEnumerable<ISymbol?> FindImplementations(
      INamedTypeSymbol type, ISymbol interfaceMember, INamedTypeSymbol construction, Compilation compilation, CancellationToken cancellationToken) =>
      type.AllInterfaces
         .Where(implemented => IsSameSymbol(implemented, construction) && IsAssignableTo(implemented, construction, compilation, cancellationToken))
         .Select(implemented => implemented.GetMembers(interfaceMember.Name).FirstOrDefault(candidate => IsSameSymbol(candidate, interfaceMember)))
         .Select(implementedMember => implementedMember is null ? null : type.FindImplementationForInterfaceMember(implementedMember));

   /// <summary>
   /// Returns the classes and structs that are not abstract and whose values a value of <paramref name="receiver"/>
   /// can be: the type itself, the types that derive from it or implement it in the projects that can refer to it, see
   /// <see cref="SearchProjectsAsync{T}"/>, and for a type parameter, the types of its constraints that the parameter can
   /// hold, see <see cref="CanHold"/>.
   /// </summary>
   private static async Task<List<INamedTypeSymbol>> FindValueTypesAsync(
      ITypeSymbol receiver, Compilation compilation, Solution solution, CancellationToken cancellationToken, HashSet<ITypeParameterSymbol>? visited = null)
   {
      List<INamedTypeSymbol> types = [];
      switch (receiver)
      {
         case ITypeParameterSymbol parameter:
            visited ??= new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default);
            if (!visited.Add(parameter))
               return types;

            foreach (var constraint in parameter.ConstraintTypes)
               types.AddRange(await FindValueTypesAsync(constraint, compilation, solution, cancellationToken, visited));
            break;
         case INamedTypeSymbol { TypeKind: TypeKind.Interface } contract:
            types.AddRange(await SearchProjectsAsync(solution, contract.OriginalDefinition, (searched, projects) =>
               SymbolFinder.FindImplementationsAsync((INamedTypeSymbol)searched, solution, transitive: true, projects, cancellationToken), cancellationToken));
            break;
         case INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } type:
            types.Add(type);
            break;
         default:
            return types;
      }

      foreach (var baseClass in types.Where(type => type is { TypeKind: TypeKind.Class, IsSealed: false }).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default).ToList())
         types.AddRange(await SearchProjectsAsync(solution, baseClass.OriginalDefinition, (searched, projects) =>
            SymbolFinder.FindDerivedClassesAsync((INamedTypeSymbol)searched, solution, transitive: true, projects, cancellationToken), cancellationToken));

      // The searches return a class once for each of its bases in the list; each is checked and dispatched once.
      return
      [
         .. types
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            .Where(type => type is { TypeKind: TypeKind.Class or TypeKind.Struct, IsAbstract: false } && IsAssignableTo(type, receiver, compilation, cancellationToken)),
      ];
   }

   /// <summary>
   /// Returns what <paramref name="search"/> finds for <paramref name="symbol"/> in the projects that can refer to it:
   /// those that declare it and those that depend on them, or every project for a symbol from metadata, see
   /// <see cref="GetSearchScope"/>. For a symbol from metadata, it also returns what the search finds for each copy of
   /// <see cref="FindMetadataCopiesAsync"/> in the projects that see that copy.
   /// </summary>
   /// <remarks>
   /// A search of several projects with one assembly name returns only one of the types they declare with one name, so
   /// each such project is searched apart from the others.
   /// </remarks>
   private static async Task<List<T>> SearchProjectsAsync<T>(
      Solution solution, ISymbol symbol, Func<ISymbol, IImmutableSet<Project>, Task<IEnumerable<T>>> search, CancellationToken cancellationToken)
   {
      var scope = GetSearchScope(solution, [symbol], cancellationToken);
      List<(ISymbol Searched, IEnumerable<Project> Projects)> searches =
         [(symbol, scope is null ? solution.Projects : scope.Select(solution.GetProject).OfType<Project>())];
      foreach (var (copy, documents) in await FindMetadataCopiesAsync(symbol, solution, cancellationToken))
         searches.Add((copy, documents.Select(document => document.Project).Distinct()));

      var found = new List<T>();
      foreach (var (searched, projects) in searches)
      {
         var rounds = projects
            .GroupBy(project => project.AssemblyName, StringComparer.Ordinal)
            .SelectMany(group => group.Select((project, index) => (project, index)))
            .GroupBy(entry => entry.index, entry => entry.project);
         foreach (var round in rounds)
            found.AddRange(await search(searched, ImmutableHashSet.CreateRange(round)));
      }

      return found;
   }

   /// <summary>
   /// Returns the copies of a symbol from metadata that the other reference assemblies of the solution declare, each
   /// with the documents of the projects that see the symbol through that copy.
   /// </summary>
   /// <remarks>
   /// A project sees a framework symbol through the reference assemblies of its target framework, as a netstandard2.0
   /// project sees IDisposable in netstandard and a net10.0 project in System.Runtime. SymbolFinder does not match such
   /// copies to each other when it searches for implementations or for the uses that the compiler inserts, so each copy
   /// is searched on its own. Only a symbol of the .NET platform has copies, see <see cref="IsPlatformSymbol"/>, and only
   /// in a solution of <see cref="TakesObjectFromSeveralAssembliesAsync"/>.
   /// </remarks>
   private static async Task<List<(ISymbol Copy, IImmutableSet<Document> Documents)>> FindMetadataCopiesAsync(
      ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      var definition = symbol.OriginalDefinition;
      if (!IsPlatformSymbol(definition)
         || definition.GetDocumentationCommentId() is not { } id
         || !await TakesObjectFromSeveralAssembliesAsync(solution, cancellationToken))
         return [];

      var copies = new List<(ISymbol Copy, List<Document> Documents)>();
      foreach (var project in solution.Projects.Where(project => project.SupportsCompilation))
      {
         if (await project.GetCompilationAsync(cancellationToken) is not { } compilation
            || DocumentationCommentId.GetFirstSymbolForDeclarationId(id, compilation) is not { } copy
            || copy.ContainingAssembly?.Identity.Name == definition.ContainingAssembly?.Identity.Name
            || !IsSameSymbol(copy, definition))
            continue;

         IEnumerable<Document> documents = [.. project.Documents, .. await project.GetSourceGeneratedDocumentsAsync(cancellationToken)];
         var known = copies.FindIndex(entry => entry.Copy.ContainingAssembly?.Identity.Name == copy.ContainingAssembly?.Identity.Name);
         if (known < 0)
            copies.Add((copy, [.. documents]));
         else
            copies[known].Documents.AddRange(documents);
      }

      return [.. copies.Select(entry => (entry.Copy, (IImmutableSet<Document>)ImmutableHashSet.CreateRange(entry.Documents)))];
   }

   /// <summary>The result of <see cref="TakesObjectFromSeveralAssembliesAsync"/> for each solution snapshot.</summary>
   private static readonly ConditionalWeakTable<Solution, StrongBox<bool>> ObjectAssemblyMixes = new();

   /// <summary>
   /// Returns whether the projects of the solution take object from differently named assemblies, as projects of
   /// netstandard2.0 and of .NET do. Copies of <see cref="FindMetadataCopiesAsync"/> are searched only in such a solution.
   /// </summary>
   private static async Task<bool> TakesObjectFromSeveralAssembliesAsync(Solution solution, CancellationToken cancellationToken)
   {
      if (ObjectAssemblyMixes.TryGetValue(solution, out var known))
         return known.Value;

      var names = new HashSet<string>(StringComparer.Ordinal);
      foreach (var project in solution.Projects.Where(project => project.SupportsCompilation))
      {
         if (await project.GetCompilationAsync(cancellationToken) is { } compilation
            && compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly?.Identity.Name is { } name)
            names.Add(name);
      }

      var mixed = names.Count > 1;
      ObjectAssemblyMixes.AddOrUpdate(solution, new StrongBox<bool>(mixed));
      return mixed;
   }

   /// <summary>
   /// Returns the members that a call of <paramref name="called"/> can run on a value of any type: the members of
   /// <see cref="FindHierarchyMembersAsync"/> that are not abstract.
   /// </summary>
   private static async Task<List<ISymbol>> FindRunnableMembersAsync(ISymbol called, Solution solution, CancellationToken cancellationToken) =>
      [.. (await FindHierarchyMembersAsync(called, solution, cancellationToken)).Where(member => !member.IsAbstract)];

   /// <summary>
   /// Returns <paramref name="called"/>, its implementations and their overrides, abstract ones included.
   /// </summary>
   private static async Task<List<ISymbol>> FindHierarchyMembersAsync(ISymbol called, Solution solution, CancellationToken cancellationToken)
   {
      var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { called };
      List<ISymbol> direct = [called];
      if (called.ContainingType is { TypeKind: TypeKind.Interface })
         direct.AddRange((await SearchProjectsAsync(solution, called, (searched, projects) => SymbolFinder.FindImplementationsAsync(searched, solution, projects, cancellationToken), cancellationToken)).Select(implementation => implementation.OriginalDefinition).Where(seen.Add));

      // FindOverridesAsync is transitive, so the overrides it returns need no search of their own. When nothing
      // overrides the member, it also returns the members that hide it with new and their overrides.
      var members = new List<ISymbol>(direct);
      foreach (var member in direct.Where(member => member is { IsVirtual: true } or { IsAbstract: true } or { IsOverride: true }))
         members.AddRange((await SearchProjectsAsync(solution, member, (searched, projects) => SymbolFinder.FindOverridesAsync(searched, solution, projects, cancellationToken), cancellationToken)).Select(found => found.OriginalDefinition).Where(found => OverridesMember(found, member)).Where(seen.Add));

      return [.. members.Select(member => GetMemberTarget(member))];
   }

   /// <summary>
   /// Returns the names in source of the members that a rename of <paramref name="symbol"/> reaches: those that it must
   /// leave alone, the members of <see cref="FindHidingOnlyMembersAsync"/>, and those that it changes.
   /// </summary>
   /// <remarks>
   /// Find-references cascades to a hiding member only through a virtual, abstract or override member, see
   /// <see cref="FindHierarchyMembersAsync"/>, which an interface member reaches through its implementations. So a
   /// symbol that is none of these and implements no interface member has no names to keep, and needs no
   /// find-references search.
   /// </remarks>
   public static async Task<RenameNames> FindRenameNamesAsync(ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      var member = GetNamedMember(symbol.OriginalDefinition);
      if (!CanBeHidden(member)
         || (member is { IsVirtual: false, IsAbstract: false, IsOverride: false, ContainingType.TypeKind: not TypeKind.Interface }
            && !(await SymbolFinder.FindImplementedInterfaceMembersAsync(member, solution, cancellationToken: cancellationToken)).Any()))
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
   /// Returns the nearest member from metadata that <paramref name="member"/> overrides or implements.
   /// </summary>
   /// <returns>The first such member in the order of <see cref="GetBaseMembersAsync"/>, which also follows the members in
   /// source, or null when every member that it overrides or implements is in source.</returns>
   public static async Task<ISymbol?> FindMetadataBaseMemberAsync(ISymbol member, Solution solution, CancellationToken cancellationToken) =>
      (await GetBaseMembersAsync(member, new Dictionary<ISymbol, List<ISymbol>>(SymbolEqualityComparer.Default), solution, cancellationToken))
         .FirstOrDefault(baseMember => !baseMember.Locations.Any(location => location.IsInSource));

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

      var baseMembers = new Dictionary<ISymbol, List<ISymbol>>(SymbolEqualityComparer.Default);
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
      List<ISymbol> seeds, List<ISymbol> candidates, Dictionary<ISymbol, List<ISymbol>> baseMembers, Solution solution, CancellationToken cancellationToken)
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

      var baseMembers = new Dictionary<ISymbol, List<ISymbol>>(SymbolEqualityComparer.Default);
      var implementers = new Dictionary<string, List<INamedTypeSymbol>?>(StringComparer.Ordinal);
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
         if (member.ContainingType is not { TypeKind: TypeKind.Interface } memberInterface)
            return CanBeOverridden(member) && OverridesMember(candidate, member);

         return candidate.ContainingType is { } candidateType
            && await CanImplementAsync(candidateType, memberInterface)
            && IsAmong(member, await GetBaseMembersAsync(candidate, baseMembers, solution, cancellationToken));
      }

      // A member of a type implements a member of an interface only if the type, or a type derived from it, implements
      // the interface. A member from metadata implements a member in source only through a derived type in source.
      async Task<bool> CanImplementAsync(INamedTypeSymbol type, INamedTypeSymbol @interface)
      {
         if (type.AllInterfaces.Any(known => IsSameSymbol(known, @interface)))
            return true;

         var definition = @interface.OriginalDefinition;
         if (definition.GetDocumentationCommentId() is not { } id)
            return true;

         var key = GetDeclarationKey(definition, id);
         if (key is null || !implementers.TryGetValue(key, out var types))
         {
            types = await FindImplementersAsync(definition);
            if (key is not null)
               implementers[key] = types;
         }

         return types is null || types.Any(implementer => DerivesFrom(implementer, type));
      }

      // Types that implement another copy of a linked interface implement only that copy, so each copy is searched. The
      // other versions of an assembly need no search of their own, see the parity test
      // FindReferencesAndFindCallers_SiblingThroughMetadataMember_FollowTheImplementersOfEachVersionOfAnInterface.
      // The copies of a platform interface do, see FindMetadataCopiesAsync.
      async Task<List<INamedTypeSymbol>?> FindImplementersAsync(INamedTypeSymbol definition)
      {
         List<ISymbol> copies;
         if (IsInSource(definition))
         {
            if (await FindDeclarationCopiesAsync(definition, solution, cancellationToken) is not { } sourceCopies)
               return null;

            copies = sourceCopies;
         }
         else
         {
            copies = [definition, .. (await FindMetadataCopiesAsync(definition, solution, cancellationToken)).Select(entry => entry.Copy)];
         }

         var types = new List<INamedTypeSymbol>();
         foreach (var copy in copies.OfType<INamedTypeSymbol>())
            types.AddRange(await SymbolFinder.FindImplementationsAsync(copy, solution, transitive: true, cancellationToken: cancellationToken));

         return types;
      }

      static bool CanBeOverridden(ISymbol member) =>
         member.ContainingType is { IsSealed: false }
         && member is { IsVirtual: true } or { IsAbstract: true } or { IsOverride: true, IsSealed: false };

      static bool IsMethodPropertyOrEvent(ISymbol member) => member is IMethodSymbol or IPropertySymbol or IEventSymbol;
   }

   /// <summary>
   /// Returns the symbol from source and its copies in the other projects that compile a file that declares it, as for
   /// each target framework.
   /// </summary>
   /// <returns>The copies, the symbol first, or null when the symbol has no documentation ID or a project that compiles
   /// the file holds no copy that <see cref="HaveSameDeclaration"/> matches.</returns>
   private static async Task<List<ISymbol>?> FindDeclarationCopiesAsync(ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      if (symbol.GetDocumentationCommentId() is not { } id)
         return null;

      var copies = new List<ISymbol> { symbol };
      var projectIds = symbol.Locations
         .Select(location => location.SourceTree?.FilePath)
         .OfType<string>()
         .Where(filePath => filePath.Length > 0)
         .SelectMany(filePath => solution.GetDocumentIdsWithFilePath(filePath))
         .Select(documentId => documentId.ProjectId)
         .Distinct();
      foreach (var projectId in projectIds)
      {
         if (solution.GetProject(projectId) is not { } project
            || await project.GetCompilationAsync(cancellationToken) is not { } compilation
            || DocumentationCommentId.GetFirstSymbolForDeclarationId(id, compilation) is not { } copy
            || !HaveSameDeclaration(copy, symbol))
            return null;

         if (!copies.Any(known => SymbolEqualityComparer.Default.Equals(known, copy)))
            copies.Add(copy);
      }

      return copies;
   }

   /// <summary>
   /// Returns a key that the copies of one declaration share and that different declarations with one documentation ID
   /// do not share.
   /// </summary>
   /// <param name="definition">The symbol's original definition.</param>
   /// <param name="id">The definition's documentation ID.</param>
   /// <returns>
   /// For a symbol in source, the ID with the paths of the files that declare it, which
   /// <see cref="FindDeclarationCopiesAsync"/> follows. For a symbol from metadata, the ID with its assembly's name, or with
   /// none for a platform symbol, as <see cref="IsSameSymbol"/> matches symbols from metadata. Null when a declaration in
   /// source has no file path.
   /// </returns>
   /// <remarks>Paths compare as in <see cref="HaveSameDeclaration"/>.</remarks>
   private static string? GetDeclarationKey(ISymbol definition, string id)
   {
      if (!IsInSource(definition))
         return IsPlatformSymbol(definition) ? $"{id}\0platform" : $"{id}\0assembly\0{definition.ContainingAssembly?.Identity.Name}";

      var trees = definition.Locations.Where(location => location.IsInSource).Select(location => location.SourceTree).ToList();
      if (trees.Any(tree => string.IsNullOrEmpty(tree?.FilePath)))
         return null;

      return string.Join('\0', [id, "source", .. trees.OfType<SyntaxTree>().Select(PathUtils.GetFileIdentity).Distinct().Order(StringComparer.Ordinal)]);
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
   /// Returns whether a value of <paramref name="receiver"/> can be a <paramref name="type"/>, as far as ref structs
   /// decide: a ref struct converts to no other type, so only the ref struct itself or a type parameter holds one.
   /// </summary>
   /// <remarks>
   /// It returns true for each type that is no ref struct. Whether the type parameter allows ref structs is left to
   /// <see cref="IsAssignableTo"/>.
   /// </remarks>
   private static bool CanHoldRefStruct(ITypeSymbol receiver, ITypeSymbol type) =>
      !type.IsRefLikeType || receiver is ITypeParameterSymbol || IsSameSymbol(type, receiver);

   /// <summary>
   /// The values of the types that a use of a member can be made on, given its receiver type.
   /// </summary>
   private enum ReceiverValues
   {
      /// <summary>
      /// The values of each type that <see cref="IsAssignableTo"/> converts to the receiver type and that the receiver
      /// can hold as a ref struct, see <see cref="CanHoldRefStruct"/>.
      /// </summary>
      Converted,

      /// <summary>The values of exactly the receiver type, as of a handler that the compiler creates.</summary>
      Exact,
   }

   /// <summary>
   /// The uses whose receivers decide whether they reach the searched member, see <see cref="DispatchFilter"/>.
   /// </summary>
   private enum DispatchRule
   {
      /// <summary>
      /// The implicit uses through a base or interface member, as find-references reports them, and the explicit ones
      /// when only ref structs run the searched member, see <see cref="DispatchFilter.ReachesExplicitlyAsync"/>.
      /// </summary>
      Implicit,

      /// <summary>
      /// The implicit and explicit uses through any base or interface member, and the uses of the other members that
      /// find-references cascades to.
      /// </summary>
      All,
   }

   /// <summary>
   /// The uses that a search keeps among those that find-references cascades to.
   /// </summary>
   private enum UseScope
   {
      /// <summary>
      /// The uses that a rename of the searched member changes, as find_references and analyze_change_impact list the
      /// code that a change touches. The uses of members that relate to the searched member only by hiding do not count,
      /// see <see cref="FindHidingOnlyMembersAsync"/>, nor do those of members that link to it only through a member from
      /// metadata, see <see cref="FindLinkedThroughMetadataAsync"/>.
      /// </summary>
      References,

      /// <summary>
      /// The uses that can run the searched member, see <see cref="CallRules"/>.
      /// </summary>
      Calls,
   }

   /// <summary>
   /// Decides which references reach a searched member: those that bind to the member, to a member it overrides or
   /// implements, or to a member that overrides or implements it.
   /// </summary>
   /// <remarks>
   /// A use through a base or interface member that <see cref="DispatchRule"/> covers also needs a value of its
   /// receiver's type that dispatches the member to the searched member's hierarchy. That value is an instance of the
   /// searched member's type or of a class derived from it, or for an interface member, of a type that implements the
   /// interface. Other implementations do not count, so a foreach over a framework collection is no call to a user's
   /// Dispose. Explicit uses outside the rule stay as find-references cascades them, except those through base and
   /// those of a hiding member, see <see cref="CallRules"/>. A search for <see cref="UseScope.References"/> runs no
   /// filter on the uses that find-references reports, nor on the calls that the compiler inserts.
   /// </remarks>
   private sealed class DispatchFilter(ISymbol symbol, Solution solution, DispatchRule rule, UseScope scope)
   {
      private readonly Dictionary<ISymbol, List<ISymbol>> _baseMembers = new(SymbolEqualityComparer.Default);
      private CallRules? _callRules;
      private List<INamedTypeSymbol>? _dispatchTypes;
      private bool _hasDispatchTypes;
      private List<(ISymbol Copy, IImmutableSet<Document> Documents)>? _baseCopies;

      public ISymbol Symbol => symbol;

      public UseScope Scope => scope;

      /// <summary>
      /// The member that the calls are compared with: the searched symbol's implementation method, see
      /// <see cref="GetCallTarget"/>, or the property of a get accessor, as the compiler only reads properties.
      /// </summary>
      public ISymbol Target { get; } = GetMemberTarget(symbol.OriginalDefinition);

      public Task<List<ISymbol>> GetTargetBasesAsync(CancellationToken cancellationToken) =>
         GetBaseMembersAsync(Target, _baseMembers, solution, cancellationToken);

      /// <summary>
      /// Returns the copies of the members from metadata that the searched member overrides or implements, see
      /// <see cref="FindMetadataCopiesAsync"/>. The cascade of find-references to those members misses the uses that the
      /// compiler inserts through a copy, such as a using or foreach in a project of another target framework.
      /// </summary>
      public async Task<List<(ISymbol Copy, IImmutableSet<Document> Documents)>> FindTargetBaseCopiesAsync(CancellationToken cancellationToken)
      {
         if (_baseCopies is not null)
            return _baseCopies;

         if (!await TakesObjectFromSeveralAssembliesAsync(solution, cancellationToken))
            return _baseCopies = [];

         var copies = new List<(ISymbol Copy, IImmutableSet<Document> Documents)>();
         foreach (var baseMember in await GetTargetBasesAsync(cancellationToken))
         {
            foreach (var copy in await FindMetadataCopiesAsync(baseMember, solution, cancellationToken))
            {
               if (!copies.Any(known => SymbolEqualityComparer.Default.Equals(known.Copy, copy.Copy)))
                  copies.Add(copy);
            }
         }

         return _baseCopies = copies;
      }

      /// <summary>
      /// Returns whether the reference of find-references to <paramref name="definition"/> reaches the searched member.
      /// </summary>
      /// <remarks>
      /// The rule only applies between members, as find-references cascades from a type to its constructors. A use
      /// through a member outside the searched member's hierarchy counts when a value of its receiver runs a member of
      /// the hierarchy, as a using of an IDisposable runs an override that implements IDisposable.Dispose.
      /// </remarks>
      public async Task<bool> ReachesAsync(ISymbol definition, ReferenceLocation reference, CancellationToken cancellationToken)
      {
         if (!reference.IsImplicit)
            return await ReachesExplicitlyAsync(definition, reference.Document, reference.Location, cancellationToken);

         if (Target is not (IMethodSymbol or IPropertySymbol) || definition is not (IMethodSymbol or IPropertySymbol))
            return true;

         IReadOnlyList<ITypeSymbol> receivers = [];
         var model = await reference.Document.GetSemanticModelAsync(cancellationToken);
         if (model is not null && await reference.Document.GetSyntaxRootAsync(cancellationToken) is { } root)
            receivers = ImplicitCalls.GetReceiverTypes(model, root, reference.Location.SourceSpan, cancellationToken);

         return await FindReachedAsync(definition, Target, receivers, ReceiverValues.Converted, model?.Compilation, cancellationToken, cascades: true) is not null;
      }

      /// <summary>
      /// Returns whether the code at <paramref name="location"/> that names <paramref name="definition"/> reaches
      /// the searched member.
      /// </summary>
      /// <param name="definition">The member that the code names.</param>
      /// <param name="document">The document that holds the code, or null when no document of the solution holds it.
      /// The receiver then does not decide.</param>
      /// <param name="location">Where find-references reports the use.</param>
      /// <param name="cancellationToken">The token to cancel the check.</param>
      /// <remarks>
      /// Only a use of an instance member is decided, as dispatch picks the member that a call runs by the instance. The
      /// rules of <see cref="CallRules"/> apply to <see cref="UseScope.Calls"/> only. A use with no call or member
      /// access, such as a cref, has no receiver.
      /// Under <see cref="DispatchRule.Implicit"/>, the receiver decides only when every type that runs the searched
      /// member is a ref struct, see <see cref="CanHoldRefStruct"/>. A use of a property counts against the property of
      /// a searched set or init accessor, as find-references cascades from the accessor to the property.
      /// </remarks>
      public async Task<bool> ReachesExplicitlyAsync(ISymbol definition, Document? document, Location location, CancellationToken cancellationToken)
      {
         if (Target is not (IMethodSymbol or IPropertySymbol or IEventSymbol) || definition is not (IMethodSymbol or IPropertySymbol or IEventSymbol))
            return true;

         var member = GetMemberTarget(GetAccessorOwner(definition));
         var target = Target is IMethodSymbol { MethodKind: MethodKind.PropertySet, AssociatedSymbol: IPropertySymbol property } ? property : Target;
         if (IsSameSymbol(member, target) || member.IsStatic)
            return true;

         if (scope == UseScope.Calls
            && !await (_callRules ??= new CallRules(symbol, solution, _baseMembers)).CountsAsync(definition, location, cancellationToken))
            return false;

         if ((rule == DispatchRule.Implicit && !await DispatchesOnlyToRefStructsAsync(cancellationToken))
            || document is null
            || await document.GetSemanticModelAsync(cancellationToken) is not { } model)
            return true;

         var root = await model.SyntaxTree.GetRootAsync(cancellationToken);
         var instance = FindUse(model, root, location.SourceSpan, member, cancellationToken) switch
         {
            IInvocationOperation call => call.Instance,
            IMemberReferenceOperation use => use.Instance,
            _ => null,
         };

         IReadOnlyList<ITypeSymbol> receivers = instance?.Type is { TypeKind: not TypeKind.Error } receiver ? [receiver] : [];
         return await FindReachedAsync(member, target, receivers, ReceiverValues.Converted, model.Compilation, cancellationToken, cascades: rule == DispatchRule.Implicit) is not null;
      }

      /// <summary>
      /// Returns the member of the searched member's hierarchy that a use of <paramref name="member"/> on a value of
      /// one of <paramref name="receivers"/> reaches, or null when it reaches none.
      /// </summary>
      /// <param name="member">The member that the use binds to.</param>
      /// <param name="receivers">The static types of the values that the use can be made on.</param>
      /// <param name="values">The values that the use can be made on, given a receiver type.</param>
      /// <param name="compilation">
      /// The compilation of the code that makes the use, see <see cref="SearchContext"/>, or null when it has no receivers.
      /// </param>
      /// <param name="cancellationToken">The token to cancel the search.</param>
      /// <remarks>
      /// A use with no known receiver type is decided by the hierarchy alone.
      /// </remarks>
      public Task<ISymbol?> FindReachedAsync(
         ISymbol member, IReadOnlyList<ITypeSymbol> receivers, ReceiverValues values, Compilation? compilation, CancellationToken cancellationToken) =>
         FindReachedAsync(member, Target, receivers, values, compilation, cancellationToken, cascades: false);

      /// <summary>
      /// Returns the member of the hierarchy of <paramref name="target"/>, the searched member or the property of a
      /// searched set accessor, that a use of <paramref name="member"/> reaches, see
      /// <see cref="FindReachedAsync(ISymbol, IReadOnlyList{ITypeSymbol}, ReceiverValues, Compilation?, CancellationToken)"/>.
      /// </summary>
      /// <param name="cascades">
      /// Whether a member outside the hierarchy that find-references cascades to, such as another interface's member that
      /// the same implementation fills, counts when a value of a receiver runs that implementation.
      /// </param>
      private async Task<ISymbol?> FindReachedAsync(
         ISymbol member,
         ISymbol target,
         IReadOnlyList<ITypeSymbol> receivers,
         ReceiverValues values,
         Compilation? compilation,
         CancellationToken cancellationToken,
         bool cascades)
      {
         var called = GetMemberTarget(member);
         var bound = await FindCalledMemberAsync([called], target, _baseMembers, solution, cancellationToken)
            ?? (cascades ? called : null);
         if (bound is null || receivers.Count == 0)
            return bound;

         ArgumentNullException.ThrowIfNull(compilation);
         foreach (var receiver in receivers)
         {
            if (await CanDispatchAsync(called, target, receiver, values, compilation, cancellationToken))
               return bound;
         }

         return null;
      }

      private async Task<bool> CanDispatchAsync(
         ISymbol called, ISymbol target, ITypeSymbol receiver, ReceiverValues values, Compilation compilation, CancellationToken cancellationToken)
      {
         if (IsSameSymbol(called, target))
            return true;

         if (await GetDispatchTypesAsync(cancellationToken) is not { } types)
            return true;

         foreach (var type in types)
         {
            // The dispatch types are definitions, and an exact receiver can be a construction of one.
            var held = values switch
            {
               ReceiverValues.Converted => CanHoldRefStruct(receiver, type) && IsAssignableTo(type, receiver, compilation, cancellationToken),
               ReceiverValues.Exact => IsSameSymbol(type, receiver),
               _ => throw new InvalidOperationException($"Unexpected value: {values}"),
            };
            if (!held)
               continue;

            IEnumerable<ISymbol?> implementations = called.ContainingType is { TypeKind: TypeKind.Interface } contract
               ? GetDispatchConstructions(type, receiver, contract).SelectMany(construction => FindImplementations(type, called, construction, compilation, cancellationToken))
               : [FindOverride(type, called)];
            foreach (var implementation in implementations.OfType<ISymbol>())
            {
               if (await IsInHierarchyAsync(implementation, target, cancellationToken))
                  return true;
            }
         }

         return false;
      }

      /// <summary>
      /// Returns the constructions of <paramref name="contract"/> through which a value of <paramref name="type"/>, held
      /// as <paramref name="receiver"/>, runs a member of the contract, see <see cref="GetConstructions"/>.
      /// </summary>
      /// <remarks>
      /// An object or dynamic receiver holds the value with each construction that the type implements.
      /// </remarks>
      private static List<INamedTypeSymbol> GetDispatchConstructions(INamedTypeSymbol type, ITypeSymbol receiver, INamedTypeSymbol contract) =>
         receiver is { SpecialType: SpecialType.System_Object } or { TypeKind: TypeKind.Dynamic }
            ? [.. type.AllInterfaces.Where(implemented => IsSameSymbol(implemented, contract))]
            : GetConstructions(receiver, contract);

      /// <summary>
      /// Returns the types whose instances can run the searched member, or null when they cannot be listed, as for a
      /// member of an interface outside the solution.
      /// </summary>
      private async Task<List<INamedTypeSymbol>?> GetDispatchTypesAsync(CancellationToken cancellationToken)
      {
         if (_hasDispatchTypes)
            return _dispatchTypes;

         _hasDispatchTypes = true;
         if (Target.ContainingType is not { } type || (type.TypeKind == TypeKind.Interface && !type.Locations.Any(location => location.IsInSource)))
            return null;

         List<INamedTypeSymbol> types = type.TypeKind == TypeKind.Interface
            ? [.. await SymbolFinder.FindImplementationsAsync(type, solution, transitive: true, cancellationToken: cancellationToken)]
            : [type];
         foreach (var baseClass in types.Where(candidate => candidate is { TypeKind: TypeKind.Class, IsSealed: false }).ToList())
            types.AddRange(await SymbolFinder.FindDerivedClassesAsync(baseClass, solution, transitive: true, cancellationToken: cancellationToken));

         return _dispatchTypes = types;
      }

      private async Task<bool> DispatchesOnlyToRefStructsAsync(CancellationToken cancellationToken) =>
         await GetDispatchTypesAsync(cancellationToken) is { Count: > 0 } types && types.All(type => type.IsRefLikeType);

      private async Task<bool> IsInHierarchyAsync(ISymbol implementation, ISymbol target, CancellationToken cancellationToken)
      {
         var member = GetMemberTarget(implementation);
         return IsSameSymbol(member, target)
            || (await GetBaseMembersAsync(member, _baseMembers, solution, cancellationToken)).Any(baseMember => IsSameSymbol(baseMember, target))
            || (await GetBaseMembersAsync(target, _baseMembers, solution, cancellationToken)).Any(baseMember => IsSameSymbol(baseMember, member));
      }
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
   private sealed class CallRules(ISymbol symbol, Solution solution, Dictionary<ISymbol, List<ISymbol>> baseMembers)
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

         var overrides = (await SearchProjectsAsync(solution, member, (searched, projects) => SymbolFinder.FindOverridesAsync(searched, solution, projects, cancellationToken), cancellationToken))
            .Where(found => OverridesMember(found, member));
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

   /// <summary>
   /// Returns the member that a virtual use of <paramref name="classMember"/> runs on an instance of
   /// <paramref name="type"/>: the override nearest to the type, or the member itself.
   /// </summary>
   /// <returns>The member, or null when the type does not derive from the member's type.</returns>
   private static ISymbol? FindOverride(INamedTypeSymbol type, ISymbol classMember)
   {
      for (var current = type; current is not null; current = current.BaseType)
      {
         foreach (var candidate in current.GetMembers(classMember.Name))
         {
            for (var overridden = candidate; overridden is not null; overridden = GetOverriddenMember(overridden))
            {
               if (IsSameSymbol(overridden, classMember))
                  return candidate;
            }
         }
      }

      return null;
   }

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
   /// Returns the call or the member reference at <paramref name="span"/> that binds to <paramref name="member"/>.
   /// </summary>
   /// <returns>The operation, or null when the code at the span has none, as in a cref.</returns>
   private static IOperation? FindUse(SemanticModel model, SyntaxNode root, TextSpan span, ISymbol member, CancellationToken cancellationToken)
   {
      foreach (var node in root.FindNode(span, getInnermostNodeForTie: true).AncestorsAndSelf())
      {
         if (node is StatementSyntax or MemberDeclarationSyntax)
            return null;

         var operation = model.GetOperation(node, cancellationToken);
         var bound = operation switch
         {
            IInvocationOperation call => call.TargetMethod,
            IMemberReferenceOperation use => use.Member,
            _ => null,
         };
         if (bound is not null && IsSameSymbol(GetMemberTarget(GetAccessorOwner(bound)), member))
            return operation;
      }

      return null;
   }

   /// <summary>
   /// Returns whether a value of <paramref name="source"/> converts to <paramref name="destination"/>, see
   /// <see cref="IsAssignableTo(ITypeSymbol, ITypeSymbol, SearchContext)"/>, as one check with its own step budget.
   /// </summary>
   /// <param name="source">The type of the value.</param>
   /// <param name="destination">The type that the value converts to.</param>
   /// <param name="compilation">The compilation of the code that holds the value, see <see cref="SearchContext"/>.</param>
   /// <param name="cancellationToken">The token to cancel the check.</param>
   /// <exception cref="OperationCanceledException">The token is canceled.</exception>
   internal static bool IsAssignableTo(ITypeSymbol source, ITypeSymbol destination, Compilation compilation, CancellationToken cancellationToken) =>
      IsAssignableTo(SeparateTypeParameters(source, destination, compilation, cancellationToken), destination, new SearchContext(compilation, cancellationToken));

   /// <summary>
   /// Returns <paramref name="source"/> with its type parameters replaced by copies that the destination does not hold,
   /// when the two share one, as a receiver written inside the implementing generic type does.
   /// </summary>
   /// <remarks>
   /// The search keys type arguments by type parameter, so a parameter of both would take one type argument for two
   /// independent places: the type argument of the receiver's containing instance and that of the value. The copies come
   /// from a clone of <paramref name="compilation"/>, so they keep their constraints, which hold the other copies.
   /// </remarks>
   /// <returns>The source with the copies, or the source itself when it shares no type parameter or a copy cannot be made.</returns>
   private static ITypeSymbol SeparateTypeParameters(ITypeSymbol source, ITypeSymbol destination, Compilation compilation, CancellationToken cancellationToken)
   {
      var held = GetConstrainingTypeParameters(destination);
      var own = GetConstrainingTypeParameters(source);
      if (!own.Overlaps(held))
         return source;

      var clone = Clones.GetValue(compilation, original => original.Clone());
      var copies = NoBindings;
      foreach (var parameter in own)
      {
         if (parameter.DeclaringSyntaxReferences.FirstOrDefault() is not { } reference
            || !compilation.ContainsSyntaxTree(reference.SyntaxTree)
            || reference.GetSyntax(cancellationToken) is not TypeParameterSyntax syntax
            || clone.GetSemanticModel(reference.SyntaxTree).GetDeclaredSymbol(syntax, cancellationToken) is not { } copy)
            return source;

         copies = copies.Add(parameter, copy);
      }

      return Substitute(source, copies, compilation) ?? source;
   }

   /// <summary>
   /// Returns the type parameters that <paramref name="type"/> holds, and those that their constraints hold, at any depth.
   /// </summary>
   private static HashSet<ITypeParameterSymbol> GetConstrainingTypeParameters(ITypeSymbol type)
   {
      var found = new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default);
      var pending = new Stack<ITypeParameterSymbol>(GetTypeParameters(type));
      while (pending.TryPop(out var parameter))
      {
         if (!found.Add(parameter))
            continue;

         foreach (var held in parameter.ConstraintTypes.SelectMany(GetTypeParameters))
            pending.Push(held);
      }

      return found;
   }

   /// <summary>The clone of each compilation that holds the copies of <see cref="SeparateTypeParameters"/>.</summary>
   private static readonly ConditionalWeakTable<Compilation, Compilation> Clones = new();

   /// <summary>
   /// Returns whether a value of <paramref name="source"/> converts to <paramref name="destination"/> by an identity,
   /// reference or boxing conversion, variance and array covariance included.
   /// </summary>
   /// <remarks>
   /// A type parameter destination holds each value that <see cref="CanHold"/> allows, as generic code can run with any
   /// such type argument. A dynamic destination holds any value, as object does. The types can come from different
   /// compilations, so their declarations and display names compare. The other conversions are those of
   /// <see cref="AssignTo"/>.
   /// </remarks>
   private static bool IsAssignableTo(ITypeSymbol source, ITypeSymbol destination, SearchContext context) =>
      destination is ITypeParameterSymbol parameter
         ? CanHold(source, parameter, context)
         : Holds(AssignTo(source, destination, ConstraintSearch.Start(context)), destination);

   /// <summary>
   /// Returns whether one of <paramref name="searches"/> holds once its conversions are checked, see
   /// <see cref="Resolve"/>.
   /// </summary>
   /// <remarks>
   /// Only a destination with type parameters gives a search conversions, so another destination needs no check.
   /// </remarks>
   private static bool Holds(IEnumerable<ConstraintSearch> searches, ITypeSymbol destination) =>
      ContainsTypeParameter(destination) ? searches.SelectMany(Resolve).Any() : searches.Any();

   /// <summary>
   /// Returns the searches in which a value of <paramref name="source"/> converts to <paramref name="destination"/>,
   /// see <see cref="IsAssignableTo(ITypeSymbol, ITypeSymbol, SearchContext)"/>, each with the type arguments that the
   /// type parameters in the destination take.
   /// </summary>
   /// <remarks>
   /// The value converts to a construction of one of its base types or interfaces, see <see cref="ConstructAs"/>. Each
   /// type parameter in the destination takes one type argument for all its places, so IPair&lt;int, string&gt;
   /// converts to no IPair&lt;T, T&gt;. An array converts as <see cref="ArrayAssignTo"/> says.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> AssignTo(ITypeSymbol source, ITypeSymbol destination, ConstraintSearch search)
   {
      if (destination is ITypeParameterSymbol parameter)
      {
         return source.IsRefLikeType
            ? Meet(source, parameter, search)
            : [search.Need(new Conversion(source, parameter, VarianceKind.Out))];
      }

      if (destination is { SpecialType: SpecialType.System_Object } or { TypeKind: TypeKind.Dynamic }
         || IsSameType(source, destination))
         return [search];

      if (source is IArrayTypeSymbol array)
         return ArrayAssignTo(array, destination, search);

      if (source is not INamedTypeSymbol named || destination is not INamedTypeSymbol target)
         return [];

      var supertypes = new List<INamedTypeSymbol>();
      for (var current = named; current is not null; current = current.BaseType)
         supertypes.Add(current);

      return supertypes.Concat(named.AllInterfaces).SelectMany(supertype => ConstructAs(supertype, target, search));
   }

   /// <summary>
   /// Returns the searches in which a value of the array type <paramref name="source"/> converts to
   /// <paramref name="destination"/>, see <see cref="AssignTo"/>.
   /// </summary>
   /// <remarks>
   /// An array converts to Array and the interfaces that it implements. It also converts to an array of the same rank,
   /// and a one-dimensional array to IList&lt;T&gt; and the interfaces that IList extends, when its element type converts
   /// to the other element type by an identity or reference conversion.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> ArrayAssignTo(IArrayTypeSymbol source, ITypeSymbol destination, ConstraintSearch search)
   {
      if (destination is IArrayTypeSymbol targetArray)
         return source.Rank == targetArray.Rank ? ElementAssignTo(source.ElementType, targetArray.ElementType, search) : [];

      if (destination is not INamedTypeSymbol target)
         return [];

      var baseTypes = new List<INamedTypeSymbol>();
      for (var current = source.BaseType; current is not null; current = current.BaseType)
         baseTypes.Add(current);

      return baseTypes.SelectMany(baseType => ConstructAs(baseType, target, search))
         .Concat(source.AllInterfaces.SelectMany(implemented => ConstructAs(implemented, target, search)
            .Concat(source.IsSZArray
               && IsSameSymbol(implemented, target)
               && implemented.TypeArguments is [var element] && IsSameType(element, source.ElementType)
               && target.TypeArguments is [var targetElement]
                  ? ElementAssignTo(source.ElementType, targetElement, search)
                  : [])));
   }

   /// <summary>
   /// Returns the searches in which an array's element type <paramref name="element"/> converts to
   /// <paramref name="targetElement"/> by an identity or reference conversion, see <see cref="ArrayAssignTo"/>.
   /// </summary>
   private static IEnumerable<ConstraintSearch> ElementAssignTo(ITypeSymbol element, ITypeSymbol targetElement, ConstraintSearch search)
   {
      // A type parameter of the source can be a type that converts to the target element, see MatchVariantArgument.
      element = Rebind(element, search);
      if (element is ITypeParameterSymbol)
         return [search];

      if (!ContainsTypeParameter(targetElement))
      {
         var context = search.Context;
         return MatchesArgument(element, targetElement, context) || (element.IsReferenceType && IsAssignableTo(element, targetElement, context))
            ? [search]
            : [];
      }

      var matched = MatchArgument(element, targetElement, search);
      return element.IsReferenceType ? matched.Concat(AssignTo(element, targetElement, search)) : matched;
   }

   /// <summary>
   /// Returns the searches in which <paramref name="source"/>, a construction of a generic type or a type without type
   /// parameters, converts to <paramref name="destination"/>, a construction of the same type, by its type arguments.
   /// </summary>
   /// <remarks>
   /// A type argument in a covariant position also converts to the destination's by a reference conversion, and one in
   /// a contravariant position from it. Each type parameter in the destination keeps one type argument across the type
   /// arguments, see <see cref="MatchArgument"/>.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> ConstructAs(INamedTypeSymbol source, INamedTypeSymbol destination, ConstraintSearch search)
   {
      if (!IsSameSymbol(source, destination) || source.TypeArguments.Length != destination.TypeArguments.Length)
         return [];

      var parameters = source.OriginalDefinition.TypeParameters;
      var matched = MatchContainers(source, destination, search);
      for (var index = 0; index < source.TypeArguments.Length; index++)
      {
         var (argument, expected, variance) = (source.TypeArguments[index], destination.TypeArguments[index], parameters[index].Variance);
         matched = matched.SelectMany(current => MatchVariantArgument(argument, expected, variance, current));
      }

      return matched;
   }

   /// <summary>
   /// Returns the searches in which a type argument of a source type matches the one of a destination type in a
   /// position of <paramref name="variance"/>, see <see cref="ConstructAs"/>.
   /// </summary>
   /// <remarks>
   /// An invariant position matches as <see cref="MatchArgument"/> does. In a variant position, a destination type argument
   /// without type parameters leaves the search as it is, so it matches once at most. One with type parameters in a
   /// contravariant position needs a conversion from it, which <see cref="Resolve"/> checks.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> MatchVariantArgument(ITypeSymbol argument, ITypeSymbol expected, VarianceKind variance, ConstraintSearch search)
   {
      // A type parameter of the source can be a type that converts by variance, so only an invariant position binds it.
      argument = Rebind(argument, search);
      if (variance != VarianceKind.None && argument is ITypeParameterSymbol)
         return [search];

      // An invariant position binds the source's type parameters, so each takes one type argument in every order.
      if (variance == VarianceKind.None)
         return MatchArgument(argument, expected, search);

      if (!ContainsTypeParameter(expected))
      {
         var context = search.Context;
         var converts = MatchesArgument(argument, expected, context)
            || (variance == VarianceKind.Out && argument.IsReferenceType && IsAssignableTo(argument, expected, context))
            || (variance == VarianceKind.In && expected.IsReferenceType && IsAssignableTo(expected, argument, context));
         return converts ? [search] : [];
      }

      var matched = MatchArgument(argument, expected, search);
      if (variance == VarianceKind.Out && argument.IsReferenceType)
         matched = matched.Concat(AssignTo(argument, expected, search));

      if (variance == VarianceKind.In && argument.IsReferenceType)
         matched = matched.Concat(expected is INamedTypeSymbol named ? UnifyInNamed(argument, named, search) : UnifyVariant(argument, expected, VarianceKind.In, search));

      return matched;
   }

   /// <summary>
   /// Returns whether a type argument of a source type matches the one of a destination type without variance, see
   /// <see cref="MatchArgument"/>.
   /// </summary>
   private static bool MatchesArgument(ITypeSymbol argument, ITypeSymbol expected, SearchContext context) =>
      Holds(MatchArgument(argument, expected, ConstraintSearch.Start(context)), expected);

   /// <summary>
   /// Returns the searches in which a type argument of a source type matches the one of a destination type without
   /// variance: the same type, or a type parameter on either side that the other meets, at any depth.
   /// </summary>
   /// <remarks>
   /// A type parameter of the destination meets the constraints with its type argument, see <see cref="Meet"/>, and
   /// keeps it in the search, so its other places need the same type argument. A type parameter of the source takes
   /// the destination's type argument in the same way, see <see cref="Equate"/>. A construction over a type parameter,
   /// such as Outer&lt;X&gt;.Inner, matches only a construction of the same type.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> MatchArgument(ITypeSymbol argument, ITypeSymbol expected, ConstraintSearch search)
   {
      argument = Rebind(argument, search);
      if (expected is ITypeParameterSymbol parameter)
         return Meet(argument, parameter, search);

      if (IsSameType(argument, expected))
         return [search];

      if (argument is ITypeParameterSymbol)
         return Equate(argument, expected, search, dereferences: 0);

      switch (argument, expected)
      {
         case (INamedTypeSymbol named, INamedTypeSymbol target) when IsSameSymbol(named, target) && named.TypeArguments.Length == target.TypeArguments.Length:
            var matched = MatchContainers(named, target, search);
            for (var index = 0; index < named.TypeArguments.Length; index++)
            {
               var (namedArgument, targetArgument) = (named.TypeArguments[index], target.TypeArguments[index]);
               matched = matched.SelectMany(current => MatchArgument(namedArgument, targetArgument, current));
            }

            return matched;
         case (IArrayTypeSymbol array, IArrayTypeSymbol target) when array.Rank == target.Rank:
            return MatchArgument(array.ElementType, target.ElementType, search);
         case (IPointerTypeSymbol pointer, IPointerTypeSymbol target):
            return MatchArgument(pointer.PointedAtType, target.PointedAtType, search);
         default:
            return [];
      }
   }

   /// <summary>
   /// Returns the searches in which the types that contain two constructions of one nested type match, see
   /// <see cref="MatchArgument"/>.
   /// </summary>
   /// <remarks>
   /// A containing type has no variance, so Outer&lt;int&gt;.IInner converts to no Outer&lt;string&gt;.IInner.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> MatchContainers(INamedTypeSymbol source, INamedTypeSymbol destination, ConstraintSearch search) =>
      (source.ContainingType, destination.ContainingType) switch
      {
         (null, null) => [search],
         ({ } sourceContainer, { } destinationContainer) => MatchArgument(sourceContainer, destinationContainer, search),
         _ => [],
      };

   /// <summary>
   /// No type argument for any type parameter, where each search of <see cref="Meet"/> starts.
   /// </summary>
   private static readonly Bindings NoBindings = ImmutableDictionary.Create<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);

   /// <summary>
   /// A state of the search for type arguments that meet every constraint, see <see cref="Meet"/>.
   /// </summary>
   /// <param name="Bindings">The type arguments that type parameters have.</param>
   /// <param name="Conversions">The conversions that the type arguments still need, see <see cref="Resolve"/>.</param>
   /// <param name="Context">The check that the search is part of.</param>
   private sealed record ConstraintSearch(Bindings Bindings, ImmutableList<Conversion> Conversions, SearchContext Context)
   {
      public static ConstraintSearch Start(SearchContext context) => new(NoBindings, [], context);

      /// <summary>The type parameters whose type argument is each type parameter, see <see cref="GetAliases"/>.</summary>
      public ImmutableDictionary<ITypeParameterSymbol, ImmutableList<ITypeParameterSymbol>> BoundTo { get; init; } =
         ImmutableDictionary.Create<ITypeParameterSymbol, ImmutableList<ITypeParameterSymbol>>(SymbolEqualityComparer.Default);

      public ConstraintSearch Bind(ITypeParameterSymbol parameter, ITypeSymbol argument) =>
         this with
         {
            Bindings = Bindings.Add(parameter, argument),
            BoundTo = argument is ITypeParameterSymbol target
               ? BoundTo.SetItem(target, BoundTo.GetValueOrDefault(target, []).Add(parameter))
               : BoundTo,
         };

      public ConstraintSearch Need(Conversion conversion) => this with { Conversions = Conversions.Add(conversion) };
   }

   /// <summary>
   /// The compilation, the cancellation, the step budget and the cache of one top-level check that a type converts to
   /// another, which every constraint search that the check starts shares.
   /// </summary>
   /// <param name="compilation">
   /// The compilation that builds the array types of <see cref="Substitute"/>: one that declares the type parameters of
   /// the destination, such as that of the code which holds the value.
   /// </param>
   /// <param name="cancellationToken">The token to cancel the check.</param>
   private sealed class SearchContext(Compilation compilation, CancellationToken cancellationToken)
   {
      private int _steps;

      public Compilation Compilation => compilation;

      /// <summary>The results of <see cref="GetConvertedTypes"/> for each type and depth.</summary>
      public Dictionary<(ITypeSymbol Type, int Depth), (List<ITypeSymbol> Types, List<ITypeSymbol> Unlisted)> ConvertedTypes { get; } =
         new(TypeAndDepthComparer.Instance);

      /// <summary>
      /// Returns whether the check can take another step of <see cref="Resolve"/>, at most <see cref="MaxSearchSteps"/>.
      /// </summary>
      /// <exception cref="OperationCanceledException">The token is canceled.</exception>
      public bool TryStep()
      {
         cancellationToken.ThrowIfCancellationRequested();
         if (_steps >= MaxSearchSteps)
            return false;

         _steps++;
         return true;
      }
   }

   private sealed class TypeAndDepthComparer : IEqualityComparer<(ITypeSymbol Type, int Depth)>
   {
      public static TypeAndDepthComparer Instance { get; } = new();

      public bool Equals((ITypeSymbol Type, int Depth) x, (ITypeSymbol Type, int Depth) y) =>
         x.Depth == y.Depth && SymbolEqualityComparer.Default.Equals(x.Type, y.Type);

      public int GetHashCode((ITypeSymbol Type, int Depth) obj) =>
         HashCode.Combine(SymbolEqualityComparer.Default.GetHashCode(obj.Type), obj.Depth);
   }

   /// <summary>
   /// The number of steps of <see cref="Resolve"/> after which a check holds, see <see cref="SearchContext.TryStep"/>.
   /// </summary>
   /// <remarks>
   /// The three type parameter test of OutgoingCallsParityTests reaches it, and the permutation test there stays under it
   /// in every constraint order, see <see cref="CanonicalOrder"/>.
   /// </remarks>
   private const int MaxSearchSteps = 20_000;

   /// <summary>
   /// A conversion that a search needs: from <paramref name="Source"/> to <paramref name="Target"/> for
   /// <see cref="VarianceKind.Out"/>, and from the target to the source for <see cref="VarianceKind.In"/>.
   /// </summary>
   /// <param name="Source">A type without type parameters of the search.</param>
   /// <param name="Target">A type that can hold type parameters of the search.</param>
   /// <param name="Direction">The direction of the conversion.</param>
   /// <param name="Deferred">
   /// Whether the search only checks the conversion once another conversion or a constraint gives the target every type
   /// argument, as some types that the source converts to cannot be listed, see <see cref="Resolve"/>.
   /// </param>
   private readonly record struct Conversion(ITypeSymbol Source, ITypeSymbol Target, VarianceKind Direction, bool Deferred = false);

   /// <summary>
   /// Returns whether <paramref name="type"/> meets the constraints of <paramref name="parameter"/> for some type
   /// arguments of the other type parameters, see <see cref="Meet"/>.
   /// </summary>
   private static bool MeetsConstraints(ITypeSymbol type, ITypeParameterSymbol parameter, SearchContext context) =>
      Meet(type, parameter, ConstraintSearch.Start(context)).SelectMany(Resolve).Any();

   /// <summary>
   /// Returns the searches in which <paramref name="first"/> and <paramref name="second"/>, two type arguments for one
   /// type parameter, are the same type.
   /// </summary>
   /// <param name="first">A type argument.</param>
   /// <param name="second">The other type argument.</param>
   /// <param name="search">The search so far.</param>
   /// <param name="dereferences">The number of type arguments of the search that led to the types.</param>
   /// <remarks>
   /// A type parameter that either holds takes a type argument here, see <see cref="Meet"/>, as for U of
   /// ImplL&lt;U&gt; : IPair&lt;List&lt;U&gt;, List&lt;int&gt;&gt;, so List&lt;U&gt; and List&lt;int&gt; are the same type with int for U. A type
   /// parameter takes no type argument that holds it, and two type parameters share one only when their constraints let
   /// them, see <see cref="CanJoin"/>. A chain of type arguments longer than the search has type arguments
   /// is a cycle, through which the types count as the same.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> Equate(ITypeSymbol first, ITypeSymbol second, ConstraintSearch search, int dereferences)
   {
      if (IsSameType(first, second))
         return [search];

      if (!ContainsTypeParameter(first) && !ContainsTypeParameter(second))
         return [];

      if (first is ITypeParameterSymbol firstParameter && search.Bindings.TryGetValue(firstParameter, out var firstArgument))
         return dereferences < search.Bindings.Count ? Equate(firstArgument, second, search, dereferences + 1) : [search];

      if (second is ITypeParameterSymbol secondParameter && search.Bindings.TryGetValue(secondParameter, out var secondArgument))
         return dereferences < search.Bindings.Count ? Equate(first, secondArgument, search, dereferences + 1) : [search];

      switch (first, second)
      {
         case (ITypeParameterSymbol parameter, ITypeParameterSymbol other):
            return CanJoin(parameter, other, search) ? [search.Bind(parameter, other)] : [];
         case (ITypeParameterSymbol parameter, _):
            return Occurs(parameter, second, search, dereferences) ? [] : Meet(second, parameter, search);
         case (_, ITypeParameterSymbol parameter):
            return Occurs(parameter, first, search, dereferences) ? [] : Meet(first, parameter, search);
         case (INamedTypeSymbol named, INamedTypeSymbol other) when IsSameSymbol(named, other) && named.TypeArguments.Length == other.TypeArguments.Length:
            IEnumerable<ConstraintSearch> equated = (named.ContainingType, other.ContainingType) switch
            {
               (null, null) => [search],
               ({ } container, { } otherContainer) => Equate(container, otherContainer, search, dereferences),
               _ => [],
            };
            for (var index = 0; index < named.TypeArguments.Length; index++)
            {
               var (argument, otherArgument) = (named.TypeArguments[index], other.TypeArguments[index]);
               equated = equated.SelectMany(current => Equate(argument, otherArgument, current, dereferences));
            }

            return equated;
         case (IArrayTypeSymbol array, IArrayTypeSymbol other) when array.Rank == other.Rank:
            return Equate(array.ElementType, other.ElementType, search, dereferences);
         case (IPointerTypeSymbol pointer, IPointerTypeSymbol other):
            return Equate(pointer.PointedAtType, other.PointedAtType, search, dereferences);
         default:
            return [];
      }
   }

   /// <summary>
   /// Returns whether <paramref name="type"/> holds <paramref name="parameter"/>, directly or through the type arguments
   /// of the search, see <see cref="Equate"/>.
   /// </summary>
   private static bool Occurs(ITypeParameterSymbol parameter, ITypeSymbol type, ConstraintSearch search, int dereferences) =>
      GetTypeParameters(type).Any(held => SymbolEqualityComparer.Default.Equals(held, parameter)
         || (dereferences < search.Bindings.Count
            && search.Bindings.TryGetValue(held, out var argument)
            && Occurs(parameter, argument, search, dereferences + 1)));

   /// <summary>
   /// Returns whether one type argument can be shared by <paramref name="parameter"/>, <paramref name="other"/> and the
   /// type parameters whose chain of type arguments ends at either, see <see cref="CanShareTypeArgument"/>.
   /// </summary>
   /// <remarks>
   /// Every pair is checked, so the answer does not depend on which type parameter took the other as its type argument.
   /// </remarks>
   private static bool CanJoin(ITypeParameterSymbol parameter, ITypeParameterSymbol other, ConstraintSearch search)
   {
      var others = GetAliases(other, search).Prepend(other).ToList();
      return GetAliases(parameter, search).Prepend(parameter).All(joined => others.All(candidate => CanShareTypeArgument(joined, candidate)));
   }

   /// <summary>
   /// Returns whether one type argument can meet the class, struct and unmanaged constraints of both type parameters.
   /// </summary>
   /// <remarks>
   /// A value type meets no class constraint and no constraint type that is a class other than ValueType or Enum.
   /// </remarks>
   private static bool CanShareTypeArgument(ITypeParameterSymbol parameter, ITypeParameterSymbol other)
   {
      return !(NeedsValueType(parameter) && NeedsReferenceType(other)) && !(NeedsValueType(other) && NeedsReferenceType(parameter));

      static bool NeedsValueType(ITypeParameterSymbol parameter) => parameter.HasValueTypeConstraint || parameter.HasUnmanagedTypeConstraint;

      static bool NeedsReferenceType(ITypeParameterSymbol parameter) =>
         parameter.HasReferenceTypeConstraint
         || parameter.ConstraintTypes.Any(constraint => constraint is { TypeKind: TypeKind.Class, SpecialType: not (SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum) });
   }

   /// <summary>
   /// Returns <paramref name="type"/> with each type parameter that has a type argument in <paramref name="search"/>
   /// replaced by it, see <see cref="Equate"/>.
   /// </summary>
   /// <remarks>
   /// A type parameter without a type argument stays, so it still matches any type where the search compares it.
   /// </remarks>
   private static ITypeSymbol Rebind(ITypeSymbol type, ConstraintSearch search, int dereferences = 0)
   {
      if (search.Bindings.IsEmpty || dereferences > search.Bindings.Count || !GetTypeParameters(type).Any(search.Bindings.ContainsKey))
         return type;

      switch (type)
      {
         case ITypeParameterSymbol parameter:
            return search.Bindings.TryGetValue(parameter, out var argument) ? Rebind(argument, search, dereferences + 1) : parameter;
         case IArrayTypeSymbol array:
            return search.Context.Compilation.CreateArrayTypeSymbol(Rebind(array.ElementType, search, dereferences), array.Rank);
         case INamedTypeSymbol named:
            var definition = named.ConstructedFrom;
            if (named.ContainingType is { } container
               && Rebind(container, search, dereferences) is INamedTypeSymbol reboundContainer
               && !ReferenceEquals(reboundContainer, container))
            {
               if (reboundContainer.GetTypeMembers(named.Name, named.Arity).FirstOrDefault(member => IsSameSymbol(member, named)) is not { } member)
                  return type;

               definition = member;
            }

            return named.TypeArguments.IsEmpty
               ? definition
               : definition.Construct([.. named.TypeArguments.Select(typeArgument => Rebind(typeArgument, search, dereferences))]);
         default:
            return type;
      }
   }

   /// <summary>
   /// Returns the searches in which <paramref name="type"/>, as the type argument of <paramref name="parameter"/>, meets
   /// every constraint of the parameter that binds type arguments, each with the conversions that the others need.
   /// </summary>
   /// <param name="type">The type argument for the parameter.</param>
   /// <param name="parameter">The type parameter.</param>
   /// <param name="search">The search so far.</param>
   /// <remarks>
   /// The type meets the parameter's class, struct, unmanaged and new() constraints, whether it allows a ref struct, and
   /// each constraint type. A parameter that has a type argument already meets only that type. A type parameter as type
   /// becomes the parameter's type argument when their constraints can share one, see <see cref="CanJoin"/>,
   /// so the parameter meets its constraints once the chain of type arguments ends at a type.
   /// <para>
   /// Each constraint type that is no type parameter is checked by <see cref="MeetConstraintType"/>, which binds the type
   /// parameters in it. A constraint that is a type parameter Y needs a conversion from the type to Y's type argument,
   /// which <see cref="Resolve"/> checks once the other constraints have bound Y. Every type parameter keeps one type
   /// argument through the whole search, so X : Y, Y : IComparable&lt;X&gt; asks Y's type argument for an IComparable
   /// of X's type argument.
   /// </para>
   /// </remarks>
   private static IEnumerable<ConstraintSearch> Meet(ITypeSymbol type, ITypeParameterSymbol parameter, ConstraintSearch search)
   {
      type = WithoutDynamic(Rebind(type, search), search.Context.Compilation);

      // This also ends the search on a constraint cycle, a compile error that the search can still meet.
      if (search.Bindings.TryGetValue(parameter, out var argument))
         return Equate(argument, type, search, dereferences: 0);

      if (type is ITypeParameterSymbol typeParameter)
      {
         return SymbolEqualityComparer.Default.Equals(typeParameter, parameter) ? [search]
            : CanJoin(parameter, typeParameter, search) ? [search.Bind(parameter, typeParameter)]
            : [];
      }

      // Equate checks the same, so a type argument that holds its parameter fails in every order of type arguments.
      if (Occurs(parameter, type, search, dereferences: 0))
         return [];

      // The type parameters whose type argument is the parameter, directly or through others, take the type too.
      IEnumerable<ConstraintSearch> met = [search.Bind(parameter, type)];
      foreach (var constrained in GetAliases(parameter, search).Prepend(parameter))
         met = met.SelectMany(current => MeetOwnConstraints(type, constrained, current));

      return met;
   }

   /// <summary>
   /// Returns the searches in which <paramref name="type"/> meets the constraints of <paramref name="parameter"/>, see
   /// <see cref="Meet"/>, without binding the parameter.
   /// </summary>
   private static IEnumerable<ConstraintSearch> MeetOwnConstraints(ITypeSymbol type, ITypeParameterSymbol parameter, ConstraintSearch search)
   {
      var isNullable = type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
      if ((parameter.HasReferenceTypeConstraint && !type.IsReferenceType)
         || (parameter.HasValueTypeConstraint && (!type.IsValueType || isNullable))
         || (parameter.HasUnmanagedTypeConstraint && (isNullable || !CanBeUnmanaged(type, search.Context)))
         || (parameter.HasConstructorConstraint && !HasPublicParameterlessConstructor(type))
         || (type.IsRefLikeType && !parameter.AllowsRefLikeType))
         return [];

      var constraints = parameter.ConstraintTypes.Order(CanonicalOrder.Instance).ToList();
      foreach (var constraint in constraints.OfType<ITypeParameterSymbol>())
         search = search.Need(new Conversion(type, constraint, VarianceKind.Out));

      IEnumerable<ConstraintSearch> met = [search];
      foreach (var constraint in constraints.Where(constraint => constraint is not ITypeParameterSymbol))
         met = met.SelectMany(current => MeetConstraintType(type, constraint, current));

      return met;
   }

   /// <summary>
   /// Returns the type parameters other than <paramref name="parameter"/> whose chain of type arguments in
   /// <paramref name="search"/> ends at it, in <see cref="CanonicalOrder"/>.
   /// </summary>
   private static List<ITypeParameterSymbol> GetAliases(ITypeParameterSymbol parameter, ConstraintSearch search)
   {
      // A bound parameter ends no chain, as each chain follows a parameter's type argument.
      if (search.BoundTo.IsEmpty || search.Bindings.ContainsKey(parameter))
         return [];

      var aliases = new List<ITypeParameterSymbol>();
      var seen = new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default) { parameter };
      var pending = new Stack<ITypeParameterSymbol>([parameter]);
      while (pending.TryPop(out var current))
      {
         foreach (var alias in search.BoundTo.GetValueOrDefault(current, []).Where(seen.Add))
         {
            aliases.Add(alias);
            pending.Push(alias);
         }
      }

      return [.. aliases.Order<ITypeParameterSymbol>(CanonicalOrder.Instance)];
   }

   /// <summary>
   /// Returns the searches that grow from <paramref name="search"/> until it needs no conversion that can still fail.
   /// </summary>
   /// <remarks>
   /// A conversion whose target has every type argument at the end of each chain of type arguments is checked, see
   /// <see cref="SubstituteChains"/> and <see cref="Converts"/>. When none has, an out conversion gives its target each
   /// type that the source converts to, see <see cref="PickExpansion"/> for which conversion. A target whose chain ends at
   /// a type parameter that <see cref="CanBePinned"/> accepts takes the types of <see cref="GetConvertedTypes"/>, and any
   /// other target only the types of <see cref="GetHoldingTypes"/>. When a type left out of that list can meet the
   /// constraints of that type parameter and of each one whose chain ends at it, see <see cref="CanMeetConstraints"/>
   /// and <see cref="GetAliases"/>, the search also
   /// continues with the conversion deferred, see <see cref="Conversion"/>. An in conversion or a deferred conversion
   /// whose target never gets every type argument holds, as a type that converts to its source can come from any code.
   /// Once the check runs out of steps, each search holds as it is, so the check lists the type, see
   /// <see cref="SearchContext.TryStep"/>.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> Resolve(ConstraintSearch search)
   {
      if (!search.Context.TryStep())
         return [search];

      var conversions = search.Conversions;
      for (var index = 0; index < conversions.Count; index++)
      {
         if (SubstituteChains(conversions[index].Target, search) is { } target)
         {
            return Converts(conversions[index], target, search.Context)
               ? Resolve(search with { Conversions = conversions.RemoveAt(index) })
               : [];
         }
      }

      if (PickExpansion(search) is not { } expanded)
         return [search];

      var rest = search with { Conversions = conversions.Remove(expanded) };
      if (Rebind(expanded.Target, search) is not ITypeParameterSymbol targetParameter || !CanBePinned(targetParameter, rest))
         return Expand(GetHoldingTypes(expanded.Source));

      var (candidates, unlisted) = GetConvertedTypes(expanded.Source, depth: 0, search.Context);
      var constrained = GetAliases(targetParameter, rest).Prepend(targetParameter).ToList();
      if (unlisted.All(family => !constrained.All(parameter => CanMeetConstraints(family, parameter))))
         return Expand(candidates);

      var deferred = search with { Conversions = conversions.Replace(expanded, expanded with { Deferred = true }) };
      return Expand(candidates).Concat(new[] { deferred }.SelectMany(Resolve));

      IEnumerable<ConstraintSearch> Expand(IEnumerable<ITypeSymbol> types) =>
         types.SelectMany(type => UnifyHeld(expanded.Source, type, expanded.Target, rest)).SelectMany(Resolve);
   }

   /// <summary>
   /// Returns whether a constraint that <paramref name="search"/> has still to meet can need a type argument for
   /// <paramref name="target"/> that a variant conversion reaches.
   /// </summary>
   /// <remarks>
   /// Such a constraint holds the target where a type that converts to more types meets it more easily: in an invariant
   /// position, in a variant position whose conversion goes the target's way, or as a type parameter constraint. It is
   /// another conversion's target, or a constraint of a type parameter without a type argument that a target leads to
   /// through constraints. Any other constraint the source's own type meets whenever a type that it converts to does,
   /// see <see cref="GetHoldingTypes"/>.
   /// </remarks>
   private static bool CanBePinned(ITypeParameterSymbol target, ConstraintSearch search)
   {
      var targets = search.Conversions.Select(conversion => (Target: Rebind(conversion.Target, search), conversion.Direction)).ToList();
      if (targets.Any(conversion => IsPinnedIn(conversion.Target, target, conversion.Direction != VarianceKind.In)))
         return true;

      // A type parameter whose chain of type arguments ends at another one, see GetAliases, constrains that one.
      var pending = new Stack<ITypeParameterSymbol>(targets.SelectMany(conversion => GetTypeParameters(conversion.Target)).Prepend(target));
      var seen = new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default);
      while (pending.TryPop(out var parameter))
      {
         if (Rebind(parameter, search) is not ITypeParameterSymbol || !seen.Add(parameter))
            continue;

         foreach (var alias in GetAliases(parameter, search))
            pending.Push(alias);

         foreach (var constraint in parameter.ConstraintTypes.Select(constraint => Rebind(constraint, search)))
         {
            if (IsPinnedIn(constraint, target, positive: true))
               return true;

            foreach (var held in GetTypeParameters(constraint))
               pending.Push(held);
         }
      }

      return false;
   }

   /// <summary>
   /// Returns whether <paramref name="type"/> holds <paramref name="target"/> in an invariant position, or in a variant
   /// position whose conversion widens the target when <paramref name="positive"/>, see <see cref="CanBePinned"/>.
   /// </summary>
   private static bool IsPinnedIn(ITypeSymbol type, ITypeParameterSymbol target, bool positive) => type switch
   {
      ITypeParameterSymbol parameter => positive && SymbolEqualityComparer.Default.Equals(parameter, target),
      IArrayTypeSymbol array => Holds(array.ElementType, target),
      IPointerTypeSymbol pointer => Holds(pointer.PointedAtType, target),
      INamedTypeSymbol named => (named.ContainingType is { } container && Holds(container, target))
         || Enumerable.Range(0, named.TypeArguments.Length).Any(index => named.OriginalDefinition.TypeParameters[index].Variance switch
         {
            VarianceKind.Out => IsPinnedIn(named.TypeArguments[index], target, positive),
            VarianceKind.In => IsPinnedIn(named.TypeArguments[index], target, !positive),
            _ => Holds(named.TypeArguments[index], target),
         }),
      _ => false,
   };

   private static bool Holds(ITypeSymbol type, ITypeParameterSymbol target) =>
      GetTypeParameters(type).Contains(target, SymbolEqualityComparer.Default);

   /// <summary>
   /// Returns whether some construction of the generic type of <paramref name="family"/> can meet the constraints of
   /// <paramref name="parameter"/> that its type arguments do not decide, see <see cref="GetConvertedTypes"/>.
   /// </summary>
   /// <remarks>
   /// A construction is an interface, a delegate or an array, the types with variant conversions, so it meets no struct,
   /// unmanaged or new() constraint. It meets a constraint type only when the family, a base type or an interface of the
   /// family has the constraint type's generic type. A type parameter can meet any constraints.
   /// </remarks>
   private static bool CanMeetConstraints(ITypeSymbol family, ITypeParameterSymbol parameter)
   {
      if (family is ITypeParameterSymbol)
         return true;

      if (parameter.HasValueTypeConstraint || parameter.HasUnmanagedTypeConstraint || parameter.HasConstructorConstraint)
         return false;

      List<INamedTypeSymbol> supertypes = family is INamedTypeSymbol named ? [named, .. named.AllInterfaces] : [.. family.AllInterfaces];
      for (var current = family.BaseType; current is not null; current = current.BaseType)
         supertypes.Add(current);

      return parameter.ConstraintTypes.All(constraint => constraint is ITypeParameterSymbol
         || constraint.SpecialType == SpecialType.System_Object
         || supertypes.Any(supertype => IsSameSymbol(supertype, constraint)));
   }

   /// <summary>
   /// Returns the types that a value of <paramref name="type"/> converts to by an identity, reference or boxing
   /// conversion, variance included.
   /// </summary>
   /// <param name="type">The source type.</param>
   /// <param name="depth">The number of type arguments that led to the type.</param>
   /// <returns>
   /// The types, and the types whose conversions they leave out, as constructions of the same generic type or arrays.
   /// The conversions of a type parameter are left out, those of an array of reference types by array covariance, and
   /// those of a variant type whose in position holds a type that other types derive from. So are the conversions past
   /// <see cref="MaxConversionDepth"/> nested type arguments, or past <see cref="MaxConvertedTypes"/> types.
   /// </returns>
   /// <remarks>
   /// The types are those of <see cref="GetHoldingTypes"/>, with each type argument in an out position replaced by each
   /// type that it converts to. A value type argument has no variant conversion, and neither has a sealed class in an in
   /// position.
   /// </remarks>
   private static (List<ITypeSymbol> Types, List<ITypeSymbol> Unlisted) GetConvertedTypes(ITypeSymbol type, int depth, SearchContext context)
   {
      if (context.ConvertedTypes.TryGetValue((type, depth), out var known))
         return known;

      var converted = new List<ITypeSymbol>();
      List<ITypeSymbol> unlisted = type is ITypeParameterSymbol or IArrayTypeSymbol { ElementType.IsValueType: false } ? [type] : [];
      foreach (var holding in GetHoldingTypes(type))
      {
         Add(holding);
         if (holding is not INamedTypeSymbol named || named.OriginalDefinition.TypeParameters.All(parameter => parameter.Variance == VarianceKind.None))
            continue;

         if (depth >= MaxConversionDepth)
         {
            unlisted.Add(named);
            continue;
         }

         var choices = new List<List<ITypeSymbol>>();
         var complete = true;
         for (var index = 0; index < named.TypeArguments.Length; index++)
         {
            var argument = named.TypeArguments[index];
            var variance = named.OriginalDefinition.TypeParameters[index].Variance;
            if (variance == VarianceKind.None || argument.IsValueType)
            {
               choices.Add([argument]);
            }
            else if (variance == VarianceKind.Out && argument is not ITypeParameterSymbol)
            {
               var (inner, innerUnlisted) = GetConvertedTypes(argument, depth + 1, context);
               complete &= innerUnlisted.Count == 0;
               choices.Add(inner);
            }
            else
            {
               complete &= variance == VarianceKind.In && argument is INamedTypeSymbol { TypeKind: TypeKind.Class, IsSealed: true };
               choices.Add([argument]);
            }
         }

         if (!complete)
            unlisted.Add(named);

         if (!FitsCombinations(choices, MaxConvertedTypes - converted.Count))
         {
            unlisted.Add(named);
            continue;
         }

         IEnumerable<ImmutableList<ITypeSymbol>> combinations = [[]];
         foreach (var choice in choices)
            combinations = combinations.SelectMany(combination => choice.Select(combination.Add));

         foreach (var combination in combinations)
            Add(named.ConstructedFrom.Construct([.. combination]));
      }

      return context.ConvertedTypes[(type, depth)] = (converted, unlisted);

      void Add(ITypeSymbol candidate)
      {
         if (!converted.Any(known => IsSameType(known, candidate)))
            converted.Add(candidate);
      }
   }

   /// <summary>
   /// Returns whether the combinations of one type from each of <paramref name="choices"/> number at most
   /// <paramref name="room"/>.
   /// </summary>
   private static bool FitsCombinations(List<List<ITypeSymbol>> choices, int room)
   {
      // Returning at the first product past the room keeps the count far inside the range of a long.
      long count = 1;
      foreach (var choice in choices)
      {
         count *= choice.Count;
         if (count > room)
            return false;
      }

      return true;
   }

   /// <summary>The depth of type arguments up to which <see cref="GetConvertedTypes"/> lists conversions.</summary>
   private const int MaxConversionDepth = 3;

   /// <summary>The number of types up to which <see cref="GetConvertedTypes"/> lists conversions.</summary>
   private const int MaxConvertedTypes = 256;

   /// <summary>
   /// Returns whether the types of <paramref name="conversion"/>, with <paramref name="target"/> as its target, convert.
   /// </summary>
   /// <remarks>
   /// An out conversion is an identity, reference or boxing conversion, variance and array covariance included, and a
   /// ref struct converts only to an interface. An in conversion is an identity or reference conversion.
   /// </remarks>
   private static bool Converts(Conversion conversion, ITypeSymbol target, SearchContext context)
   {
      var (from, to) = conversion.Direction == VarianceKind.In ? (target, conversion.Source) : (conversion.Source, target);
      if (from is ITypeParameterSymbol || to is ITypeParameterSymbol)
         return MatchesArgument(from, to, context) || IsAssignableTo(from, to, context);

      if (conversion.Direction == VarianceKind.In && !from.IsReferenceType)
         return IsSameType(from, to);

      return from.IsRefLikeType
         ? IsSameType(from, to) || (to.TypeKind == TypeKind.Interface && IsAssignableTo(from, to, context))
         : IsAssignableTo(from, to, context);
   }

   /// <summary>
   /// Returns the out conversion of <paramref name="search"/> to give a target from its source, or null when it has none.
   /// </summary>
   /// <remarks>
   /// It prefers a target type parameter that no constraint type of another target type parameter holds, as such a
   /// constraint binds the parameter without a try of each type that the source converts to. It skips a deferred
   /// conversion, and among equals takes the first in <see cref="CanonicalOrder"/>.
   /// </remarks>
   private static Conversion? PickExpansion(ConstraintSearch search)
   {
      var outward = search.Conversions
         .Where(conversion => conversion.Direction != VarianceKind.In && !conversion.Deferred)
         .OrderBy(conversion => conversion.Target, CanonicalOrder.Instance)
         .ThenBy(conversion => conversion.Source, CanonicalOrder.Instance)
         .ToList();
      if (outward.Count == 0)
         return null;

      var boundElsewhere = outward
         .Select(conversion => conversion.Target)
         .OfType<ITypeParameterSymbol>()
         .SelectMany(target => target.ConstraintTypes.Where(constraint => constraint is not ITypeParameterSymbol))
         .SelectMany(GetTypeParameters)
         .ToHashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default);
      var free = outward.FindIndex(conversion => conversion.Target is ITypeParameterSymbol target && !boundElsewhere.Contains(target));
      var shaped = outward.FindIndex(conversion => conversion.Target is not ITypeParameterSymbol);
      return outward[free >= 0 ? free : Math.Max(shaped, 0)];
   }

   /// <summary>
   /// Orders types independently of the order constraints are written in: type parameters first, by their place in the
   /// declaration, then other types by their full name.
   /// </summary>
   /// <remarks>
   /// <see cref="Meet"/> takes constraint types, and <see cref="PickExpansion"/> conversions, in this order. So the search
   /// takes the same steps for any order of the same constraints, and its step budget cuts every order alike, see
   /// <see cref="MaxSearchSteps"/>.
   /// </remarks>
   private sealed class CanonicalOrder : IComparer<ITypeSymbol>
   {
      public static CanonicalOrder Instance { get; } = new();

      public int Compare(ITypeSymbol? x, ITypeSymbol? y) => (x, y) switch
      {
         (ITypeParameterSymbol left, ITypeParameterSymbol right) => ComparePlaces(left, right),
         (ITypeParameterSymbol, _) => -1,
         (_, ITypeParameterSymbol) => 1,
         _ => string.CompareOrdinal(FullName(x), FullName(y)),
      };

      // Nested types number their type parameters from 0 each, so the name and the declaring symbol break such ties.
      private static int ComparePlaces(ITypeParameterSymbol left, ITypeParameterSymbol right) =>
         (left.TypeParameterKind, left.Ordinal).CompareTo((right.TypeParameterKind, right.Ordinal)) is not 0 and var byPlace
            ? byPlace
            : string.CompareOrdinal(left.Name, right.Name) is not 0 and var byName
               ? byName
               : string.CompareOrdinal(left.ContainingSymbol?.ToDisplayString(), right.ContainingSymbol?.ToDisplayString());

      private static string? FullName(ITypeSymbol? type) => type?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
   }

   /// <summary>
   /// Returns the type parameters that <paramref name="type"/> holds, at any depth.
   /// </summary>
   private static IEnumerable<ITypeParameterSymbol> GetTypeParameters(ITypeSymbol type) => type switch
   {
      ITypeParameterSymbol parameter => [parameter],
      IArrayTypeSymbol array => GetTypeParameters(array.ElementType),
      IPointerTypeSymbol pointer => GetTypeParameters(pointer.PointedAtType),
      INamedTypeSymbol named => named.TypeArguments.SelectMany(GetTypeParameters)
         .Concat(named.ContainingType is { } container ? GetTypeParameters(container) : []),
      _ => [],
   };

   /// <summary>
   /// Returns whether a value of <paramref name="type"/> can be held as <paramref name="parameter"/>.
   /// </summary>
   /// <remarks>
   /// The value converts to a type argument for the parameter that meets every constraint, see <see cref="Resolve"/>. So
   /// a class without a public parameterless constructor is held through a base class that has one, and a struct is
   /// held under a class constraint through an interface that it boxes to. A ref struct converts to no other type.
   /// </remarks>
   private static bool CanHold(ITypeSymbol type, ITypeParameterSymbol parameter, SearchContext context) =>
      (type.IsRefLikeType
         ? Meet(type, parameter, ConstraintSearch.Start(context))
         : [ConstraintSearch.Start(context).Need(new Conversion(type, parameter, VarianceKind.Out))])
      .SelectMany(Resolve)
      .Any();

   /// <summary>
   /// Returns the types that a value of <paramref name="type"/> converts to without variance: those of
   /// <see cref="GetMatchedTypes"/>, and object when the type is no ref struct.
   /// </summary>
   private static IEnumerable<ITypeSymbol> GetHoldingTypes(ITypeSymbol type) =>
      type.IsRefLikeType || FindObject(type) is not { } objectType ? GetMatchedTypes(type) : GetMatchedTypes(type).Append(objectType);

   /// <summary>
   /// Returns object, from the compilation of <paramref name="type"/> or one that it refers to.
   /// </summary>
   /// <returns>The type, or null when none of these assemblies declares it.</returns>
   private static ITypeSymbol? FindObject(ITypeSymbol type)
   {
      for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
      {
         if (current.SpecialType == SpecialType.System_Object)
            return current;
      }

      // An interface has no base type, so object comes from an assembly.
      return type.ContainingAssembly is { } assembly ? ObjectTypes.GetValue(assembly, FindDeclaredObject).Value : null;

      static StrongBox<ITypeSymbol?> FindDeclaredObject(IAssemblySymbol assembly) =>
         new(assembly.Modules
            .SelectMany(module => module.ReferencedAssemblySymbols)
            .Prepend(assembly)
            .Select(candidate => candidate.GetTypeByMetadataName("System.Object"))
            .FirstOrDefault(found => found is not null));
   }

   private static readonly ConditionalWeakTable<IAssemblySymbol, StrongBox<ITypeSymbol?>> ObjectTypes = new();

   /// <summary>
   /// Returns the searches in which <paramref name="type"/>, as a type argument, meets <paramref name="constraint"/>, a
   /// constraint type of its type parameter that is no type parameter, see <see cref="Meet"/>.
   /// </summary>
   /// <remarks>
   /// Each type parameter in the constraint takes its type argument, so IComparable&lt;T&gt; asks for an IComparable of
   /// T's type argument. A constraint that <see cref="SubstituteChains"/> cannot build is compared by its shape with the types
   /// that the type matches, see <see cref="Unify"/>. So an enum, which implements only the interfaces of Enum, meets no
   /// IEquatable&lt;U&gt;.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> MeetConstraintType(ITypeSymbol type, ITypeSymbol constraint, ConstraintSearch search)
   {
      if (SubstituteChains(constraint, search) is { } substituted)
         return IsAssignableTo(type, substituted, search.Context) ? [search] : [];

      return GetMatchedTypes(type).SelectMany(matched => UnifyHeld(type, matched, constraint, search));
   }

   /// <summary>
   /// Returns the searches in which a value of <paramref name="type"/> converts to <paramref name="expected"/> through
   /// <paramref name="held"/>, a type that <see cref="GetHoldingTypes"/> returns for it, see <see cref="Unify"/>.
   /// </summary>
   /// <remarks>
   /// An array of reference types also converts to an array of the same rank, and a one-dimensional one to the
   /// interfaces over its element type, such as IList&lt;T&gt;, for each type that its element type converts to. So its
   /// element type there needs a conversion, as in a covariant position.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> UnifyHeld(ITypeSymbol type, ITypeSymbol held, ITypeSymbol expected, ConstraintSearch search)
   {
      if (type is not IArrayTypeSymbol { ElementType.IsReferenceType: true } array)
         return Unify(held, expected, search);

      var expectedElement = (held, expected) switch
      {
         (IArrayTypeSymbol, IArrayTypeSymbol target) when target.Rank == array.Rank => target.ElementType,
         (INamedTypeSymbol { TypeArguments: [var element] } named, INamedTypeSymbol { TypeArguments: [var targetElement] } target)
            when array.IsSZArray && IsSameType(element, array.ElementType) && IsSameSymbol(named, target) => targetElement,
         _ => null,
      };
      return expectedElement is null
         ? Unify(held, expected, search)
         : UnifyVariant(array.ElementType, expectedElement, VarianceKind.Out, search);
   }

   /// <summary>
   /// Returns the searches in which <paramref name="actual"/> can be <paramref name="expected"/>, each with the type
   /// arguments that the type parameters in the expected type take.
   /// </summary>
   /// <remarks>
   /// A type parameter in the expected type takes the type in its place in the actual type, see <see cref="Meet"/>. A type
   /// parameter in the actual type matches any type. A type argument in a variant position is compared by
   /// <see cref="UnifyVariant"/>.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> Unify(ITypeSymbol actual, ITypeSymbol expected, ConstraintSearch search)
   {
      actual = Rebind(actual, search);
      if (actual is ITypeParameterSymbol)
         return [search];

      switch (expected)
      {
         case ITypeParameterSymbol parameter:
            return Meet(actual, parameter, search);
         case IArrayTypeSymbol array:
            return actual is IArrayTypeSymbol actualArray && actualArray.Rank == array.Rank
               ? Unify(actualArray.ElementType, array.ElementType, search)
               : [];
         case IPointerTypeSymbol pointer:
            return actual is IPointerTypeSymbol actualPointer ? Unify(actualPointer.PointedAtType, pointer.PointedAtType, search) : [];
         case INamedTypeSymbol named when actual is INamedTypeSymbol actualNamed
            && IsSameSymbol(actualNamed, named)
            && actualNamed.TypeArguments.Length == named.TypeArguments.Length:
            IEnumerable<ConstraintSearch> unified = (actualNamed.ContainingType, named.ContainingType) switch
            {
               (null, null) => [search],
               ({ } actualContainer, { } container) => Unify(actualContainer, container, search),
               _ => [],
            };
            for (var index = 0; index < named.TypeArguments.Length; index++)
            {
               var (argument, expectedArgument) = (actualNamed.TypeArguments[index], named.TypeArguments[index]);
               var variance = named.OriginalDefinition.TypeParameters[index].Variance;
               unified = unified.SelectMany(current => variance == VarianceKind.None
                  ? Unify(argument, expectedArgument, current)
                  : UnifyVariant(argument, expectedArgument, variance, current));
            }

            return unified;
         default:
            return IsSameType(actual, expected) ? [search] : [];
      }
   }

   /// <summary>
   /// Returns the searches in which the type argument <paramref name="actual"/> converts to <paramref name="expected"/>
   /// in a position of <paramref name="variance"/>, see <see cref="Unify"/>.
   /// </summary>
   /// <remarks>
   /// A variant conversion needs a reference type, so a value type matches only itself. A reference type needs a
   /// conversion, which <see cref="Resolve"/> checks once the expected type has every type argument. An array that
   /// converts to the actual type is compared by its shape, see <see cref="UnifyInArray"/>.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> UnifyVariant(ITypeSymbol actual, ITypeSymbol expected, VarianceKind variance, ConstraintSearch search)
   {
      actual = Rebind(actual, search);
      if (actual is ITypeParameterSymbol)
         return [search];

      if (!actual.IsReferenceType)
         return Unify(actual, expected, search);

      return variance == VarianceKind.In && expected is IArrayTypeSymbol array && ContainsTypeParameter(array)
         ? UnifyInArray(actual, array, search)
         : [search.Need(new Conversion(actual, expected, variance))];
   }

   /// <summary>
   /// Returns the searches in which <paramref name="expected"/>, a construction with type parameters of the search,
   /// converts to <paramref name="actual"/>, a reference type, as a type argument in a contravariant position, see
   /// <see cref="MatchVariantArgument"/>.
   /// </summary>
   /// <remarks>
   /// A value type converts only to itself here. A reference type converts to object, and to a construction of one of
   /// its base types or interfaces whose type arguments convert to the actual type's. So the search compares a type
   /// argument of either without variance, see <see cref="Unify"/>, and one in a covariant or contravariant position by
   /// a conversion the other way round, which can bind the type parameters before they have type arguments.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> UnifyInNamed(ITypeSymbol actual, INamedTypeSymbol expected, ConstraintSearch search)
   {
      if (expected.IsValueType)
         return Unify(actual, expected, search);

      if (actual is { SpecialType: SpecialType.System_Object } or { TypeKind: TypeKind.Dynamic })
         return [search];

      if (actual is not INamedTypeSymbol actualNamed)
         return [];

      var supertypes = new List<INamedTypeSymbol>();
      for (var current = expected; current is not null; current = current.BaseType)
         supertypes.Add(current);

      return supertypes.Concat(expected.AllInterfaces)
         .Where(supertype => IsSameSymbol(supertype, actualNamed) && supertype.TypeArguments.Length == actualNamed.TypeArguments.Length)
         .SelectMany(supertype => UnifyConverted(actualNamed, supertype, search));
   }

   /// <summary>
   /// Returns the searches in which <paramref name="held"/>, a construction of the generic type of
   /// <paramref name="actual"/>, converts to it by its type arguments, see <see cref="UnifyInNamed"/>.
   /// </summary>
   private static IEnumerable<ConstraintSearch> UnifyConverted(INamedTypeSymbol actual, INamedTypeSymbol held, ConstraintSearch search)
   {
      IEnumerable<ConstraintSearch> unified = (actual.ContainingType, held.ContainingType) switch
      {
         (null, null) => [search],
         ({ } actualContainer, { } heldContainer) => Unify(actualContainer, heldContainer, search),
         _ => [],
      };
      for (var index = 0; index < held.TypeArguments.Length; index++)
      {
         var (argument, heldArgument) = (actual.TypeArguments[index], held.TypeArguments[index]);
         unified = held.OriginalDefinition.TypeParameters[index].Variance switch
         {
            VarianceKind.Out => unified.SelectMany(current => UnifyVariant(argument, heldArgument, VarianceKind.In, current)),
            VarianceKind.In => unified.SelectMany(current => UnifyVariant(argument, heldArgument, VarianceKind.Out, current)),
            _ => unified.SelectMany(current => Unify(argument, heldArgument, current)),
         };
      }

      return unified;
   }

   /// <summary>
   /// Returns the searches in which the array type <paramref name="expected"/> converts to <paramref name="actual"/>,
   /// a reference type, as a type argument in a contravariant position, see <see cref="UnifyVariant"/>.
   /// </summary>
   /// <remarks>
   /// An array converts to object, Array and the interfaces that Array implements, whatever its element type. It also
   /// converts to an array of the same rank, and a one-dimensional array to IList&lt;T&gt; and the interfaces that IList
   /// extends, when its element type converts to the actual element type. That element conversion is one in a
   /// contravariant position too. So the shape decides before the element type has every type argument, and an element
   /// type that is a type parameter can take a value type argument here, see <see cref="Unify"/>.
   /// </remarks>
   private static IEnumerable<ConstraintSearch> UnifyInArray(ITypeSymbol actual, IArrayTypeSymbol expected, ConstraintSearch search)
   {
      var actualElement = actual switch
      {
         IArrayTypeSymbol array when array.Rank == expected.Rank && array.IsSZArray == expected.IsSZArray => array.ElementType,
         INamedTypeSymbol { TypeArguments: [var element] } named when expected.IsSZArray
            && expected.AllInterfaces.Any(implemented => IsSameSymbol(implemented, named)
               && implemented.TypeArguments is [var own] && IsSameType(own, expected.ElementType)) => element,
         _ => null,
      };
      if (actualElement is not null)
         return UnifyVariant(actualElement, expected.ElementType, VarianceKind.In, search);

      var converts = actual is { SpecialType: SpecialType.System_Object } or { TypeKind: TypeKind.Dynamic }
         || GetMatchedTypes(expected).Any(matched => !ContainsTypeParameter(matched) && IsSameType(matched, actual));
      return converts ? [search] : [];
   }

   /// <summary>
   /// Returns <paramref name="type"/> with each type parameter in it replaced by the end of its chain of type arguments in
   /// <paramref name="search"/>, see <see cref="Rebind"/>.
   /// </summary>
   /// <returns>The type, or null when a chain ends at a type parameter without a type argument, see <see cref="Substitute"/>.</returns>
   private static ITypeSymbol? SubstituteChains(ITypeSymbol type, ConstraintSearch search) =>
      Substitute(Rebind(type, search), search.Bindings, search.Context.Compilation);

   /// <summary>
   /// Returns <paramref name="type"/> with each type parameter in it replaced by its type argument in
   /// <paramref name="bindings"/>.
   /// </summary>
   /// <param name="type">The type to substitute.</param>
   /// <param name="bindings">The type arguments of the type parameters.</param>
   /// <param name="compilation">The compilation that builds an array type, see <see cref="SearchContext"/>.</param>
   /// <returns>
   /// The type, or null when it holds a type parameter without a type argument, or holds a type parameter in a pointer.
   /// </returns>
   private static ITypeSymbol? Substitute(ITypeSymbol type, Bindings bindings, Compilation compilation)
   {
      if (!ContainsTypeParameter(type))
         return type;

      if (type is ITypeParameterSymbol parameter)
         return bindings.GetValueOrDefault(parameter);

      if (type is IArrayTypeSymbol array)
      {
         return Substitute(array.ElementType, bindings, compilation) is { } element
            ? compilation.CreateArrayTypeSymbol(element, array.Rank)
            : null;
      }

      if (type is not INamedTypeSymbol named)
         return null;

      var arguments = new ITypeSymbol[named.TypeArguments.Length];
      for (var index = 0; index < arguments.Length; index++)
      {
         if (Substitute(named.TypeArguments[index], bindings, compilation) is not { } substituted)
            return null;

         arguments[index] = substituted;
      }

      // Construct only takes a nested type's own type arguments, so the containing type is substituted first.
      var definition = named.ConstructedFrom;
      if (named.ContainingType is { } container && ContainsTypeParameter(container))
      {
         if (Substitute(container, bindings, compilation) is not INamedTypeSymbol substitutedContainer
            || substitutedContainer.GetTypeMembers(named.Name, named.Arity).FirstOrDefault(member => IsSameSymbol(member, named)) is not { } member)
            return null;

         definition = member;
      }

      return arguments.Length == 0 ? definition : definition.Construct(arguments);
   }

   /// <summary>
   /// Returns the types, other than object, that a type argument of <paramref name="type"/> can meet as a constraint
   /// type: the type itself, the classes it derives from and the interfaces it implements.
   /// </summary>
   /// <remarks>
   /// A ref struct has no boxing conversion, so it meets only itself and its interfaces. The types that a variant
   /// conversion reaches are left out, see <see cref="GetConvertedTypes"/> for them.
   /// </remarks>
   private static IEnumerable<ITypeSymbol> GetMatchedTypes(ITypeSymbol type)
   {
      yield return type;
      if (!type.IsRefLikeType)
      {
         for (var current = type.BaseType; current is { SpecialType: not SpecialType.System_Object }; current = current.BaseType)
            yield return current;
      }

      // Nullable<T> implements no interface, so a nullable type argument meets no interface constraint (CS0313).
      foreach (var implemented in type.AllInterfaces)
         yield return implemented;
   }

   /// <summary>
   /// Returns whether object meets the constraints of <paramref name="parameter"/>, see <see cref="MeetsConstraints"/>.
   /// </summary>
   /// <param name="path">The type parameters whose constraints led to <paramref name="parameter"/>.</param>
   /// <remarks>
   /// Object is a class with a public parameterless constructor, and it converts to no constraint type.
   /// </remarks>
   private static bool ObjectMeetsConstraints(ITypeParameterSymbol parameter, HashSet<ITypeParameterSymbol> path)
   {
      if (parameter.HasValueTypeConstraint || parameter.HasUnmanagedTypeConstraint)
         return false;

      if (!path.Add(parameter))
         return true;

      var meets = parameter.ConstraintTypes.All(constraint => constraint is ITypeParameterSymbol bound
         ? ObjectMeetsConstraints(bound, path)
         : constraint is { SpecialType: SpecialType.System_Object } or { TypeKind: TypeKind.Dynamic });
      path.Remove(parameter);
      return meets;
   }

   /// <summary>
   /// Returns whether <paramref name="type"/> is unmanaged for some type arguments of the type parameters it contains.
   /// </summary>
   private static bool CanBeUnmanaged(ITypeSymbol type, SearchContext context) =>
      CanBeUnmanaged(type, new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default), enumType: null, context);

   /// <param name="path">The type parameters whose constraints led to <paramref name="type"/>.</param>
   /// <param name="enumType">An enum of the core library that stands for every enum, or null to leave enums out.</param>
   /// <remarks>
   /// A type parameter can be unmanaged when a struct or an enum meets its constraints. They are checked apart, as only
   /// an enum converts to Enum, and an enum implements only the interfaces of Enum.
   /// </remarks>
   private static bool CanBeUnmanaged(ITypeSymbol type, HashSet<ITypeParameterSymbol> path, INamedTypeSymbol? enumType, SearchContext context) => type switch
   {
      ITypeParameterSymbol parameter => !parameter.HasReferenceTypeConstraint
         && (CanBeStruct(parameter, path) || (enumType is not null && MeetsConstraints(enumType, parameter, context))),
      IPointerTypeSymbol or IFunctionPointerTypeSymbol or { TypeKind: TypeKind.Enum } => true,
      INamedTypeSymbol { TypeKind: TypeKind.Struct } named when ContainsTypeParameterAtAnyLevel(named) => IsWitnessUnmanaged(named, path, context),
      _ => type.IsUnmanagedType,
   };

   /// <summary>
   /// Returns whether a struct other than an enum, which the solution need not declare, can be the type argument of
   /// <paramref name="parameter"/>: no constraint type is a class but ValueType, and each type parameter among them has
   /// a type argument that the struct matches, see <see cref="CanMatchStruct"/>.
   /// </summary>
   /// <param name="path">The type parameters whose constraints led to <paramref name="parameter"/>.</param>
   /// <remarks>
   /// Such a struct can implement any interface.
   /// </remarks>
   private static bool CanBeStruct(ITypeParameterSymbol parameter, HashSet<ITypeParameterSymbol> path)
   {
      // A constraint cycle is a compile error, and the search still runs on code with errors.
      if (!path.Add(parameter))
         return true;

      var canBe = parameter.ConstraintTypes.All(constraint => constraint is ITypeParameterSymbol bound
         ? CanMatchStruct(bound, path)
         : constraint.TypeKind != TypeKind.Class || constraint.SpecialType == SpecialType.System_ValueType);
      path.Remove(parameter);
      return canBe;
   }

   /// <summary>
   /// Returns whether <paramref name="bound"/> has a type argument that a struct of <see cref="CanBeStruct"/> matches and
   /// that meets every constraint of the bound: the struct itself, object, or an interface that the struct implements.
   /// </summary>
   /// <param name="path">The type parameters whose constraints led to <paramref name="bound"/>.</param>
   /// <remarks>
   /// ValueType adds no type argument: it is no valid constraint type, so object meets every constraint that it meets.
   /// </remarks>
   private static bool CanMatchStruct(ITypeParameterSymbol bound, HashSet<ITypeParameterSymbol> path) =>
      (!bound.HasReferenceTypeConstraint && CanBeStruct(bound, path))
      || ObjectMeetsConstraints(bound, path)
      || CanBeInterface(bound, path);

   /// <summary>
   /// Returns whether an interface that the solution need not declare can be the type argument of
   /// <paramref name="parameter"/>: one that extends every interface among the constraint types.
   /// </summary>
   /// <param name="path">The type parameters whose constraints led to <paramref name="parameter"/>.</param>
   private static bool CanBeInterface(ITypeParameterSymbol parameter, HashSet<ITypeParameterSymbol> path)
   {
      if (parameter.HasConstructorConstraint || parameter.HasValueTypeConstraint || parameter.HasUnmanagedTypeConstraint)
         return false;

      if (!path.Add(parameter))
         return true;

      var canBe = parameter.ConstraintTypes.All(constraint => constraint is ITypeParameterSymbol bound
         ? CanBeInterface(bound, path) || ObjectMeetsConstraints(bound, path)
         : constraint.TypeKind == TypeKind.Interface);
      path.Remove(parameter);
      return canBe;
   }

   /// <summary>
   /// Returns whether the construction of <paramref name="type"/> that has int for each type argument that can be
   /// unmanaged, and object for each other, is unmanaged.
   /// </summary>
   /// <remarks>
   /// Each requirement that unmanaged puts on a type argument is that the argument is unmanaged, and a type argument
   /// that is unmanaged never makes a type managed. So this construction is unmanaged exactly when some construction is.
   /// </remarks>
   private static bool IsWitnessUnmanaged(INamedTypeSymbol type, HashSet<ITypeParameterSymbol> path, SearchContext context)
   {
      // Without the core library's types the search cannot decide, so the type passes.
      var library = type.BaseType?.ContainingAssembly;
      if (library?.GetTypeByMetadataName("System.Int32") is not { } unmanaged
         || library.GetTypeByMetadataName("System.Object") is not { } managed)
         return true;

      var enumType = library.GetTypeByMetadataName("System.DayOfWeek");

      var levels = new Stack<INamedTypeSymbol>();
      for (var current = type; current is not null; current = current.ContainingType)
         levels.Push(current);

      INamedTypeSymbol? witness = null;
      foreach (var level in levels)
      {
         var definition = witness is null
            ? level.OriginalDefinition
            : witness.GetTypeMembers(level.Name, level.Arity).FirstOrDefault(member => IsSameType(member.OriginalDefinition, level.OriginalDefinition));
         if (definition is null)
            return true;

         witness = level.Arity == 0
            ? definition
            : definition.Construct([.. level.TypeArguments.Select(argument => CanBeUnmanaged(argument, path, enumType, context) ? unmanaged : managed)]);
      }

      return witness?.IsUnmanagedType ?? true;
   }

   private static bool ContainsTypeParameterAtAnyLevel(INamedTypeSymbol type)
   {
      for (var current = type; current is not null; current = current.ContainingType)
      {
         if (current.TypeArguments.Any(ContainsTypeParameter))
            return true;
      }

      return false;
   }

   /// <summary>
   /// Returns whether new() can create a value of the type: a struct, or a class that is not abstract with a public
   /// parameterless constructor.
   /// </summary>
   private static bool HasPublicParameterlessConstructor(ITypeSymbol type) => type switch
   {
      { TypeKind: TypeKind.Struct or TypeKind.Enum } => true,
      INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false } named =>
         named.InstanceConstructors.Any(constructor => constructor is { Parameters: [], DeclaredAccessibility: Accessibility.Public }),
      _ => false,
   };

   /// <summary>
   /// Returns whether the two types are one type to the compiler's identity conversion.
   /// </summary>
   /// <remarks>
   /// At any depth, the conversion ignores tuple element names and nullable annotations, and it takes object and dynamic
   /// as one type, as it does nint and IntPtr. Type parameters compare by symbol, as two with one name can stand for
   /// different type arguments. The types can come from different compilations, so other types compare by full name.
   /// </remarks>
   private static bool IsSameType(ITypeSymbol first, ITypeSymbol second) =>
      SymbolEqualityComparer.Default.Equals(first, second)
      || (first, second) switch
      {
         (ITypeParameterSymbol, _) or (_, ITypeParameterSymbol) => false,
         _ when IsObjectOrDynamic(first) || IsObjectOrDynamic(second) => IsObjectOrDynamic(first) && IsObjectOrDynamic(second),
         _ when first.SpecialType != SpecialType.None && first.SpecialType == second.SpecialType => true,
         (IArrayTypeSymbol array, IArrayTypeSymbol other) => array.Rank == other.Rank && IsSameType(array.ElementType, other.ElementType),
         (IPointerTypeSymbol pointer, IPointerTypeSymbol other) => IsSameType(pointer.PointedAtType, other.PointedAtType),
         (INamedTypeSymbol named, INamedTypeSymbol other)
            when named.IsGenericType || other.IsGenericType || named.ContainingType is not null || other.ContainingType is not null =>
            named.OriginalDefinition.ToDisplayString(SameTypeFormat) == other.OriginalDefinition.ToDisplayString(SameTypeFormat)
            && named.TypeArguments.Length == other.TypeArguments.Length
            && (named.ContainingType, other.ContainingType) switch
            {
               (null, null) => true,
               ({ } container, { } otherContainer) => IsSameType(container, otherContainer),
               _ => false,
            }
            && named.TypeArguments.Zip(other.TypeArguments).All(pair => IsSameType(pair.First, pair.Second)),
         _ => first.ToDisplayString(SameTypeFormat) == second.ToDisplayString(SameTypeFormat),
      };

   /// <summary>
   /// Returns <paramref name="type"/> with object in each place of dynamic, at any depth.
   /// </summary>
   /// <remarks>
   /// The compiler checks the constraints of a type argument that holds dynamic as it would with object there, and the
   /// two are one type to its identity conversion, see <see cref="IsSameType"/>.
   /// </remarks>
   /// <param name="type">The type.</param>
   /// <param name="compilation">The compilation that builds object and array types, see <see cref="SearchContext"/>.</param>
   private static ITypeSymbol WithoutDynamic(ITypeSymbol type, Compilation compilation)
   {
      if (!ContainsDynamic(type))
         return type;

      switch (type)
      {
         case { TypeKind: TypeKind.Dynamic }:
            return compilation.ObjectType;
         case IArrayTypeSymbol array:
            return compilation.CreateArrayTypeSymbol(WithoutDynamic(array.ElementType, compilation), array.Rank);
         case INamedTypeSymbol named:
            var definition = named.ConstructedFrom;
            if (named.ContainingType is { } container && ContainsDynamic(container))
            {
               if (WithoutDynamic(container, compilation) is not INamedTypeSymbol replaced
                  || replaced.GetTypeMembers(named.Name, named.Arity).FirstOrDefault(member => IsSameSymbol(member, named)) is not { } member)
                  return type;

               definition = member;
            }

            return named.TypeArguments.IsEmpty
               ? definition
               : definition.Construct([.. named.TypeArguments.Select(argument => WithoutDynamic(argument, compilation))]);
         default:
            return type;
      }
   }

   private static bool ContainsDynamic(ITypeSymbol type) => type switch
   {
      { TypeKind: TypeKind.Dynamic } => true,
      IArrayTypeSymbol array => ContainsDynamic(array.ElementType),
      INamedTypeSymbol named => named.TypeArguments.Any(ContainsDynamic) || (named.ContainingType is { } container && ContainsDynamic(container)),
      _ => false,
   };

   private static bool IsObjectOrDynamic(ITypeSymbol type) => type is { SpecialType: SpecialType.System_Object } or { TypeKind: TypeKind.Dynamic };

   /// <summary>The full name of a type with each tuple written as its ValueTuple, so element names drop out.</summary>
   private static readonly SymbolDisplayFormat SameTypeFormat =
      SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.ExpandValueTuple);

   private static bool ContainsTypeParameter(ITypeSymbol type) => type switch
   {
      ITypeParameterSymbol => true,
      INamedTypeSymbol named => named.TypeArguments.Any(ContainsTypeParameter) || (named.ContainingType is { } container && ContainsTypeParameter(container)),
      IArrayTypeSymbol array => ContainsTypeParameter(array.ElementType),
      IPointerTypeSymbol pointer => ContainsTypeParameter(pointer.PointedAtType),
      _ => false,
   };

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
   /// A call that the compiler inserts, with the document and the semantic model that hold it.
   /// </summary>
   /// <param name="HasExactReceiver">Whether the value that the call is made on has exactly the receiver type.</param>
   private sealed record ImplicitCall(
      Document Document, SemanticModel Model, Location Location, ISymbol Member, ITypeSymbol? Receiver, bool HasExactReceiver);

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
            {
               // The compiler creates a handler of exactly the type that its parameter names.
               var exact = site.Shape == ImplicitCallShapes.InterpolatedStringHandler;
               calls.Add(new ImplicitCall(document, model, site.Location, site.Member, site.Receiver, exact));
            }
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
   /// or implements and to the members that override or implement it. A use of one of those members counts as
   /// <see cref="CallRules"/> says, and carries that member as <see cref="CallSite.Through"/>, see
   /// <see cref="GetDirectForms"/>. A use that the compiler inserts counts as a written call to the member it binds to,
   /// see <see cref="FindInsertedCallsInHierarchyAsync"/>. So does the Dispose call of a
   /// using, which find-references can report under another member, see <see cref="IsAtUsingAsync"/>.
   /// Code that names a type counts only as <see cref="CountsAsCallAsync"/> says.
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

      var filter = new DispatchFilter(searchedMember, solution, DispatchRule.Implicit, UseScope.Calls);
      foreach (var (copy, documents) in await filter.FindTargetBaseCopiesAsync(cancellationToken))
      {
         callerInfos.AddRange((await SymbolFinder.FindCallersAsync(copy, solution, documents, cancellationToken))
            .Where(callerInfo => IsSameSymbol(callerInfo.CalledSymbol, copy)));
      }

      var baseMembers = new Dictionary<ISymbol, List<ISymbol>>(SymbolEqualityComparer.Default);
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
         foreach (var binding in await FindIndexerBindingsAsync(solution, [indexer, .. indexerBases], cancellationToken))
         {
            var bound = await FindCalledMemberAsync(binding.Indexers, indexer, baseMembers, solution, cancellationToken);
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
      foreach (var (_, model, location) in await FindPrimaryConstructorBaseCallsAsync(symbol, solution, cancellationToken))
      {
         if (sites.Add(location) && GetCallingSymbol(model, location.SourceSpan.Start, cancellationToken) is { } callingSymbol)
            callers.Add(callingSymbol, [new CallSite(location, Through: null)]);
      }

      foreach (var (call, bound) in await FindInsertedCallsInHierarchyAsync(symbol, baseMembers, solution, cancellationToken))
      {
         // A site makes several calls, so one that the rules drop leaves the site to the others.
         if (sites.Contains(call.Location) || !await rules.CountsAsync(call.Member, call.Location, cancellationToken))
            continue;

         sites.Add(call.Location);
         if (GetCallingSymbol(call.Model, call.Location.SourceSpan.Start, cancellationToken) is { } callingSymbol)
            callers.Add(callingSymbol, [new CallSite(call.Location, GetThrough(symbol, directForms, bound))]);
      }

      return callers.ToSourceOrderedList();
   }

   /// <summary>
   /// Returns the calls that the compiler inserts and that bind to a member of the hierarchy of
   /// <paramref name="symbol"/>, each with that member as <see cref="GetMemberTarget"/> gives it.
   /// </summary>
   /// <remarks>
   /// The hierarchy is what find-callers follows for a written call: the symbol, the members it overrides or
   /// implements, and the members that override or implement it, see <see cref="FindCalledMemberAsync"/>. The scan
   /// covers the shapes of the symbol and of each member it overrides or implements, as the shapes follow the names
   /// that the compiler looks members up by, and the members below the symbol share those names, see
   /// <see cref="GetInsertedCallShapesAsync"/>.
   /// </remarks>
   private static async Task<List<(ImplicitCall Call, ISymbol Bound)>> FindInsertedCallsInHierarchyAsync(
      ISymbol symbol, Dictionary<ISymbol, List<ISymbol>> baseMembers, Solution solution, CancellationToken cancellationToken)
   {
      var target = GetMemberTarget(symbol.OriginalDefinition);
      List<ISymbol> members = [target, .. await GetBaseMembersAsync(target, baseMembers, solution, cancellationToken)];
      var shapes = await GetInsertedCallShapesAsync(members, solution, cancellationToken);
      if (shapes == ImplicitCallShapes.None)
         return [];

      var calls = new List<(ImplicitCall Call, ISymbol Bound)>();
      foreach (var call in await FindImplicitCallsAsync(solution, members, shapes, cancellationToken))
      {
         if (await FindCalledMemberAsync([GetMemberTarget(call.Member)], target, baseMembers, solution, cancellationToken) is { } bound)
            calls.Add((call, bound));
      }

      return calls;
   }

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
      CancellationToken cancellationToken)
   {
      if (location.SourceTree is not { } tree)
         return false;

      if (!models.TryGetValue(tree, out var model))
      {
         if (solution.GetProject(callingSymbol.ContainingAssembly, cancellationToken) is not { } project
            || await project.GetCompilationAsync(cancellationToken) is not { } compilation
            || !compilation.ContainsSyntaxTree(tree))
            return false;

         models[tree] = model = compilation.GetSemanticModel(tree);
      }

      return RunsEventAccessor(model, await tree.GetRootAsync(cancellationToken), location, accessor, cancellationToken);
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
   /// Returns the base calls of primary constructors that bind to <paramref name="symbol"/>.
   /// </summary>
   /// <returns>
   /// Each call at the name of its base type, with the document and the semantic model that hold it, or an empty list
   /// when the symbol is no constructor of a class.
   /// </returns>
   /// <remarks>
   /// SymbolFinder.FindCallersAsync lists none of these calls, and SymbolFinder.FindReferencesAsync misses those that name
   /// the base type through an alias. Only a class that derives directly from the constructor's type can call it from
   /// its base list. A call that does not resolve counts for its candidates, as in <see cref="FindIndexerBindingsAsync"/>.
   /// </remarks>
   private static async Task<List<(Document Document, SemanticModel Model, Location Location)>> FindPrimaryConstructorBaseCallsAsync(
      ISymbol symbol, Solution solution, CancellationToken cancellationToken)
   {
      if (symbol is not IMethodSymbol { MethodKind: MethodKind.Constructor, ContainingType: { TypeKind: TypeKind.Class } type })
         return [];

      var calls = new List<(Document Document, SemanticModel Model, Location Location)>();
      foreach (var derived in await SymbolFinder.FindDerivedClassesAsync(type.OriginalDefinition, solution, transitive: false, cancellationToken: cancellationToken))
      {
         if (solution.GetProject(derived.ContainingAssembly, cancellationToken) is not { } project
            || await project.GetCompilationAsync(cancellationToken) is not { } compilation)
            continue;

         foreach (var reference in derived.DeclaringSyntaxReferences)
         {
            if (await reference.GetSyntaxAsync(cancellationToken) is not TypeDeclarationSyntax { BaseList.Types: [PrimaryConstructorBaseTypeSyntax baseType, ..] }
               || !compilation.ContainsSyntaxTree(reference.SyntaxTree)
               || await FindDocumentAsync(project, reference.SyntaxTree, cancellationToken) is not { } document)
               continue;

            var model = compilation.GetSemanticModel(reference.SyntaxTree);
            var symbolInfo = model.GetSymbolInfo(baseType, cancellationToken);
            if ((symbolInfo.Symbol is { } resolved ? [resolved] : symbolInfo.CandidateSymbols).Any(bound => IsSameSymbol(bound, symbol)))
               calls.Add((document, model, GetNameLocation(baseType.Type)));
         }
      }

      // FindDerivedClassesAsync returns the classes in no fixed order.
      return [.. calls
         .OrderBy(call => call.Location.SourceTree?.FilePath, StringComparer.Ordinal)
         .ThenBy(call => call.Location.SourceSpan.Start)];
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
   /// Returns whether a reference to <paramref name="referenced"/> at <paramref name="location"/> counts as a call in
   /// a search for <paramref name="searched"/>.
   /// </summary>
   /// <remarks>
   /// A reference to a member always counts here. Code that names a type counts only in a search for a delegate's
   /// constructor, and only as a creation written with new, <c>new D(M)</c>. SymbolFinder cascades from a delegate's
   /// constructor, Invoke, BeginInvoke and EndInvoke to the delegate type, and reports those creations with the code
   /// that only names the type, see FindCallers_SourceDelegateInvoke_ListsOnlyTheInvocations,
   /// FindCallers_DelegateConstructor_ListsTheCreationsThatNameTheTypeLikeAClassConstructor,
   /// AnalyzeMethod_DelegateConstructor_ListsTheCreationsThatNameTheTypeLikeAClassConstructor and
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
   /// Paths compare by <see cref="PathUtils.NameSameFile"/>.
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
      Dictionary<ISymbol, List<ISymbol>> baseMembers,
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
   /// result kept in <paramref name="cache"/> by original definition.
   /// </summary>
   /// <returns>The members nearest first, each step taking the overridden member before the interface members. It lists
   /// the members that <see cref="IsSameSymbol"/> matches once, as callers compare with that method.</returns>
   private static async Task<List<ISymbol>> GetBaseMembersAsync(
      ISymbol member, Dictionary<ISymbol, List<ISymbol>> cache, Solution solution, CancellationToken cancellationToken)
   {
      var key = member.OriginalDefinition;
      if (cache.TryGetValue(key, out var cached))
         return cached;

      var bases = new List<ISymbol>();
      var pending = new Queue<ISymbol>([key]);
      while (pending.TryDequeue(out var current))
      {
         List<ISymbol> direct = GetOverriddenMember(current) is { } overridden ? [overridden] : [];
         direct.AddRange(await SymbolFinder.FindImplementedInterfaceMembersAsync(current, solution, cancellationToken: cancellationToken));

         foreach (var baseMember in direct.Where(baseMember => !bases.Any(known => IsSameSymbol(known, baseMember))))
         {
            bases.Add(baseMember);
            pending.Enqueue(baseMember);
         }
      }

      cache[key] = bases;
      return bases;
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
