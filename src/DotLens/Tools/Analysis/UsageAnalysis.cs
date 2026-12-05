using DotLens.Infrastructure;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Operations;

namespace DotLens.Tools.Analysis;

/// <summary>
/// Decides which source symbols of a solution are used, and caches what it finds for one find_unused_code call.
/// </summary>
/// <remarks>
/// A symbol is used when code that runs references it from outside the symbol's own declaration. Code runs when it is
/// a root, or when a reference from code that runs reaches it. So members that only reference each other are unused.
/// A root is code that the runtime or a framework calls without a reference in source, see
/// <see cref="IsCalledWithoutReferenceAsync"/>, or code that callers outside the analysis can reach, see
/// <see cref="IsOpen"/>.
/// </remarks>
internal sealed partial class UsageAnalysis
{
   private const string ModuleInitializerAttributeName = "System.Runtime.CompilerServices.ModuleInitializerAttribute";
   private const string InternalsVisibleToAttributeName = "System.Runtime.CompilerServices.InternalsVisibleToAttribute";

   private readonly Solution _solution;
   private readonly FrameworkEntryPoints _frameworkEntryPoints;
   private readonly Dictionary<ISymbol, bool> _used = new(SymbolEqualityComparer.Default);
   private readonly Dictionary<ISymbol, bool> _open = new(SymbolEqualityComparer.Default);
   private readonly Dictionary<ISymbol, bool> _calledWithoutReference = new(SymbolEqualityComparer.Default);
   private readonly Dictionary<ISymbol, IReadOnlyList<ISymbol?>> _referrers = new(SymbolEqualityComparer.Default);
   private readonly Dictionary<IAssemblySymbol, IMethodSymbol?> _entryPoints = new(SymbolEqualityComparer.Default);
   private readonly Dictionary<IAssemblySymbol, bool> _hasFriendsOutsideSolution = new(SymbolEqualityComparer.Default);
   private readonly Dictionary<INamedTypeSymbol, IReadOnlyList<ISymbol?>> _typeUseReferrers = new(SymbolEqualityComparer.Default);
   private readonly Dictionary<ProjectId, Dictionary<string, List<ISymbol>>> _dataSourceIndexes = [];
   private readonly Dictionary<INamedTypeSymbol, IReadOnlyList<INamedTypeSymbol>> _selfAndDerivedRecords = new(SymbolEqualityComparer.Default);
   private HashSet<string>? _solutionAssemblyNames;

   public UsageAnalysis(Solution solution, FrameworkEntryPoints frameworkEntryPoints)
   {
      _solution = solution;
      _frameworkEntryPoints = frameworkEntryPoints;
   }

   /// <summary>
   /// Returns whether the symbol is used.
   /// </summary>
   /// <remarks>
   /// A type is used also when it holds a member that the runtime or a framework calls, and a static class when code
   /// that runs uses one of its members. A static constructor is used when its type is used.
   /// The search never counts the symbol itself as code that runs, so a public member that only its own callees call is
   /// unused.
   /// </remarks>
   public async Task<bool> IsUsedAsync(ISymbol symbol, CancellationToken cancellationToken)
   {
      symbol = Normalize(symbol);
      if (_used.TryGetValue(symbol, out var known))
         return known;

      if (await IsCalledWithoutReferenceAsync(symbol, cancellationToken))
         return _used[symbol] = true;

      // Search back from the symbol through the code that references it, until code that runs.
      var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { symbol };
      var pending = new Queue<ISymbol>([symbol]);
      while (pending.TryDequeue(out var current))
      {
         foreach (var referrer in await GetReferrersAsync(current, cancellationToken))
         {
            if (referrer is not null && visited.Contains(referrer))
               continue;

            if (referrer is null || await RunsAsync(referrer, cancellationToken))
               return _used[symbol] = true;

            if (_used.TryGetValue(referrer, out var referrerUsed) && !referrerUsed)
               continue;

            visited.Add(referrer);
            pending.Enqueue(referrer);
         }
      }

      // The search skipped the symbol itself as a referrer, so the other visited symbols are unused only when the
      // symbol cannot run as a root.
      if (IsOpen(symbol))
         visited = [symbol];

      foreach (var unused in visited)
         _used[unused] = false;

      return false;
   }

   /// <summary>
   /// Returns whether the code of a referrer runs: it is a root, or a known used symbol.
   /// </summary>
   private async Task<bool> RunsAsync(ISymbol referrer, CancellationToken cancellationToken) =>
      (_used.TryGetValue(referrer, out var used) && used)
      || IsOpen(referrer)
      || await IsCalledWithoutReferenceAsync(referrer, cancellationToken);

   /// <summary>
   /// Returns whether the runtime or a framework calls the symbol without a reference in source: an entry point, a
   /// module initializer, or a member that <see cref="FrameworkEntryPoints"/> recognizes.
   /// </summary>
   /// <remarks>
   /// A type counts when a framework creates its instances or when it holds such a member, a nested type's included.
   /// An instance constructor counts when a framework creates instances of its type.
   /// </remarks>
   private async Task<bool> IsCalledWithoutReferenceAsync(ISymbol symbol, CancellationToken cancellationToken)
   {
      if (_calledWithoutReference.TryGetValue(symbol, out var known))
         return known;

      var called = symbol switch
      {
         INamedTypeSymbol type => _frameworkEntryPoints.CreatesInstances(type) || await HoldsCalledMemberAsync(type, cancellationToken),
         IMethodSymbol { MethodKind: MethodKind.StaticConstructor, ContainingType: { } type } =>
            await IsCalledWithoutReferenceAsync(type, cancellationToken),
         IMethodSymbol { MethodKind: MethodKind.Constructor, ContainingType: { } type } constructor =>
            _frameworkEntryPoints.IsCalled(constructor) || _frameworkEntryPoints.CreatesInstances(type),
         IMethodSymbol method =>
            SymbolEqualityComparer.Default.Equals(method, await GetEntryPointAsync(method.ContainingAssembly, cancellationToken))
            || method.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == ModuleInitializerAttributeName)
            || _frameworkEntryPoints.IsCalled(method),
         _ => _frameworkEntryPoints.IsCalled(symbol),
      };

      _calledWithoutReference[symbol] = called;
      return called;
   }

   private async Task<bool> HoldsCalledMemberAsync(INamedTypeSymbol type, CancellationToken cancellationToken)
   {
      foreach (var member in type.GetMembers())
      {
         // A static constructor counts only through its type.
         if (member is IMethodSymbol { MethodKind: MethodKind.StaticConstructor })
            continue;

         if (await IsCalledWithoutReferenceAsync(member, cancellationToken))
            return true;
      }

      return false;
   }

   private async Task<IMethodSymbol?> GetEntryPointAsync(IAssemblySymbol? assembly, CancellationToken cancellationToken)
   {
      if (assembly is null)
         return null;

      if (_entryPoints.TryGetValue(assembly, out var known))
         return known;

      IMethodSymbol? entryPoint = null;
      if (_solution.GetProject(assembly, cancellationToken) is { } project
         && await project.GetCompilationAsync(cancellationToken) is { } compilation)
      {
         entryPoint = compilation.GetEntryPoint(cancellationToken);
      }

      _entryPoints[assembly] = entryPoint;
      return entryPoint;
   }

   /// <summary>
   /// Returns whether code outside the analysis can reach the symbol, so it runs as a root.
   /// </summary>
   /// <remarks>
   /// Code in another assembly can call a symbol that is visible outside its own assembly, internal symbols included
   /// when the assembly has <c>InternalsVisibleTo</c> for an assembly outside the solution. Dispatch can call a virtual,
   /// abstract or interface member without a reference to it. The runtime calls a finalizer without a reference, and
   /// operators and conversions count as roots too. An override or an interface implementation also runs when its type
   /// is used, see <see cref="GetReferrersAsync"/>.
   /// </remarks>
   private bool IsOpen(ISymbol symbol)
   {
      if (_open.TryGetValue(symbol, out var known))
         return known;

      var open = symbol switch
      {
         INamedTypeSymbol => IsVisibleOutsideAssembly(symbol),
         IMethodSymbol { MethodKind: MethodKind.StaticConstructor } => false,
         IMethodSymbol { MethodKind: not (MethodKind.Ordinary or MethodKind.Constructor or MethodKind.ExplicitInterfaceImplementation) } => true,
         _ when symbol.IsVirtual || symbol.IsAbstract => true,
         _ when symbol.ContainingType is { TypeKind: TypeKind.Interface } => true,
         _ => IsVisibleOutsideAssembly(symbol),
      };

      _open[symbol] = open;
      return open;
   }

   private bool IsVisibleOutsideAssembly(ISymbol symbol)
   {
      var friendsSeeInternals = HasFriendsOutsideSolution(symbol.ContainingAssembly);
      for (ISymbol? current = symbol; current is not null and not INamespaceSymbol; current = current.ContainingSymbol)
      {
         switch (current.DeclaredAccessibility)
         {
            case Accessibility.Private:
            case Accessibility.Internal or Accessibility.ProtectedAndInternal when !friendsSeeInternals:
               return false;
         }
      }

      return true;
   }

   /// <summary>
   /// Returns whether the assembly's internals are visible to an assembly outside the solution.
   /// </summary>
   /// <remarks>
   /// Find-references sees the code of a friend inside the solution, so such a friend needs no roots.
   /// </remarks>
   private bool HasFriendsOutsideSolution(IAssemblySymbol? assembly)
   {
      if (assembly is null)
         return false;

      if (!_hasFriendsOutsideSolution.TryGetValue(assembly, out var hasFriends))
      {
         _solutionAssemblyNames ??= _solution.Projects
            .Select(project => project.AssemblyName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
         hasFriends = assembly.GetAttributes()
            .Where(attribute => attribute.AttributeClass?.ToDisplayString() == InternalsVisibleToAttributeName)
            .Select(attribute => attribute.ConstructorArguments.FirstOrDefault().Value as string)
            .Any(friend => friend is null || !_solutionAssemblyNames.Contains(friend.Split(',')[0].Trim()));
         _hasFriendsOutsideSolution[assembly] = hasFriends;
      }

      return hasFriends;
   }

   private async Task<bool> ImplementsInterfaceMemberAsync(ISymbol symbol, CancellationToken cancellationToken)
   {
      if (symbol is IMethodSymbol { ExplicitInterfaceImplementations.Length: > 0 }
         or IPropertySymbol { ExplicitInterfaceImplementations.Length: > 0 }
         or IEventSymbol { ExplicitInterfaceImplementations.Length: > 0 })
      {
         return true;
      }

      if (symbol is not (IMethodSymbol or IPropertySymbol or IEventSymbol) || symbol.DeclaredAccessibility == Accessibility.Private)
         return false;

      var implemented = await SymbolFinder.FindImplementedInterfaceMembersAsync(symbol, _solution, cancellationToken: cancellationToken);
      return implemented.Any();
   }

   /// <summary>
   /// Returns the symbols whose code references the symbol from outside its own declaration, with null for code that
   /// belongs to no symbol, such as top-level statements and assembly attributes.
   /// </summary>
   /// <remarks>
   /// The referrers are those of the references that find-references lists, see
   /// <see cref="ReferenceSearch.FindReferencesAsync"/>. A type's are those of references from outside the type, and for
   /// a static class also those of references to its members. A static constructor runs when its type is used, so it
   /// has its type's referrers.
   /// An override or an interface implementation keeps only the references that
   /// <see cref="IsKeptForDispatchedAsync"/> keeps, and also has the callers that find-callers lists, see
   /// <see cref="ReferenceSearch.FindCallersAsync"/>, so a call through the base or interface member counts on any
   /// value. It also has its type as a referrer, because code outside the source can call it through the base or
   /// interface member once the type is used.
   /// A member that a framework calls once code hands it the type, see
   /// <see cref="FrameworkEntryPoints.IsCalledThroughType"/>, also has the referrers of the type's uses in
   /// <c>typeof</c> and as a type argument.
   /// A member that a data source attribute names in a string also has the attribute's owner.
   /// A property also has the generated record Deconstruct methods that read it, see
   /// <see cref="GetGeneratedDeconstructReadersAsync"/>. A member that a record's generated ToString, Equals or
   /// GetHashCode reads also has its record, see <see cref="IsReadByGeneratedRecordCode"/>, and one that ValueType.Equals
   /// reads has its struct, see <see cref="IsReadByValueTypeEquality"/>. A member also has the code
   /// that uses a member of its name on a dynamic value, see <see cref="GetDynamicReferrersAsync"/>.
   /// </remarks>
   private async Task<IReadOnlyList<ISymbol?>> GetReferrersAsync(ISymbol symbol, CancellationToken cancellationToken)
   {
      if (symbol is IMethodSymbol { MethodKind: MethodKind.StaticConstructor, ContainingType: { } staticType })
         symbol = staticType;

      if (_referrers.TryGetValue(symbol, out var known))
         return known;

      IEnumerable<ISymbol> targets = symbol is INamedTypeSymbol { IsStatic: true } type
         ? [type, .. StaticClassMembers(type)]
         : [symbol];

      var referrers = new List<ISymbol?>();
      var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
      var hasRootReferrer = false;
      var isDispatched = symbol is { ContainingType: not null }
         && (symbol.IsOverride || await ImplementsInterfaceMemberAsync(symbol, cancellationToken));
      IReadOnlyList<ISymbol> baseMembers = isDispatched ? await GetBaseMembersAsync(symbol, cancellationToken) : [];
      foreach (var target in targets)
      {
         foreach (var reference in await ReferenceSearch.FindReferencesAsync(target, _solution, cancellationToken))
         {
            if (IsWithin(symbol, reference.Location, cancellationToken)
               || (isDispatched && !await IsKeptForDispatchedAsync(reference, symbol, baseMembers, cancellationToken)))
            {
               continue;
            }

            foreach (var referrer in await GetReferrersAtAsync(reference, cancellationToken))
               Add(referrer);
         }
      }

      if (symbol is { ContainingType: { } containingType })
      {
         if (isDispatched || IsReadByGeneratedRecordCode(symbol) || IsReadByValueTypeEquality(symbol))
            Add(containingType);

         if (isDispatched)
         {
            foreach (var caller in await ReferenceSearch.FindCallersAsync(symbol, _solution, cancellationToken))
            {
               foreach (var site in caller.Sites.Where(site => !IsWithin(symbol, site.Location, cancellationToken)))
               {
                  foreach (var referrer in await GetReferrersAtAsync(site.Location, cancellationToken))
                     Add(referrer);
               }
            }
         }

         if (FrameworkEntryPoints.IsCalledThroughType(symbol))
         {
            foreach (var referrer in await GetTypeUseReferrersAsync(containingType, cancellationToken))
               Add(referrer);
         }
      }

      foreach (var owner in await GetDataSourceOwnersAsync(symbol, cancellationToken))
         Add(owner);

      if (symbol is IPropertySymbol property)
      {
         foreach (var deconstruct in await GetGeneratedDeconstructReadersAsync(property, cancellationToken))
            Add(deconstruct);
      }

      foreach (var caller in await GetDynamicReferrersAsync(symbol, cancellationToken))
         Add(caller);

      _referrers[symbol] = referrers;
      return referrers;

      void Add(ISymbol? referrer)
      {
         if (referrer is null ? !hasRootReferrer : seen.Add(referrer))
            referrers.Add(referrer);

         hasRootReferrer |= referrer is null;
      }
   }

   /// <summary>
   /// Returns the Deconstruct methods that the compiler generates for the property's record, or for a record that
   /// derives from it, and that read the property.
   /// </summary>
   /// <remarks>
   /// A generated Deconstruct has no code in source, so find-references sees none of its reads. It reads, for each
   /// positional parameter, the property of the parameter's name, see <see cref="AnalysisHelpers.FindProperty"/>.
   /// </remarks>
   private async Task<IReadOnlyList<IMethodSymbol>> GetGeneratedDeconstructReadersAsync(IPropertySymbol property, CancellationToken cancellationToken)
   {
      if (property is not { IsStatic: false, IsIndexer: false, ContainingType: { IsRecord: true } record })
         return [];

      return (await GetSelfAndDerivedRecordsAsync(record, cancellationToken))
         .SelectMany(candidate => candidate.GetMembers(WellKnownMemberNames.DeconstructMethodName)
            .OfType<IMethodSymbol>()
            .Where(deconstruct => deconstruct.IsImplicitlyDeclared
               && deconstruct.Parameters.Any(parameter =>
                  AnalysisHelpers.FindProperty(candidate, parameter.Name) is { } read && IsSameDefinition(read, property))))
         .ToList();
   }

   /// <summary>
   /// Returns whether code that the compiler generates for the member's record reads the member, so the member runs
   /// whenever its record is used.
   /// </summary>
   /// <remarks>
   /// A generated Equals of the record's own type and a generated GetHashCode read each instance field that the record
   /// declares, the backing fields of its properties and field-like events included, and its EqualityContract. The
   /// generated Equals of object calls a hand-written Equals of the record's own type.
   /// A generated PrintMembers reads the public instance fields and the public properties with a getter, other than
   /// indexers and overrides, whatever the accessibility of the getter. It counts even when the record's ToString is
   /// hand-written, because any ToString of the record or of a derived record can call it. A generated ToString calls a
   /// hand-written PrintMembers.
   /// Each record reads only members it declares. GeneratedRecordReadsTests pins these sets to the compiler's IL.
   /// </remarks>
   internal static bool IsReadByGeneratedRecordCode(ISymbol member)
   {
      if (member is not { IsStatic: false, ContainingType: { IsRecord: true } record })
         return false;

      return (HasGeneratedEquality(record) && (IsEquatedMember(member, record) || IsEqualityContract(member)))
         || (IsPrintedMember(member) && !HasHandWrittenPrintMembers(record))
         || (IsHandWrittenPrintMembers(member) && HasGeneratedToString(record))
         || IsHandWrittenEqualsOfOwnType(member, record);
   }

   /// <summary>
   /// Returns whether the ValueType.Equals that the member's struct inherits reads the member when code compares a value
   /// of the struct. Such a member counts as used whenever its struct is used.
   /// </summary>
   /// <remarks>
   /// ValueType.Equals reads each instance field of a struct that does not override Equals of object, as
   /// UsageAnalysisStructEqualityTests pins. A ref struct cannot be boxed, so it never runs on one. A record struct
   /// has generated equality instead, see <see cref="IsReadByGeneratedRecordCode"/>.
   /// </remarks>
   private static bool IsReadByValueTypeEquality(ISymbol member) =>
      member is { IsStatic: false, ContainingType: { TypeKind: TypeKind.Struct, IsRecord: false, IsRefLikeType: false } type }
      && !OverridesObjectEquals(type)
      && IsEquatedMember(member, type);

   private static bool OverridesObjectEquals(INamedTypeSymbol type) =>
      type.GetMembers(WellKnownMemberNames.ObjectEquals).OfType<IMethodSymbol>()
         .Any(method => method is { IsOverride: true, Parameters: [{ Type.SpecialType: SpecialType.System_Object }] });

   /// <summary>
   /// Returns whether the compiler generates the record's Equals of its own type or its GetHashCode.
   /// </summary>
   private static bool HasGeneratedEquality(INamedTypeSymbol record) =>
      record.GetMembers().OfType<IMethodSymbol>().Any(method =>
         method is { IsStatic: false, IsImplicitlyDeclared: true }
         && (method is { Name: WellKnownMemberNames.ObjectGetHashCode, Parameters.IsEmpty: true }
            || (method is { Name: WellKnownMemberNames.ObjectEquals, Parameters: [var other] }
               && SymbolEqualityComparer.Default.Equals(other.Type.OriginalDefinition, record.OriginalDefinition))));

   /// <summary>
   /// Returns whether the instance member is a field of the type, or the property or field-like event that owns one of
   /// its backing fields.
   /// </summary>
   private static bool IsEquatedMember(ISymbol member, INamedTypeSymbol type) =>
      member switch
      {
         IFieldSymbol { IsConst: false } => true,
         // The members of a type do not include the backing field of a field-like event.
         IEventSymbol { IsAbstract: false, AddMethod.IsImplicitlyDeclared: true } => true,
         _ => type.GetMembers().OfType<IFieldSymbol>().Any(field =>
            field is { IsStatic: false, AssociatedSymbol: { } owner } && IsSameDefinition(Normalize(owner), Normalize(member))),
      };

   private static bool IsEqualityContract(ISymbol member) =>
      member is IPropertySymbol { Name: "EqualityContract", Parameters.IsEmpty: true };

   /// <summary>
   /// Returns whether a generated PrintMembers prints the member: a public instance field, or a public instance property
   /// with a getter that is neither an indexer nor an override.
   /// </summary>
   private static bool IsPrintedMember(ISymbol member) =>
      member is { IsStatic: false, DeclaredAccessibility: Accessibility.Public }
      && member switch
      {
         IFieldSymbol => true,
         IPropertySymbol property => property is { IsIndexer: false, IsOverride: false, GetMethod: not null },
         _ => false,
      };

   private static bool IsHandWrittenEqualsOfOwnType(ISymbol member, INamedTypeSymbol record) =>
      member is IMethodSymbol { IsImplicitlyDeclared: false, Name: WellKnownMemberNames.ObjectEquals, Parameters: [var other] }
      && SymbolEqualityComparer.Default.Equals(other.Type.OriginalDefinition, record.OriginalDefinition);

   private static bool HasHandWrittenPrintMembers(INamedTypeSymbol record) =>
      record.GetMembers(WellKnownMemberNames.PrintMembersMethodName).Any(IsHandWrittenPrintMembers);

   private static bool IsHandWrittenPrintMembers(ISymbol symbol) =>
      symbol is IMethodSymbol { IsImplicitlyDeclared: false, IsStatic: false, Name: WellKnownMemberNames.PrintMembersMethodName, Parameters: [var builder] }
      && builder.Type.ToDisplayString() == "System.Text.StringBuilder";

   private static bool HasGeneratedToString(INamedTypeSymbol record) =>
      record.GetMembers(WellKnownMemberNames.ObjectToString).OfType<IMethodSymbol>()
         .Any(method => method is { IsStatic: false, IsImplicitlyDeclared: true, Parameters.IsEmpty: true });

   private async Task<IReadOnlyList<INamedTypeSymbol>> GetSelfAndDerivedRecordsAsync(INamedTypeSymbol record, CancellationToken cancellationToken)
   {
      if (!_selfAndDerivedRecords.TryGetValue(record, out var records))
      {
         records = record is { TypeKind: TypeKind.Class, IsSealed: false }
            ? [record, .. (await SymbolFinder.FindDerivedClassesAsync(record, _solution, transitive: true, cancellationToken: cancellationToken)).Where(derived => derived.IsRecord)]
            : [record];
         _selfAndDerivedRecords[record] = records;
      }

      return records;
   }

   /// <summary>
   /// Returns the referrers of the references to the type that hand it to other code, which can then create it, such
   /// as a DI registration or <c>Activator.CreateInstance</c>. See <see cref="IsHandedOver"/>.
   /// </summary>
   private async Task<IReadOnlyList<ISymbol?>> GetTypeUseReferrersAsync(INamedTypeSymbol type, CancellationToken cancellationToken)
   {
      if (_typeUseReferrers.TryGetValue(type, out var known))
         return known;

      var referrers = new List<ISymbol?>();
      foreach (var reference in await ReferenceSearch.FindReferencesAsync(type, _solution, cancellationToken))
      {
         if (await reference.Document.GetSemanticModelAsync(cancellationToken) is { } model
            && IsHandedOver(model, reference.Location, type, cancellationToken))
         {
            referrers.AddRange(await GetReferrersAtAsync(reference, cancellationToken));
         }
      }

      _typeUseReferrers[type] = referrers;
      return referrers;
   }

   /// <summary>
   /// Returns whether the type name that holds a reference to the type hands the type over: the type of a
   /// <c>typeof</c> that mentions it, or a type argument list of a generic method, generic type member, generic type
   /// creation or generic attribute that mentions it.
   /// </summary>
   /// <remarks>
   /// The type may sit at any depth of the type name, as in an array, a tuple or a nested generic. A target-typed
   /// <c>new()</c> counts through the declared type it creates. Only the expression or declaration that owns the type
   /// name counts, so a use of the type inside an argument of a generic call does not, and neither does a declaration
   /// that only names the type, such as a base list or a field, parameter, local or return type.
   /// </remarks>
   private static bool IsHandedOver(SemanticModel model, Location location, INamedTypeSymbol type, CancellationToken cancellationToken)
   {
      // Climb the type name that holds the reference; its first other ancestor owns it.
      SyntaxNode name = model.SyntaxTree.GetRoot(cancellationToken).FindNode(location.SourceSpan, getInnermostNodeForTie: true);
      while (name.Parent is TypeSyntax or TypeArgumentListSyntax or TupleElementSyntax)
         name = name.Parent;

      return name.Parent switch
      {
         TypeOfExpressionSyntax typeOf =>
            model.GetTypeInfo(typeOf.Type, cancellationToken).Type is { } evaluated && Mentions(evaluated, type),
         MemberAccessExpressionSyntax or MemberBindingExpressionSyntax or ObjectCreationExpressionSyntax or AttributeSyntax =>
            BindsToHandover(model, name.Parent, type, cancellationToken),
         InvocationExpressionSyntax invocation when invocation.Expression == name =>
            BindsToHandover(model, name, type, cancellationToken),
         VariableDeclarationSyntax declaration when declaration.Type == name =>
            declaration.Variables.Any(variable =>
               variable.Initializer?.Value is ImplicitObjectCreationExpressionSyntax creation
               && BindsToHandover(model, creation, type, cancellationToken)),
         PropertyDeclarationSyntax { Initializer.Value: ImplicitObjectCreationExpressionSyntax creation } property when property.Type == name =>
            BindsToHandover(model, creation, type, cancellationToken),
         _ => false,
      };
   }

   private static bool BindsToHandover(SemanticModel model, SyntaxNode node, INamedTypeSymbol type, CancellationToken cancellationToken)
   {
      var info = model.GetSymbolInfo(node, cancellationToken);
      var symbols = info.Symbol is { } symbol ? [symbol] : info.CandidateSymbols;
      return symbols.Any(bound => bound switch
      {
         IMethodSymbol method => method.TypeArguments.Any(argument => Mentions(argument, type)) || MentionsInTypeArguments(method.ContainingType, type),
         IPropertySymbol or IFieldSymbol or IEventSymbol => MentionsInTypeArguments(bound.ContainingType, type),
         _ => false,
      });
   }

   private static bool Mentions(ITypeSymbol candidate, INamedTypeSymbol type) => candidate switch
   {
      _ when IsSameDefinition(candidate.OriginalDefinition, type) => true,
      INamedTypeSymbol named => MentionsInTypeArguments(named, type),
      IArrayTypeSymbol array => Mentions(array.ElementType, type),
      IPointerTypeSymbol pointer => Mentions(pointer.PointedAtType, type),
      _ => false,
   };

   private static bool MentionsInTypeArguments(INamedTypeSymbol? named, INamedTypeSymbol type) =>
      named is not null
      && (named.TypeArguments.Any(argument => Mentions(argument, type)) || MentionsInTypeArguments(named.ContainingType, type));

   /// <summary>
   /// Returns whether two symbols are one declaration, or copies of it in projects that compile its file.
   /// </summary>
   private static bool IsSameDefinition(ISymbol first, ISymbol second) =>
      SymbolEqualityComparer.Default.Equals(first, second)
      || (first.GetDocumentationCommentId() is { } id && id == second.GetDocumentationCommentId());

   /// <summary>
   /// Returns the symbols that hold a data source attribute naming the member in a string.
   /// </summary>
   /// <remarks>
   /// Only code that can see the member can name it, so the search covers the member's project and the projects that
   /// depend on it. An attribute on a parameter counts as on the parameter's method.
   /// </remarks>
   private async Task<IReadOnlyList<ISymbol>> GetDataSourceOwnersAsync(ISymbol member, CancellationToken cancellationToken)
   {
      if (SymbolKey(member) is not { } key
         || member.ContainingAssembly is not { } assembly
         || _solution.GetProject(assembly, cancellationToken) is not { } project)
      {
         return [];
      }

      var owners = new List<ISymbol>();
      var dependents = _solution.GetProjectDependencyGraph().GetProjectsThatTransitivelyDependOnThisProject(project.Id);
      foreach (var projectId in dependents.Prepend(project.Id))
      {
         if ((await GetDataSourceIndexAsync(projectId, cancellationToken)).TryGetValue(key, out var found))
            owners.AddRange(found);
      }

      return owners;
   }

   /// <summary>
   /// Returns, for each member that a data source attribute in the project names in a string, the symbols that hold
   /// such an attribute, keyed by <see cref="SymbolKey"/>.
   /// </summary>
   private async Task<Dictionary<string, List<ISymbol>>> GetDataSourceIndexAsync(ProjectId projectId, CancellationToken cancellationToken)
   {
      if (_dataSourceIndexes.TryGetValue(projectId, out var known))
         return known;

      var index = new Dictionary<string, List<ISymbol>>(StringComparer.Ordinal);
      if (_solution.GetProject(projectId) is { SupportsCompilation: true } project
         && await project.GetCompilationAsync(cancellationToken) is { } compilation)
      {
         foreach (var owner in compilation.GetSymbolsWithName(_ => true, SymbolFilter.TypeAndMember, cancellationToken))
         {
            var attributes = owner is IMethodSymbol method
               ? owner.GetAttributes().Concat(method.Parameters.SelectMany(parameter => parameter.GetAttributes()))
               : owner.GetAttributes();
            foreach (var attribute in attributes)
            {
               foreach (var source in FrameworkEntryPoints.GetNamedDataSources(attribute, owner))
               {
                  if (SymbolKey(source) is not { } key)
                     continue;

                  if (!index.TryGetValue(key, out var owners))
                     index[key] = owners = [];
                  owners.Add(Normalize(owner));
               }
            }
         }
      }

      _dataSourceIndexes[projectId] = index;
      return index;
   }

   /// <summary>
   /// Returns a key that matches a symbol in every compilation that sees it: its assembly's name and its documentation
   /// ID, or null when it has no documentation ID.
   /// </summary>
   /// <remarks>
   /// A project that targets another framework than a project it references sees retargeted copies of its symbols.
   /// </remarks>
   private static string? SymbolKey(ISymbol symbol) =>
      Normalize(symbol).OriginalDefinition is var definition
      && definition.GetDocumentationCommentId() is { } id
      && definition.ContainingAssembly is { } assembly
         ? $"{assembly.Name}|{id}"
         : null;

   /// <summary>
   /// Returns the members of a static class that code outside it can use without naming the class, extension block
   /// members included.
   /// </summary>
   private static IEnumerable<ISymbol> StaticClassMembers(INamedTypeSymbol type) =>
      type.GetMembers()
         .Where(member => member is not INamedTypeSymbol)
         .Concat(type.GetTypeMembers().Where(nested => nested.IsExtension).SelectMany(block => block.GetMembers()))
         .Where(RoslynHelpers.IsExplicitSourceSymbol);

   /// <summary>
   /// Returns whether an override or interface implementation keeps the reference: one to the member itself, or a nameof
   /// or cref of a member it overrides or implements.
   /// </summary>
   /// <remarks>
   /// Find-callers decides which calls through the hierarchy count, and it lists no nameof or cref. Find-references also
   /// reaches sibling implementations through the base member, and a name of a sibling does not count.
   /// </remarks>
   private static async Task<bool> IsKeptForDispatchedAsync(
      SourceReference reference, ISymbol symbol, IReadOnlyList<ISymbol> baseMembers, CancellationToken cancellationToken)
   {
      var definition = reference.Definition.OriginalDefinition;
      if (definition is IMethodSymbol { AssociatedSymbol: (IPropertySymbol or IEventSymbol) and var owner })
         definition = owner;

      definition = Normalize(definition);
      return IsSameDefinition(definition, symbol)
         || (baseMembers.Any(member => IsSameDefinition(definition, member)) && await IsNameOnlyAsync(reference, cancellationToken));
   }

   /// <summary>
   /// Returns the members that the member overrides at any depth, and the interface members that it or one of those
   /// implements.
   /// </summary>
   private async Task<IReadOnlyList<ISymbol>> GetBaseMembersAsync(ISymbol symbol, CancellationToken cancellationToken)
   {
      var members = new List<ISymbol>();
      for (var current = symbol; current is not null; current = OverriddenMember(current))
      {
         if (!ReferenceEquals(current, symbol))
            members.Add(current.OriginalDefinition);

         var implemented = await SymbolFinder.FindImplementedInterfaceMembersAsync(current, _solution, cancellationToken: cancellationToken);
         members.AddRange(implemented.Select(member => member.OriginalDefinition));
      }

      return members;

      static ISymbol? OverriddenMember(ISymbol member) => member switch
      {
         IMethodSymbol method => method.OverriddenMethod,
         IPropertySymbol property => property.OverriddenProperty,
         IEventSymbol @event => @event.OverriddenEvent,
         _ => null,
      };
   }

   /// <summary>
   /// Returns whether the reference is in a cref or in the operand of a nameof, which name a member without a call.
   /// </summary>
   private static async Task<bool> IsNameOnlyAsync(SourceReference reference, CancellationToken cancellationToken)
   {
      if (await reference.Document.GetSemanticModelAsync(cancellationToken) is not { } model)
         return false;

      var node = (await model.SyntaxTree.GetRootAsync(cancellationToken))
         .FindNode(reference.Location.SourceSpan, findInsideTrivia: true, getInnermostNodeForTie: true);
      return node.AncestorsAndSelf(ascendOutOfTrivia: false).Any(ancestor =>
         ancestor is CrefSyntax
         || (ancestor is InvocationExpressionSyntax invocation
            && model.GetOperation(invocation, cancellationToken) is INameOfOperation));
   }

   /// <inheritdoc cref="GetReferrersAt"/>
   private static Task<IEnumerable<ISymbol?>> GetReferrersAtAsync(SourceReference reference, CancellationToken cancellationToken) =>
      GetReferrersAtAsync(reference.Document, reference.Location, cancellationToken);

   /// <inheritdoc cref="GetReferrersAt"/>
   private async Task<IEnumerable<ISymbol?>> GetReferrersAtAsync(Location location, CancellationToken cancellationToken) =>
      await GetReferrersAtAsync(await FindDocumentAsync(location.SourceTree, cancellationToken), location, cancellationToken);

   private static async Task<IEnumerable<ISymbol?>> GetReferrersAtAsync(Document? document, Location location, CancellationToken cancellationToken)
   {
      if (document is null || await document.GetSemanticModelAsync(cancellationToken) is not { } model)
         return [null];

      return GetReferrersAt(model, await model.SyntaxTree.GetRootAsync(cancellationToken), location.SourceSpan, cancellationToken);
   }

   private async Task<Document?> FindDocumentAsync(SyntaxTree? tree, CancellationToken cancellationToken)
   {
      if (tree is null)
         return null;

      if (_solution.GetDocument(tree) is { } document)
         return document;

      foreach (var project in _solution.Projects)
      {
         foreach (var generated in await project.GetSourceGeneratedDocumentsAsync(cancellationToken))
         {
            if (await generated.GetSyntaxTreeAsync(cancellationToken) == tree)
               return generated;
         }
      }

      return null;
   }

   /// <summary>
   /// Returns the symbols whose code holds the span: the member, the type when the span is in a type's header, or each
   /// field of a field declaration whose shared part holds it.
   /// </summary>
   /// <returns>The symbols, or null for code that belongs to none.</returns>
   /// <remarks>
   /// Code in a lambda, a local function or an accessor belongs to the member that holds it. The header of an extension
   /// block belongs to the static class that holds the block.
   /// </remarks>
   private static List<ISymbol?> GetReferrersAt(SemanticModel model, SyntaxNode root, TextSpan span, CancellationToken cancellationToken)
   {
      var node = root.FindNode(span, findInsideTrivia: true, getInnermostNodeForTie: true);
      foreach (var ancestor in node.AncestorsAndSelf(ascendOutOfTrivia: true))
      {
         switch (ancestor)
         {
            case VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax }:
               return [Declared(ancestor)];
            case BaseFieldDeclarationSyntax field:
               return field.Declaration.Variables.Select(Declared).ToList();
            case BaseTypeDeclarationSyntax or DelegateDeclarationSyntax:
               var declared = Declared(ancestor);
               if (declared is INamedTypeSymbol { IsExtension: true })
                  continue;
               return [declared];
            case BaseMethodDeclarationSyntax or BasePropertyDeclarationSyntax or EnumMemberDeclarationSyntax:
               return [Declared(ancestor)];
            case GlobalStatementSyntax:
               return [null];
         }
      }

      return [null];

      ISymbol? Declared(SyntaxNode declaration) =>
         model.GetDeclaredSymbol(declaration, cancellationToken) is { } symbol ? Normalize(symbol) : null;
   }

   /// <summary>
   /// Returns the defining part of a partial method or property, so both parts share one entry in the caches.
   /// </summary>
   private static ISymbol Normalize(ISymbol symbol) => symbol switch
   {
      IMethodSymbol { PartialDefinitionPart: { } definition } => definition,
      IPropertySymbol { PartialDefinitionPart: { } definition } => definition,
      _ => symbol,
   };

   /// <summary>
   /// Returns whether the location lies in one of the symbol's own declarations, its doc comment included.
   /// </summary>
   /// <remarks>
   /// A file compiled into several projects, as in a multi-targeted project, has one syntax tree in each, and
   /// find-references returns locations in all of them. So the files match by path.
   /// </remarks>
   private static bool IsWithin(ISymbol symbol, Location location, CancellationToken cancellationToken) =>
      location.SourceTree is { } tree
      && symbol.DeclaringSyntaxReferences.Any(declaration =>
         IsSameFile(declaration.SyntaxTree, tree)
         && OwnSpans(symbol, declaration.GetSyntax(cancellationToken)).Any(span => span.Contains(location.SourceSpan)));

   /// <summary>
   /// Returns the spans of a declaration that hold the symbol's own text.
   /// </summary>
   /// <remarks>
   /// One field declaration can declare several fields, so each field owns its declarator and the shared doc comment,
   /// attributes and modifiers.
   /// A type declares its primary constructor, which owns only the parameter list.
   /// </remarks>
   private static TextSpan[] OwnSpans(ISymbol symbol, SyntaxNode declaration) => declaration switch
   {
      VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax field } =>
         [declaration.FullSpan, TextSpan.FromBounds(field.FullSpan.Start, field.Declaration.SpanStart)],
      TypeDeclarationSyntax { ParameterList: { } parameters } when symbol is IMethodSymbol => [parameters.FullSpan],
      _ => [declaration.FullSpan],
   };

   private static bool IsSameFile(SyntaxTree first, SyntaxTree second) =>
      first == second
      || (first.FilePath.Length > 0 && string.Equals(first.FilePath, second.FilePath, PathUtils.PathComparison));
}
