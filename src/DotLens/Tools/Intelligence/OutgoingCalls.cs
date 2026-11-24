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
   /// A call or method group that names a virtual, abstract or interface member, as an override or implementation of
   /// that member, abstract ones included, that find_callers lists the site under.
   /// </summary>
   Dispatch,

   /// <summary>
   /// A method group: a method that code hands over as a delegate or function pointer without calling it.
   /// </summary>
   MethodGroup,
}

/// <summary>
/// A call that a method makes: the member it calls, where, and how.
/// </summary>
/// <param name="Callee">The original definition of the member that the call binds to or of a member in source that it
/// overrides or implements, or for <see cref="OutgoingCallKind.Dispatch"/>, of the override or implementation that the
/// call reaches.</param>
/// <param name="Location">Where find_callers reports the call.</param>
/// <param name="Kind">How the code makes the call, or <see cref="OutgoingCallKind.Dispatch"/> for a member that the
/// call reaches by dispatch.</param>
internal sealed record OutgoingCall(ISymbol Callee, Location Location, OutgoingCallKind Kind);

/// <summary>
/// Finds the calls that a method makes, each at the site where find_callers reports a call.
/// </summary>
/// <remarks>
/// The operation tree gives the calls that find-references reports itself, and <see cref="ImplicitCalls"/> the calls
/// that the compiler inserts and find-references misses. A call or method group that names its callee is listed under
/// the member it binds to, whatever declares it, and under the members in source that find_callers lists it under: those
/// that the bound member overrides or implements, and its overrides and implementations, see
/// <see cref="ReferenceSearch.NamedCallTargets"/>. Any other call is listed under the members in source that it can
/// run, see <see cref="ReferenceSearch.FindInsertedCallTargetsAsync"/>, so the framework members that every await, async
/// method or interpolated string calls stay out.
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
   /// fields, and its implicit base constructor call is not listed, as find_callers lists neither under the constructor.
   /// The calls of that base call's params collection are listed.
   /// The operand of nameof and an attribute name a member without calling it, so neither is listed. A method group is
   /// listed with the kind <see cref="OutgoingCallKind.MethodGroup"/>, though handing it over calls nothing.
   /// </remarks>
   public static async Task<List<OutgoingCall>> FindAsync(IMethodSymbol method, Solution solution, CancellationToken cancellationToken)
   {
      var implementation = method.PartialImplementationPart ?? method;
      var calls = new CallList(solution);
      if (implementation.IsImplicitlyDeclared)
         return [];

      foreach (var reference in implementation.DeclaringSyntaxReferences)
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
            foreach (var site in ImplicitCalls.Find(model, root, candidates, AllShapes, cancellationToken))
               calls.Add(model, site.Member, site.Location, GetKind(site.Shape), site.Receiver is null ? [] : [site.Receiver]);
         }

         // A type declaration holds only the params collection of its implicit base call, a shape that walks no operations.
         foreach (var site in ImplicitCalls.Find(model, declaration, ownCandidates, ImplicitCallShapes.CollectionExpression, cancellationToken))
            calls.Add(model, site.Member, site.Location, GetKind(site.Shape), site.Receiver is null ? [] : [site.Receiver]);
      }

      return await calls.ToSourceOrderedListAsync(cancellationToken);
   }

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
      ImplicitCallShapes.AsyncForEach or ImplicitCallShapes.ForEachDispose => OutgoingCallKind.ForEach,
      ImplicitCallShapes.AsyncUsing or ImplicitCallShapes.TypeParameterUsing => OutgoingCallKind.Using,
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
   /// Adds the calls that one operation makes and that find-references reports, without those of its children.
   /// </summary>
   private static void AddCallsOf(SemanticModel model, IOperation operation, CallList calls)
   {
      switch (operation)
      {
         case IInvocationOperation { IsImplicit: true, Parent: IObjectOrCollectionInitializerOperation } add:
            calls.Add(model, add.TargetMethod, add.Syntax.GetLocation(), OutgoingCallKind.CollectionInitializer);
            break;
         case IInvocationOperation { IsImplicit: false } invocation when !IsUnnamedInvoke(model, invocation):
            calls.Add(model, invocation.TargetMethod, GetNameLocation(invocation.Syntax), OutgoingCallKind.Explicit);
            break;
         case IObjectCreationOperation { IsImplicit: false, Constructor: { } constructor } creation:
            calls.Add(model, constructor, GetNameLocation(creation.Syntax), OutgoingCallKind.Explicit);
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
         case IForEachLoopOperation { Syntax: CommonForEachStatementSyntax loop }:
            AddForEachCalls(model, loop, calls);
            break;
         case IAwaitOperation { Syntax: AwaitExpressionSyntax await } when model.GetAwaitExpressionInfo(await) is { IsDynamic: false } info:
            calls.Add(model, info.GetAwaiterMethod, await.AwaitKeyword.GetLocation(), OutgoingCallKind.Await);
            break;
         case IDeconstructionAssignmentOperation { Syntax: AssignmentExpressionSyntax assignment }:
            AddDeconstructCalls(model, model.GetDeconstructionInfo(assignment), assignment.Left.GetLocation(), calls);
            break;
         case IUsingOperation { Syntax: UsingStatementSyntax { AwaitKeyword.RawKind: (int)SyntaxKind.None } @using }:
            AddDisposeCalls(model, @using.UsingKeyword, [@using.Expression, .. @using.Declaration?.Variables ?? []], calls);
            break;
         case IUsingDeclarationOperation { Syntax: LocalDeclarationStatementSyntax { AwaitKeyword.RawKind: (int)SyntaxKind.None } declaration }:
            AddDisposeCalls(model, declaration.UsingKeyword, [.. declaration.Declaration.Variables], calls);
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
   /// Adds the GetEnumerator, MoveNext and Current of a foreach at its keyword, the Current of an await foreach at its
   /// await keyword, and the Deconstruct calls of a deconstructing foreach at its variable.
   /// </summary>
   /// <remarks>
   /// ImplicitCalls lists the other calls of await foreach and the Dispose of a foreach.
   /// </remarks>
   private static void AddForEachCalls(SemanticModel model, CommonForEachStatementSyntax loop, CallList calls)
   {
      var info = model.GetForEachStatementInfo(loop);
      if (loop.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword))
      {
         calls.Add(model, info.CurrentProperty, loop.AwaitKeyword.GetLocation(), OutgoingCallKind.ForEach);
      }
      else
      {
         var site = loop.ForEachKeyword.GetLocation();
         calls.Add(model, info.GetEnumeratorMethod, site, OutgoingCallKind.ForEach);
         calls.Add(model, info.MoveNextMethod, site, OutgoingCallKind.ForEach);
         calls.Add(model, info.CurrentProperty, site, OutgoingCallKind.ForEach);
      }

      if (loop is ForEachVariableStatementSyntax deconstruction)
         AddDeconstructCalls(model, model.GetDeconstructionInfo(deconstruction), deconstruction.Variable.GetLocation(), calls);
   }

   /// <summary>
   /// Adds the Deconstruct calls of a deconstruction and of each nested one, all at the outermost target.
   /// </summary>
   private static void AddDeconstructCalls(SemanticModel model, DeconstructionInfo info, Location site, CallList calls)
   {
      calls.Add(model, info.Method, site, OutgoingCallKind.Deconstruction);
      foreach (var nested in info.Nested)
         AddDeconstructCalls(model, nested, site, calls);
   }

   /// <summary>
   /// Adds the Dispose of each resource of a using whose type is not a type parameter, at the using keyword.
   /// </summary>
   /// <remarks>
   /// A resource that implements IDisposable calls IDisposable.Dispose on its type, and a ref struct its own Dispose.
   /// ImplicitCalls lists the Dispose of a resource whose type is a type parameter.
   /// </remarks>
   private static void AddDisposeCalls(SemanticModel model, SyntaxToken usingKeyword, IReadOnlyList<SyntaxNode?> resources, CallList calls)
   {
      var compilation = model.Compilation;
      var disposable = compilation.GetSpecialType(SpecialType.System_IDisposable);
      var dispose = disposable.GetMembers(nameof(IDisposable.Dispose)).FirstOrDefault();
      foreach (var resource in resources)
      {
         var type = resource switch
         {
            ExpressionSyntax expression => model.GetTypeInfo(expression).Type,
            VariableDeclaratorSyntax variable => (model.GetDeclaredSymbol(variable) as ILocalSymbol)?.Type,
            _ => null,
         };
         if (type is null or ITypeParameterSymbol)
            continue;

         var called = compilation.ClassifyCommonConversion(type, disposable).IsImplicit
            ? dispose
            : type.IsRefLikeType
               ? type.GetMembers(nameof(IDisposable.Dispose)).OfType<IMethodSymbol>().FirstOrDefault(method => method is { IsStatic: false, Parameters: [] })
               : null;
         calls.Add(model, called, usingKeyword.GetLocation(), OutgoingCallKind.Using, [type]);
      }
   }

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
      private readonly List<(SemanticModel Model, ISymbol Callee, Location Location, OutgoingCallKind Kind, IReadOnlyList<ITypeSymbol>? Receivers)> _found = [];
      private readonly ReferenceSearch.NamedCallTargets _namedCallTargets = new(solution);

      /// <summary>
      /// Adds a call that binds to <paramref name="callee"/>, see <see cref="ToSourceOrderedListAsync"/>.
      /// </summary>
      /// <param name="receivers">The static types of the values that a call the compiler inserts is made on, or null to
      /// take them from the code at the site, as find_callers does.</param>
      public void Add(SemanticModel model, ISymbol? callee, Location location, OutgoingCallKind kind, IReadOnlyList<ITypeSymbol>? receivers = null)
      {
         if (callee is not null)
            _found.Add((model, ToCompilation(callee.OriginalDefinition, model.Compilation, solution), location, kind, receivers));
      }

      /// <summary>
      /// Returns the calls, each under its callee: the calls that the method makes, then the
      /// <see cref="OutgoingCallKind.Dispatch"/> entries, each part sorted by file path and then by position.
      /// </summary>
      /// <remarks>
      /// A call or method group that names its callee is listed under the member it binds to, whatever declares it, and
      /// under each member of <see cref="ReferenceSearch.NamedCallTargets"/>. The members that the bound member overrides
      /// or implements take the kind of the site and follow it at the site in the order of
      /// <see cref="ReferenceSearch.NamedCallTargets.FindBaseMembersAsync"/>, so a limit cuts them before it. Its
      /// overrides and implementations take the kind Dispatch. A call that the compiler inserts is listed under each
      /// member in source that it can run, see <see cref="ReferenceSearch.FindInsertedCallTargetsAsync"/>. A user-defined
      /// conversion has the kind Conversion whatever code inserts it, so both sources give a site one kind.
      /// <para>
      /// A call on an object member can reach every override in the solution, so the Dispatch entries come last and a
      /// limit on the list cuts them first.
      /// </para>
      /// </remarks>
      public async Task<List<OutgoingCall>> ToSourceOrderedListAsync(CancellationToken cancellationToken)
      {
         var calls = new List<(OutgoingCall Call, int Rank)>();
         var sites = new HashSet<(ISymbol Callee, Location Location)>(SiteKeyComparer.Instance);
         var targetsByCall = new Dictionary<(ISymbol Callee, string Receivers), List<ISymbol>>();
         foreach (var (model, callee, location, foundKind, foundReceivers) in _found)
         {
            var kind = callee is IMethodSymbol { MethodKind: MethodKind.Conversion } ? OutgoingCallKind.Conversion : foundKind;
            IReadOnlyList<ISymbol> targets = [callee];
            IReadOnlyList<ISymbol> baseMembers = [];
            IReadOnlyList<ISymbol> dispatched = [];
            if (kind is OutgoingCallKind.Explicit or OutgoingCallKind.MethodGroup)
            {
               var document = solution.GetDocument(model.SyntaxTree);
               baseMembers = [.. (await _namedCallTargets.FindBaseMembersAsync(callee, document, location, cancellationToken)).Select(target => ToCompilation(target, model.Compilation, solution))];
               dispatched = [.. (await _namedCallTargets.FindAsync(callee, document, location, cancellationToken)).Select(target => ToCompilation(target, model.Compilation, solution))];
            }
            else
            {
               var receivers = foundReceivers
                  ?? ImplicitCalls.GetReceiverTypes(model, await model.SyntaxTree.GetRootAsync(cancellationToken), location.SourceSpan, cancellationToken);
               // The compiler creates a handler of exactly the type that its parameter names.
               var exact = kind == OutgoingCallKind.InterpolatedStringHandler;
               var key = (callee, $"{exact};{string.Join(";", receivers.Select(receiver => receiver.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)))}");
               if (!targetsByCall.TryGetValue(key, out var found))
                  targetsByCall[key] = found = await ReferenceSearch.FindInsertedCallTargetsAsync(callee, receivers, model.Compilation, solution, cancellationToken, exact);

               targets = [.. found.Select(target => ToCompilation(target, model.Compilation, solution))];
            }

            foreach (var target in targets)
               Add(target, location, kind, 0);

            for (var index = 0; index < baseMembers.Count; index++)
               Add(baseMembers[index], location, kind, index + 1);

            foreach (var target in dispatched)
               Add(target, location, OutgoingCallKind.Dispatch, 0);
         }

         return
         [
            .. calls
               .OrderBy(entry => entry.Call.Kind == OutgoingCallKind.Dispatch)
               .ThenBy(entry => entry.Call.Location.SourceTree?.FilePath, StringComparer.Ordinal)
               .ThenBy(entry => entry.Call.Location.SourceSpan.Start)
               .ThenBy(entry => entry.Rank)
               .ThenBy(entry => entry.Call.Callee.ToDisplayString(), StringComparer.Ordinal)
               .ThenBy(entry => entry.Call.Kind)
               .ThenBy(entry => entry.Call.Callee.Locations.FirstOrDefault()?.SourceTree?.FilePath, StringComparer.Ordinal)
               .ThenBy(entry => entry.Call.Callee.Locations.FirstOrDefault()?.SourceSpan.Start)
               .Select(entry => entry.Call),
         ];

         void Add(ISymbol target, Location location, OutgoingCallKind kind, int rank)
         {
            if (sites.Add((target, location)))
               calls.Add((new OutgoingCall(target, location, kind), rank));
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
         && compilation.SyntaxTrees.Any(compiled => string.Equals(compiled.FilePath, tree.FilePath, StringComparison.OrdinalIgnoreCase)));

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
