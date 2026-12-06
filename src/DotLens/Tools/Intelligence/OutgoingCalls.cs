using DotLens.Infrastructure;
using Microsoft.CodeAnalysis.Operations;

namespace DotLens.Tools.Intelligence;

/// <summary>
/// How a method calls a member: by naming it, with code for which the compiler inserts the call, or by handing over a
/// method group.
/// </summary>
public enum OutgoingCallKind
{
   /// <summary>A call that names the member: an invocation, object creation, member or element access, or constructor initializer.</summary>
   Explicit,

   /// <summary>A GetEnumerator, MoveNext, Current or Dispose that a foreach calls, or its async form in await foreach.</summary>
   ForEach,

   /// <summary>A Dispose or DisposeAsync that a using statement or declaration calls.</summary>
   Using,

   /// <summary>A GetAwaiter, IsCompleted, GetResult, OnCompleted or UnsafeOnCompleted that an await calls.</summary>
   Await,

   /// <summary>A Deconstruct that a deconstruction assignment or a deconstructing foreach calls.</summary>
   Deconstruction,

   /// <summary>A Deconstruct that a positional or var pattern calls.</summary>
   PositionalPattern,

   /// <summary>A user-defined operator that an operator token calls.</summary>
   Operator,

   /// <summary>A user-defined conversion, with or without a cast.</summary>
   Conversion,

   /// <summary>A constructor, builder method or Add that a collection expression or params collection calls.</summary>
   CollectionExpression,

   /// <summary>A Length, Count, GetEnumerator, MoveNext, Current or Dispose that a spread calls on its operand.</summary>
   Spread,

   /// <summary>A query pattern method that query syntax calls.</summary>
   Query,

   /// <summary>A constructor or append method of an interpolated string handler.</summary>
   InterpolatedStringHandler,

   /// <summary>A member of the async method builder that an async function calls.</summary>
   AsyncMethodBuilder,

   /// <summary>The GetPinnableReference that a fixed statement calls.</summary>
   Fixed,

   /// <summary>A Length, Count or Slice that an index or range access calls.</summary>
   IndexOrRange,

   /// <summary>A Length, Count, indexer or Slice that a list pattern calls.</summary>
   ListPattern,

   /// <summary>The Invoke of a delegate that code calls without naming Invoke.</summary>
   DelegateInvoke,

   /// <summary>A user-defined operator, or the test of its result, that a tuple equality calls for a pair of elements.</summary>
   TupleEquality,

   /// <summary>An instance compound assignment, increment or decrement operator.</summary>
   CompoundAssignment,

   /// <summary>An operator true or operator false that a condition, <c>&amp;&amp;</c> or <c>||</c> calls.</summary>
   TrueOrFalse,

   /// <summary>An Add that a collection initializer calls for an element.</summary>
   CollectionInitializer,

   /// <summary>
   /// The base class constructor that a constructor calls without a constructor initializer or base arguments, an
   /// implicitly declared constructor included.
   /// </summary>
   BaseConstructor,

   /// <summary>
   /// A method group: a method that code hands over as a delegate or function pointer without calling it.
   /// </summary>
   MethodGroup,
}

/// <summary>
/// A call that a method makes: the member it calls, where, and how.
/// </summary>
/// <param name="Callee">The original definition of the member that the call binds to, or of a member in source that
/// find_callers lists the call under.</param>
/// <param name="Location">Where find_callers reports the call.</param>
/// <param name="Kind">How the code makes the call.</param>
/// <param name="Through">The member that the call binds to, or null when it is <paramref name="Callee"/>.</param>
internal sealed record OutgoingCall(ISymbol Callee, Location Location, OutgoingCallKind Kind, ISymbol? Through);

/// <summary>
/// Finds the calls that a method makes, each at the site where find_callers reports a call.
/// </summary>
/// <remarks>
/// <see cref="ImplicitCalls"/> gives the calls that the compiler inserts, and the operation tree the other calls that
/// find-references reports. Each call is listed under the member it binds to, whatever declares it, and under each
/// member in source whose find_callers search lists it, see <see cref="ReferenceSearch.CallTargets"/>.
/// </remarks>
internal static class OutgoingCalls
{
   private static readonly ImplicitCallShapes AllShapes =
      Enum.GetValues<ImplicitCallShapes>().Aggregate(ImplicitCallShapes.None, (all, shape) => all | shape);

   /// <summary>
   /// Returns the calls of <paramref name="method"/>, those of its lambdas and local functions included, in the order
   /// of <see cref="CallList.ToSourceOrderedListAsync"/>.
   /// </summary>
   /// <remarks>
   /// A partial method's calls are those of its implementation. A constructor's field initializers count under their
   /// fields, as find_callers lists them there. A base constructor call that the compiler inserts is listed with the
   /// kind <see cref="OutgoingCallKind.BaseConstructor"/>, see <see cref="ImplicitCalls.FindImplicitBaseCall"/>, except
   /// a call of object's constructor, which find_callers does not list. The calls of that base call's params collection
   /// are listed.
   /// The operand of nameof and an attribute name a member without calling it, so neither is listed. A method group is
   /// listed with the kind <see cref="OutgoingCallKind.MethodGroup"/>, though handing it over calls nothing. A foreach
   /// that the compiler runs by index lists none of the enumerator members it binds to, see
   /// <see cref="ImplicitCalls.LoopsByIndex"/>.
   /// </remarks>
   public static async Task<List<OutgoingCall>> FindAsync(IMethodSymbol method, Solution solution, CancellationToken cancellationToken)
   {
      var implementation = method.PartialImplementationPart ?? method;
      var calls = new CallList(solution);
      var callsBaseImplicitly = implementation is { MethodKind: MethodKind.Constructor, ContainingType: { TypeKind: TypeKind.Class, BaseType.SpecialType: not SpecialType.System_Object } };
      foreach (var reference in GetDeclarations(implementation))
      {
         if (await GetSemanticModelAsync(solution, implementation, reference.SyntaxTree, cancellationToken) is not { } model)
            continue;

         var declaration = await reference.GetSyntaxAsync(cancellationToken);
         var (roots, ownCandidates) = GetCode(declaration);
         foreach (var root in roots)
         {
            if (model.GetOperation(root, cancellationToken) is { } operation)
               AddOperationCalls(model, operation, calls);

            var candidates = root.DescendantNodesAndSelf().Where(node => ImplicitCalls.IsCandidate(node, AllShapes));
            foreach (var site in ImplicitCalls.Find(model, root, candidates, AllShapes, cancellationToken).Where(site => site.IsRun))
               calls.Add(model, site, GetKind(site.Shape));
         }

         // An implicit base call's params collection has no operation, so the declaration's own nodes hold it.
         foreach (var site in ImplicitCalls.Find(model, declaration, ownCandidates, ImplicitCallShapes.CollectionExpression, cancellationToken).Where(site => site.IsRun))
            calls.Add(model, site, GetKind(site.Shape));

         if (callsBaseImplicitly && ImplicitCalls.FindImplicitBaseCall(model, declaration, cancellationToken) is { } baseCall)
            calls.Add(model, baseCall.Call.TargetMethod, baseCall.Site.GetLocation(), OutgoingCallKind.BaseConstructor);
      }

      return await calls.ToSourceOrderedListAsync(cancellationToken);
   }

   /// <summary>
   /// Returns the declarations that hold a method's code: those of the method, or for a class's implicitly declared
   /// parameterless constructor, the one that holds its base call, see
   /// <see cref="ImplicitCalls.GetImplicitConstructorDeclaration"/>.
   /// </summary>
   /// <remarks>
   /// The other implicitly declared methods, such as a record's generated members, have no code of their own in source.
   /// </remarks>
   private static IEnumerable<SyntaxReference> GetDeclarations(IMethodSymbol method) => method switch
   {
      { IsImplicitlyDeclared: false } => method.DeclaringSyntaxReferences,
      { MethodKind: MethodKind.Constructor, Parameters: [], ContainingType: { TypeKind: TypeKind.Class } type }
         => ImplicitCalls.GetImplicitConstructorDeclaration(type) is { } declaration ? [declaration] : [],
      _ => [],
   };

   /// <summary>
   /// Returns the semantic model of a tree that declares <paramref name="method"/>, or null when no project of the
   /// solution compiles it.
   /// </summary>
   /// <remarks>
   /// GetDocument returns no source-generated document, so the method's own compilation binds such a tree.
   /// </remarks>
   private static async Task<SemanticModel?> GetSemanticModelAsync(Solution solution, IMethodSymbol method, SyntaxTree tree, CancellationToken cancellationToken)
   {
      if (solution.GetDocument(tree) is { } document)
         return await document.GetSemanticModelAsync(cancellationToken);

      return solution.GetProject(method.ContainingAssembly, cancellationToken) is { } project
         && await project.GetCompilationAsync(cancellationToken) is { } compilation
         && compilation.ContainsSyntaxTree(tree)
            ? compilation.GetSemanticModel(tree)
            : null;
   }

   /// <summary>
   /// Returns the kind of the calls that code of <paramref name="shape"/> makes.
   /// </summary>
   internal static OutgoingCallKind GetKind(ImplicitCallShapes shape) => shape switch
   {
      ImplicitCallShapes.PositionalPattern => OutgoingCallKind.PositionalPattern,
      ImplicitCallShapes.Await => OutgoingCallKind.Await,
      ImplicitCallShapes.AsyncForEach or ImplicitCallShapes.ForEachDispose or ImplicitCallShapes.ForEach => OutgoingCallKind.ForEach,
      ImplicitCallShapes.Deconstruction => OutgoingCallKind.Deconstruction,
      ImplicitCallShapes.CollectionInitializer => OutgoingCallKind.CollectionInitializer,
      ImplicitCallShapes.AsyncUsing or ImplicitCallShapes.Using => OutgoingCallKind.Using,
      ImplicitCallShapes.Query => OutgoingCallKind.Query,
      ImplicitCallShapes.InterpolatedStringHandler => OutgoingCallKind.InterpolatedStringHandler,
      ImplicitCallShapes.Fixed => OutgoingCallKind.Fixed,
      ImplicitCallShapes.IndexOrRange => OutgoingCallKind.IndexOrRange,
      ImplicitCallShapes.ListPattern => OutgoingCallKind.ListPattern,
      ImplicitCallShapes.DelegateInvoke => OutgoingCallKind.DelegateInvoke,
      ImplicitCallShapes.Conversion => OutgoingCallKind.Conversion,
      ImplicitCallShapes.TrueOrFalse => OutgoingCallKind.TrueOrFalse,
      ImplicitCallShapes.TupleEquality => OutgoingCallKind.TupleEquality,
      ImplicitCallShapes.CollectionExpression => OutgoingCallKind.CollectionExpression,
      ImplicitCallShapes.AsyncMethodBuilder => OutgoingCallKind.AsyncMethodBuilder,
      ImplicitCallShapes.CompoundAssignment => OutgoingCallKind.CompoundAssignment,
      ImplicitCallShapes.Spread => OutgoingCallKind.Spread,
      _ => throw new InvalidOperationException($"Unexpected shape: {shape}"),
   };

   /// <summary>
   /// Returns the code of a declaration whose calls count as its method's: the roots to walk, and the nodes that only
   /// the implicit base call reads.
   /// </summary>
   /// <remarks>
   /// A primary constructor's declaration is its type, whose members are not its code. Top-level statements share their
   /// file with types.
   /// </remarks>
   private static (IReadOnlyList<SyntaxNode> Roots, IReadOnlyList<SyntaxNode> OwnCandidates) GetCode(SyntaxNode declaration) => declaration switch
   {
      TypeDeclarationSyntax type => ([.. type.BaseList?.Types.OfType<PrimaryConstructorBaseTypeSyntax>() ?? []], [type]),
      CompilationUnitSyntax unit => ([.. unit.Members.OfType<GlobalStatementSyntax>()], []),
      _ => ([declaration], []),
   };

   private static void AddOperationCalls(SemanticModel model, IOperation root, CallList calls)
   {
      var pending = new Stack<IOperation>([root]);
      while (pending.TryPop(out var operation))
      {
         if (operation is INameOfOperation)
            continue;

         AddCallsOf(model, operation, calls);
         foreach (var child in operation.ChildOperations.Reverse())
            pending.Push(child);
      }
   }

   /// <summary>
   /// Adds the calls that one operation makes and that find-references reports, without those of its children and
   /// those that <see cref="ImplicitCalls"/> lists.
   /// </summary>
   private static void AddCallsOf(SemanticModel model, IOperation operation, CallList calls)
   {
      switch (operation)
      {
         case IInvocationOperation { IsImplicit: false } invocation when !IsUnnamedInvoke(model, invocation):
            calls.Add(model, invocation.TargetMethod, GetNameLocation(invocation.Syntax), OutgoingCallKind.Explicit);
            break;
         case IObjectCreationOperation { IsImplicit: false, Constructor: { } constructor } creation:
            calls.Add(model, constructor, GetNameLocation(creation.Syntax), OutgoingCallKind.Explicit);
            break;
         // A delegate creation written with new calls the delegate's constructor, as find-callers lists it.
         case IDelegateCreationOperation { Type: INamedTypeSymbol { TypeKind: TypeKind.Delegate, InstanceConstructors: [var constructor] }, Syntax: BaseObjectCreationExpressionSyntax creation }:
            calls.Add(model, constructor, GetNameLocation(creation), OutgoingCallKind.Explicit);
            break;
         case IPropertyReferenceOperation { IsImplicit: false } reference:
            calls.Add(model, reference.Property, GetNameLocation(reference.Syntax), OutgoingCallKind.Explicit);
            break;
         // ImplicitCalls lists the Length, Count and Slice of an index or range access.
         case IImplicitIndexerReferenceOperation { IndexerSymbol: IPropertySymbol indexer } access:
            calls.Add(model, indexer, GetNameLocation(access.Syntax), OutgoingCallKind.Explicit);
            break;
         case IEventReferenceOperation { IsImplicit: false } reference:
            calls.Add(model, reference.Event, GetNameLocation(reference.Syntax), OutgoingCallKind.Explicit);
            break;
         case IMethodReferenceOperation { IsImplicit: false } reference:
            calls.Add(model, reference.Method, GetNameLocation(reference.Syntax), OutgoingCallKind.MethodGroup);
            break;
         case IBinaryOperation { IsImplicit: false, OperatorMethod: { } method, Syntax: BinaryExpressionSyntax binary }:
            calls.Add(model, method, binary.OperatorToken.GetLocation(), OutgoingCallKind.Operator);
            break;
         case IUnaryOperation { IsImplicit: false, OperatorMethod: { } method, Syntax: PrefixUnaryExpressionSyntax unary }:
            calls.Add(model, method, unary.OperatorToken.GetLocation(), OutgoingCallKind.Operator);
            break;
         // ImplicitCalls lists the instance operators of compound assignments, ++ and --.
         case IIncrementOrDecrementOperation { OperatorMethod: { IsStatic: true } method } step:
            calls.Add(model, method, GetOperatorToken(step.Syntax).GetLocation(), OutgoingCallKind.Operator);
            break;
         case ICompoundAssignmentOperation { OperatorMethod: { IsStatic: true } method, Syntax: AssignmentExpressionSyntax assignment }:
            calls.Add(model, method, assignment.OperatorToken.GetLocation(), OutgoingCallKind.Operator);
            break;
         // ImplicitCalls lists the conversions that no cast names.
         case IConversionOperation { OperatorMethod: { } method } conversion when GetCast(conversion) is { } cast:
            calls.Add(model, method, cast.Syntax.GetLocation(), OutgoingCallKind.Conversion);
            break;
         case ICollectionExpressionOperation { Syntax: CollectionExpressionSyntax syntax, ConstructMethod: { } construct }:
            calls.Add(model, construct, syntax.GetLocation(), OutgoingCallKind.CollectionExpression);
            break;
      }
   }

   /// <summary>
   /// Returns whether the invocation calls a delegate without naming Invoke, which <see cref="ImplicitCalls"/> lists.
   /// </summary>
   private static bool IsUnnamedInvoke(SemanticModel model, IInvocationOperation invocation) =>
      invocation.TargetMethod.MethodKind == MethodKind.DelegateInvoke
      && invocation.Syntax is InvocationExpressionSyntax syntax
      && model.GetSymbolInfo(syntax.Expression).Symbol is not IMethodSymbol { MethodKind: MethodKind.DelegateInvoke };

   /// <summary>
   /// Returns the explicit conversion that <paramref name="conversion"/> is or is chained under, or null when no cast
   /// names it.
   /// </summary>
   private static IConversionOperation? GetCast(IConversionOperation conversion)
   {
      for (IOperation? current = conversion; current is IConversionOperation chained; current = current.Parent)
      {
         if (!chained.IsImplicit)
            return chained;
      }

      return null;
   }

   private static SyntaxToken GetOperatorToken(SyntaxNode syntax) => syntax switch
   {
      PrefixUnaryExpressionSyntax prefix => prefix.OperatorToken,
      PostfixUnaryExpressionSyntax postfix => postfix.OperatorToken,
      _ => syntax.GetFirstToken(),
   };

   /// <summary>
   /// Returns where find-references reports the member that the syntax names: the name token, the <c>new</c>
   /// of a target-typed creation, the keyword of a constructor initializer, or an empty span at the bracket of an
   /// element access.
   /// </summary>
   private static Location GetNameLocation(SyntaxNode syntax) => syntax switch
   {
      InvocationExpressionSyntax invocation => GetNameLocation(invocation.Expression),
      MemberAccessExpressionSyntax access => access.Name.Identifier.GetLocation(),
      MemberBindingExpressionSyntax binding => binding.Name.Identifier.GetLocation(),
      ObjectCreationExpressionSyntax creation => GetNameLocation(creation.Type),
      ImplicitObjectCreationExpressionSyntax creation => creation.NewKeyword.GetLocation(),
      ConstructorInitializerSyntax initializer => initializer.ThisOrBaseKeyword.GetLocation(),
      PrimaryConstructorBaseTypeSyntax baseType => GetNameLocation(baseType.Type),
      ElementAccessExpressionSyntax access => AtStart(access.ArgumentList),
      ElementBindingExpressionSyntax binding => AtStart(binding.ArgumentList),
      ImplicitElementAccessSyntax access => AtStart(access.ArgumentList),
      QualifiedNameSyntax name => name.Right.Identifier.GetLocation(),
      AliasQualifiedNameSyntax name => name.Name.Identifier.GetLocation(),
      SimpleNameSyntax name => name.Identifier.GetLocation(),
      NullableTypeSyntax nullable => GetNameLocation(nullable.ElementType),
      _ => syntax.GetLocation(),
   };

   private static Location AtStart(SyntaxNode node) => node.SyntaxTree.GetLocation(new TextSpan(node.SpanStart, 0));

   /// <summary>
   /// The calls of one method, each callee listed once at each site.
   /// </summary>
   private sealed class CallList(Solution solution)
   {
      private readonly List<(SemanticModel Model, ISymbol Callee, Location Location, OutgoingCallKind Kind, ImplicitCallSite? Site)> _found = [];
      private readonly ReferenceSearch.CallTargets _callTargets = new(solution);

      /// <summary>
      /// Adds a call that binds to <paramref name="callee"/>, see <see cref="ToSourceOrderedListAsync"/>.
      /// </summary>
      public void Add(SemanticModel model, ISymbol? callee, Location location, OutgoingCallKind kind) =>
         Add(model, callee, location, kind, site: null);

      /// <summary>
      /// Adds a call that the compiler inserts, see <see cref="ToSourceOrderedListAsync"/>.
      /// </summary>
      public void Add(SemanticModel model, ImplicitCallSite site, OutgoingCallKind kind) =>
         Add(model, site.Member, site.Location, kind, site);

      private void Add(SemanticModel model, ISymbol? callee, Location location, OutgoingCallKind kind, ImplicitCallSite? site)
      {
         if (callee is not null)
            _found.Add((model, ToCompilation(callee.OriginalDefinition, model.Compilation, solution), location, kind, site));
      }

      /// <summary>
      /// Returns the calls, each under its callee: the method's calls under the bound members and the members they
      /// override or implement, then those under the overrides and implementations of the bound members, the members that
      /// share one with a bound member and the re-implementations, each part sorted by file path and then by position.
      /// </summary>
      /// <remarks>
      /// A call is listed under the member it binds to, whatever declares it, and with the kind of the site and
      /// <see cref="OutgoingCall.Through"/> under each member of <see cref="ReferenceSearch.CallTargets"/>, whether
      /// the code names the callee or the compiler inserts the call. A user-defined conversion has the kind Conversion
      /// whatever code inserts it, so both sources give a site one kind. An inserted Dispose or DisposeAsync call that
      /// binds to a type's implementation of an interface member is also listed under each re-implementation of it,
      /// through the interface member, see <see cref="ReferenceSearch.CallTargets.FindReimplementationsAsync"/>.
      /// <para>
      /// At one site, the bound member comes first, then the members it overrides or implements in the order of
      /// <see cref="ReferenceSearch.CallTargets.FindBaseMembersAsync"/>. A call on an object member is listed under
      /// every override in the solution, so the overrides and implementations, the members that share one and the
      /// re-implementations come last and a limit cuts them first.
      /// </para>
      /// <para>
      /// A site can make several calls into one hierarchy, as a nested deconstruction does. A member that one of them
      /// binds to is then listed as a direct call. A member that overrides one bound member and is overridden by another
      /// is listed through the one it overrides, as find_callers lists it, see
      /// GetOutgoingCallsToolTests.OutgoingCallsAndFindCallers_NestedDeconstructions_ListEachOtherWithTheSameThrough.
      /// </para>
      /// </remarks>
      public async Task<List<OutgoingCall>> ToSourceOrderedListAsync(CancellationToken cancellationToken)
      {
         const int OverrideRank = int.MaxValue;
         var calls = new List<(OutgoingCall Call, int Rank)>();
         var sites = new HashSet<(ISymbol Callee, Location Location)>(SiteKeyComparer.Instance);
         var bound = new List<(SemanticModel Model, ISymbol Callee, Location Location, OutgoingCallKind Kind, ImplicitCallSite? Site)>();
         foreach (var (model, callee, location, foundKind, site) in _found)
         {
            var kind = callee is IMethodSymbol { MethodKind: MethodKind.Conversion } ? OutgoingCallKind.Conversion : foundKind;
            Add(callee, location, kind, through: null, rank: 0);
            bound.Add((model, callee, location, kind, site));
         }

         foreach (var (model, callee, location, kind, _) in bound)
         {
            foreach (var target in await _callTargets.FindOverridesAndImplementationsAsync(callee, location, cancellationToken))
               Add(ToCompilation(target, model.Compilation, solution), location, kind, callee, OverrideRank);
         }

         foreach (var (model, callee, location, kind, _) in bound)
         {
            var baseMembers = await _callTargets.FindBaseMembersAsync(callee, location, cancellationToken);
            for (var index = 0; index < baseMembers.Count; index++)
               Add(ToCompilation(baseMembers[index], model.Compilation, solution), location, kind, callee, index + 1);
         }

         foreach (var (model, callee, location, kind, site) in bound)
         {
            foreach (var target in await _callTargets.FindSharingMembersAsync(callee, location, cancellationToken))
               Add(ToCompilation(target, model.Compilation, solution), location, kind, callee, OverrideRank);

            if (site?.InterfaceMember is { } interfaceMember)
            {
               foreach (var target in await _callTargets.FindReimplementationsAsync(interfaceMember, site.Receiver, location, cancellationToken))
                  Add(ToCompilation(target, model.Compilation, solution), location, kind, interfaceMember, OverrideRank);
            }
         }

         return
         [
            .. calls
               .OrderBy(entry => entry.Rank == OverrideRank)
               .ThenBy(entry => entry.Call.Location.SourceTree?.FilePath, StringComparer.Ordinal)
               .ThenBy(entry => entry.Call.Location.SourceSpan.Start)
               .ThenBy(entry => entry.Rank)
               .ThenBy(entry => entry.Call.Callee.ToDisplayString(), StringComparer.Ordinal)
               .ThenBy(entry => entry.Call.Kind)
               .ThenBy(entry => entry.Call.Callee.Locations.FirstOrDefault()?.SourceTree?.FilePath, StringComparer.Ordinal)
               .ThenBy(entry => entry.Call.Callee.Locations.FirstOrDefault()?.SourceSpan.Start)
               .Select(entry => entry.Call),
         ];

         void Add(ISymbol target, Location location, OutgoingCallKind kind, ISymbol? through, int rank)
         {
            if (sites.Add((target, location)))
               calls.Add((new OutgoingCall(target, location, kind, through), rank));
         }
      }
   }

   /// <summary>
   /// Returns the symbol of <paramref name="compilation"/> for a copy of it in another compilation of its code: a
   /// project that compiles the same file, as for another target framework, or the copy that ImplicitCalls binds in
   /// to write out an implicit base call.
   /// </summary>
   /// <returns>The symbol of the compilation, or <paramref name="symbol"/> when the compilation has no copy of it.</returns>
   /// <remarks>
   /// A copy shares the documentation ID and the declaration's file and span, as an #if can leave out the declaration
   /// in one project while another declaration there has the same ID. The copy that ImplicitCalls binds in is declared
   /// in a tree outside the solution, whose spans can differ, so the ID alone decides for it.
   /// </remarks>
   private static ISymbol ToCompilation(ISymbol symbol, Compilation compilation, Solution solution)
   {
      if (symbol.ContainingAssembly is not { } assembly
         || SymbolEqualityComparer.Default.Equals(assembly, compilation.Assembly)
         || (assembly.Name != compilation.AssemblyName && !IsCompiledBy(symbol, compilation))
         || symbol.GetDocumentationCommentId() is not { } id
         || DocumentationCommentId.GetFirstSymbolForDeclarationId(id, compilation) is not { } own)
         return symbol;

      var isWrittenOut = symbol.Locations.Any(location => location.SourceTree is { } tree && solution.GetDocumentId(tree) is null);
      return isWrittenOut || ReferenceSearch.HaveSameDeclaration(own, symbol) ? own : symbol;
   }

   private static bool IsCompiledBy(ISymbol symbol, Compilation compilation) =>
      symbol.Locations.Any(location => location.SourceTree is { FilePath.Length: > 0 } tree
         && compilation.SyntaxTrees.Any(compiled => PathUtils.NameSameFile(compiled, tree)));

   /// <summary>
   /// Compares calls by callee and site, with the copies of one declaration in the projects that compile its file as
   /// one callee.
   /// </summary>
   private sealed class SiteKeyComparer : IEqualityComparer<(ISymbol Callee, Location Location)>
   {
      public static readonly SiteKeyComparer Instance = new();

      public bool Equals((ISymbol Callee, Location Location) first, (ISymbol Callee, Location Location) second) =>
         ReferenceSearch.DeclarationComparer.Instance.Equals(first.Callee, second.Callee)
         && ReferenceSearch.SiteComparer.Instance.Equals(first.Location, second.Location);

      public int GetHashCode((ISymbol Callee, Location Location) key) =>
         HashCode.Combine(ReferenceSearch.DeclarationComparer.Instance.GetHashCode(key.Callee), ReferenceSearch.SiteComparer.Instance.GetHashCode(key.Location));
   }
}
