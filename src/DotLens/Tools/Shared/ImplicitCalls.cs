using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace DotLens.Tools.Shared;

/// <summary>
/// The kinds of code in which the compiler inserts calls that <see cref="Microsoft.CodeAnalysis.FindSymbols.SymbolFinder"/>
/// does not report. Each kind names the code that a scan for such calls visits.
/// </summary>
[Flags]
internal enum ImplicitCallShapes
{
   None = 0,

   /// <summary>The Deconstruct call of a positional or var pattern.</summary>
   PositionalPattern = 1 << 0,

   /// <summary>The awaiter members that an await calls, and the GetAwaiter of await foreach and await using.</summary>
   Await = 1 << 1,

   /// <summary>The GetAsyncEnumerator, MoveNextAsync and DisposeAsync calls of await foreach.</summary>
   AsyncForEach = 1 << 2,

   /// <summary>The Dispose call of a foreach.</summary>
   ForEachDispose = 1 << 3,

   /// <summary>The DisposeAsync call of await using.</summary>
   AsyncUsing = 1 << 4,

   /// <summary>The query pattern methods that query syntax calls.</summary>
   Query = 1 << 5,

   /// <summary>The constructor and append methods of an interpolated string handler.</summary>
   InterpolatedStringHandler = 1 << 6,

   /// <summary>The GetPinnableReference call of a fixed statement.</summary>
   Fixed = 1 << 7,

   /// <summary>The Length or Count and the Slice of an index or range access.</summary>
   IndexOrRange = 1 << 8,

   /// <summary>The Length or Count, the indexer and the Slice of a list pattern.</summary>
   ListPattern = 1 << 9,

   /// <summary>The Invoke of a delegate that code calls without naming Invoke.</summary>
   DelegateInvoke = 1 << 10,

   /// <summary>A user-defined conversion without a cast.</summary>
   Conversion = 1 << 11,

   /// <summary>The operator true or operator false that a condition, <c>&amp;&amp;</c> or <c>||</c> calls.</summary>
   TrueOrFalse = 1 << 12,

   /// <summary>The Dispose call of a using on a value whose type is a type parameter.</summary>
   TypeParameterUsing = 1 << 13,
}

/// <summary>
/// A call that the compiler inserts: where it sits and the member it calls.
/// </summary>
/// <param name="Location">The token or the expression that makes the call.</param>
/// <param name="Member">The member that the call binds to.</param>
/// <param name="Receiver">The static type of the value that the call is made on, or null when the call has no such
/// value or its type is not known.</param>
internal sealed record ImplicitCallSite(Location Location, ISymbol Member, ITypeSymbol? Receiver);

/// <summary>
/// Finds the calls that the compiler inserts and that <see cref="Microsoft.CodeAnalysis.FindSymbols.SymbolFinder"/>
/// does not report, each with the member it calls.
/// </summary>
/// <remarks>
/// Each call sits at the code that makes it, such as the await keyword of an await, the foreach keyword, the keyword
/// of a query clause, the bracket of an index or a list pattern, or the expression that a conversion converts. Each call
/// also has the static type of the value it is made on, which decides which implementations an interface member can
/// reach.
/// </remarks>
internal static class ImplicitCalls
{
   private const string InterpolatedStringHandlerAttribute = "System.Runtime.CompilerServices.InterpolatedStringHandlerAttribute";

   /// <summary>
   /// Returns the kinds of code that can call <paramref name="symbol"/> without naming it.
   /// </summary>
   /// <remarks>
   /// A get accessor counts as its property. The name decides for pattern members, as the compiler looks them up by
   /// name.
   /// </remarks>
   public static ImplicitCallShapes GetShapes(ISymbol symbol) => symbol switch
   {
      IMethodSymbol { MethodKind: MethodKind.PropertyGet, AssociatedSymbol: IPropertySymbol property } => GetShapes(property),
      IMethodSymbol { MethodKind: MethodKind.Conversion } => ImplicitCallShapes.Conversion,
      IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } => ImplicitCallShapes.DelegateInvoke,
      IMethodSymbol { MethodKind: MethodKind.Constructor, ContainingType: { } type } =>
         type.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == InterpolatedStringHandlerAttribute)
            ? ImplicitCallShapes.InterpolatedStringHandler
            : ImplicitCallShapes.None,
      IMethodSymbol method => GetPatternName(method) switch
      {
         WellKnownMemberNames.DeconstructMethodName => ImplicitCallShapes.PositionalPattern,
         WellKnownMemberNames.TrueOperatorName or WellKnownMemberNames.FalseOperatorName => ImplicitCallShapes.TrueOrFalse,
         "GetAwaiter" or "GetResult" or "OnCompleted" or "UnsafeOnCompleted" => ImplicitCallShapes.Await,
         "GetAsyncEnumerator" or "MoveNextAsync" => ImplicitCallShapes.AsyncForEach,
         "DisposeAsync" => ImplicitCallShapes.AsyncForEach | ImplicitCallShapes.AsyncUsing,
         "Dispose" => ImplicitCallShapes.ForEachDispose | ImplicitCallShapes.TypeParameterUsing,
         "Select" or "SelectMany" or "Where" or "Join" or "GroupJoin" or "OrderBy" or "OrderByDescending" or "ThenBy"
            or "ThenByDescending" or "GroupBy" or "Cast" => ImplicitCallShapes.Query,
         "AppendLiteral" or "AppendFormatted" => ImplicitCallShapes.InterpolatedStringHandler,
         "GetPinnableReference" => ImplicitCallShapes.Fixed,
         "Slice" => ImplicitCallShapes.IndexOrRange | ImplicitCallShapes.ListPattern,
         _ => ImplicitCallShapes.None,
      },
      IPropertySymbol { IsIndexer: true } => ImplicitCallShapes.ListPattern,
      IPropertySymbol property => (GetPatternName(property), property.Type.SpecialType) switch
      {
         ("IsCompleted", _) => ImplicitCallShapes.Await,
         ("Length" or "Count", SpecialType.System_Int32) => ImplicitCallShapes.IndexOrRange | ImplicitCallShapes.ListPattern,
         _ => ImplicitCallShapes.None,
      },
      _ => ImplicitCallShapes.None,
   };

   /// <summary>
   /// Returns the name that the compiler looks the member up by: the name of the interface member that an explicit
   /// implementation implements, or the member's own name.
   /// </summary>
   private static string GetPatternName(ISymbol member) => member switch
   {
      IMethodSymbol { ExplicitInterfaceImplementations: [var implemented, ..] } => implemented.Name,
      IPropertySymbol { ExplicitInterfaceImplementations: [var implemented, ..] } => implemented.Name,
      _ => member.Name,
   };

   /// <summary>
   /// Returns the nodes of <paramref name="root"/> that can hold a call of the given kinds, without a semantic model.
   /// </summary>
   /// <remarks>
   /// Conversions and operator true or false can sit in any expression, so for them <see cref="Find"/> also walks
   /// every operation of the document.
   /// </remarks>
   public static List<SyntaxNode> FindCandidates(SyntaxNode root, ImplicitCallShapes shapes) =>
      root.DescendantNodes().Where(node => (GetCandidateShapes(node) & shapes) != 0).ToList();

   public static bool NeedsOperations(ImplicitCallShapes shapes) =>
      (shapes & (ImplicitCallShapes.Conversion | ImplicitCallShapes.TrueOrFalse)) != 0;

   private static ImplicitCallShapes GetCandidateShapes(SyntaxNode node) => node switch
   {
      AwaitExpressionSyntax => ImplicitCallShapes.Await,
      CommonForEachStatementSyntax forEach when forEach.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword) =>
         ImplicitCallShapes.Await | ImplicitCallShapes.AsyncForEach | ImplicitCallShapes.Conversion,
      CommonForEachStatementSyntax => ImplicitCallShapes.ForEachDispose | ImplicitCallShapes.Conversion,
      UsingStatementSyntax @using when @using.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword) =>
         ImplicitCallShapes.Await | ImplicitCallShapes.AsyncUsing,
      UsingStatementSyntax => ImplicitCallShapes.TypeParameterUsing,
      LocalDeclarationStatementSyntax declaration
         when declaration.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword) && declaration.UsingKeyword.IsKind(SyntaxKind.UsingKeyword) =>
         ImplicitCallShapes.Await | ImplicitCallShapes.AsyncUsing,
      LocalDeclarationStatementSyntax declaration when declaration.UsingKeyword.IsKind(SyntaxKind.UsingKeyword) =>
         ImplicitCallShapes.TypeParameterUsing,
      QueryClauseSyntax or SelectOrGroupClauseSyntax or OrderingSyntax => ImplicitCallShapes.Query,
      InterpolatedStringExpressionSyntax => ImplicitCallShapes.InterpolatedStringHandler,
      FixedStatementSyntax => ImplicitCallShapes.Fixed,
      ElementAccessExpressionSyntax or ElementBindingExpressionSyntax => ImplicitCallShapes.IndexOrRange,
      ListPatternSyntax => ImplicitCallShapes.ListPattern,
      InvocationExpressionSyntax => ImplicitCallShapes.DelegateInvoke,
      RecursivePatternSyntax { PositionalPatternClause: not null } => ImplicitCallShapes.PositionalPattern,
      ParenthesizedVariableDesignationSyntax when IsVarPatternDesignation(node) => ImplicitCallShapes.PositionalPattern,
      AssignmentExpressionSyntax { Left: TupleExpressionSyntax or DeclarationExpressionSyntax } => ImplicitCallShapes.Conversion,
      _ => ImplicitCallShapes.None,
   };

   /// <summary>
   /// Returns whether the node is a parenthesized designation of a var pattern, at any depth. Each such designation
   /// deconstructs, and the semantic model binds its pattern operation to the designation.
   /// </summary>
   private static bool IsVarPatternDesignation(SyntaxNode node)
   {
      var outermost = node;
      while (outermost.Parent is ParenthesizedVariableDesignationSyntax enclosing)
         outermost = enclosing;

      return outermost.Parent is VarPatternSyntax;
   }

   /// <summary>
   /// Returns the calls that <paramref name="candidates"/> make, each with its location and the member it calls, and
   /// when <see cref="NeedsOperations"/> holds for <paramref name="shapes"/>, the conversions and operator true or
   /// false calls of the whole document.
   /// </summary>
   /// <remarks>
   /// A call can be listed more than once.
   /// </remarks>
   public static List<ImplicitCallSite> Find(
      SemanticModel model, SyntaxNode root, IEnumerable<SyntaxNode> candidates, ImplicitCallShapes shapes, CancellationToken cancellationToken)
   {
      var calls = new CallSites();
      var disposeCalls = new Dictionary<SyntaxNode, List<IInvocationOperation>>();
      foreach (var candidate in candidates)
         AddCalls(model, candidate, disposeCalls, calls, cancellationToken);

      if (NeedsOperations(shapes))
      {
         foreach (var operation in GetOperationRoots(model, root, cancellationToken).SelectMany(operation => operation.DescendantsAndSelf()))
            AddOperatorCalls(operation, calls);
      }

      return calls.Sites;
   }

   private sealed class CallSites
   {
      public List<ImplicitCallSite> Sites { get; } = [];

      public void Add(SyntaxNodeOrToken site, ISymbol? member, ITypeSymbol? receiver = null)
      {
         if (member is not null && site.GetLocation() is { } location)
            Sites.Add(new ImplicitCallSite(location, member, receiver));
      }
   }

   /// <summary>
   /// Returns the static types of the values that the implicit call at <paramref name="span"/> can be made on: the
   /// resources of a using, the collection and the enumerator of a foreach, the awaited value of an await, the values
   /// that a deconstruction deconstructs, or the collection of a collection initializer.
   /// </summary>
   /// <returns>The types, or an empty list when the code at the span is none of those.</returns>
   /// <remarks>
   /// The list can hold more types than the one call uses, as a site can make several calls.
   /// </remarks>
   public static List<ITypeSymbol> GetReceiverTypes(SemanticModel model, SyntaxNode root, TextSpan span, CancellationToken cancellationToken)
   {
      var types = new List<ITypeSymbol?>();
      var token = root.FindToken(span.Start);
      switch (token.Parent)
      {
         case UsingStatementSyntax @using:
            types.Add(@using.Expression is { } resource ? model.GetTypeInfo(resource, cancellationToken).Type : null);
            types.AddRange(DeclaredTypes(model, @using.Declaration, cancellationToken));
            break;
         case LocalDeclarationStatementSyntax declaration:
            types.AddRange(DeclaredTypes(model, declaration.Declaration, cancellationToken));
            break;
         case CommonForEachStatementSyntax forEach:
            // A loop over an array or a string runs by index, so it calls no enumerator member.
            var collection = model.GetTypeInfo(forEach.Expression, cancellationToken).Type;
            types.Add(collection);
            if (collection is not (IArrayTypeSymbol or { SpecialType: SpecialType.System_String }))
               types.Add(model.GetForEachStatementInfo(forEach).GetEnumeratorMethod?.ReturnType);
            break;
         case AwaitExpressionSyntax await:
            types.Add(model.GetTypeInfo(await.Expression, cancellationToken).Type);
            break;
         default:
            if (token.Parent?.FirstAncestorOrSelf<ForEachVariableStatementSyntax>() is { } loop && loop.Variable.SpanStart == span.Start)
            {
               var element = model.GetForEachStatementInfo(loop).ElementType;
               types.Add(element);
               AddDeconstructedTypes(model.GetDeconstructionInfo(loop), element, types);
            }
            else if (token.Parent?.FirstAncestorOrSelf<AssignmentExpressionSyntax>() is { } assignment && assignment.Left.SpanStart == span.Start)
            {
               var deconstructed = model.GetTypeInfo(assignment.Right, cancellationToken).Type;
               types.Add(deconstructed);
               AddDeconstructedTypes(model.GetDeconstructionInfo(assignment), deconstructed, types);
            }
            else if (token.Parent?.FirstAncestorOrSelf<InitializerExpressionSyntax>() is { RawKind: (int)SyntaxKind.CollectionInitializerExpression, Parent: { } creation })
            {
               types.Add(model.GetTypeInfo(creation, cancellationToken).Type);
            }

            break;
      }

      return [.. types.OfType<ITypeSymbol>()];
   }

   private static IEnumerable<ITypeSymbol?> DeclaredTypes(SemanticModel model, VariableDeclarationSyntax? declaration, CancellationToken cancellationToken) =>
      declaration?.Variables.Select(variable => (model.GetDeclaredSymbol(variable, cancellationToken) as ILocalSymbol)?.Type) ?? [];

   /// <summary>
   /// Adds the types that the nested Deconstruct calls of a deconstruction are made on: the out parameters of each
   /// Deconstruct that it calls, and the elements of each tuple that it splits, at any depth.
   /// </summary>
   /// <param name="info">The deconstruction of a value of <paramref name="source"/>.</param>
   /// <param name="source">The static type of the deconstructed value, or null when it is not known.</param>
   /// <param name="types">The list that the types are added to.</param>
   private static void AddDeconstructedTypes(DeconstructionInfo info, ITypeSymbol? source, List<ITypeSymbol?> types)
   {
      List<ITypeSymbol?> parts = info.Method is { } deconstruct
         ? [.. deconstruct.Parameters.Where(parameter => parameter.RefKind == RefKind.Out).Select(parameter => parameter.Type)]
         : source is INamedTypeSymbol { IsTupleType: true } tuple ? [.. tuple.TupleElements.Select(element => element.Type)] : [];
      types.AddRange(parts);

      // Each nested deconstruction splits the part at its position.
      for (var index = 0; index < info.Nested.Length; index++)
         AddDeconstructedTypes(info.Nested[index], index < parts.Count ? parts[index] : null, types);
   }

   private static void AddCalls(
      SemanticModel model,
      SyntaxNode node,
      Dictionary<SyntaxNode, List<IInvocationOperation>> disposeCalls,
      CallSites add,
      CancellationToken cancellationToken)
   {
      switch (node)
      {
         case AwaitExpressionSyntax await:
            AddAwaiterCalls(model, model.GetAwaitExpressionInfo(await), await.AwaitKeyword, includeGetAwaiter: false, add);
            break;
         case CommonForEachStatementSyntax forEach:
            AddForEachCalls(model, forEach, add);
            break;
         case UsingStatementSyntax @using:
            AddUsingCalls(model, @using, @using.AwaitKeyword, @using.UsingKeyword, [@using.Expression, .. @using.Declaration?.Variables ?? []], disposeCalls, add, cancellationToken);
            break;
         case LocalDeclarationStatementSyntax declaration:
            AddUsingCalls(model, declaration, declaration.AwaitKeyword, declaration.UsingKeyword, [.. declaration.Declaration.Variables], disposeCalls, add, cancellationToken);
            break;
         case QueryClauseSyntax clause:
            AddQueryClauseCalls(model, clause, add, cancellationToken);
            break;
         case SelectClauseSyntax select:
            add.Add(select.SelectKeyword, model.GetSymbolInfo(select, cancellationToken).Symbol, GetQueryReceiver(model, select, cancellationToken));
            break;
         case GroupClauseSyntax group:
            add.Add(group.GroupKeyword, model.GetSymbolInfo(group, cancellationToken).Symbol, GetQueryReceiver(model, group, cancellationToken));
            break;
         case OrderingSyntax ordering:
            add.Add(ordering, model.GetSymbolInfo(ordering, cancellationToken).Symbol, GetQueryReceiver(model, ordering, cancellationToken));
            break;
         case InterpolatedStringExpressionSyntax interpolatedString:
            AddInterpolatedStringHandlerCalls(model, interpolatedString, add, cancellationToken);
            break;
         case FixedStatementSyntax @fixed:
            foreach (var variable in @fixed.Declaration.Variables)
            {
               if (variable.Initializer?.Value is { } value)
                  add.Add(value, GetPinnableReference(model, value, cancellationToken), model.GetTypeInfo(value, cancellationToken).Type);
            }

            break;
         case ElementAccessExpressionSyntax or ElementBindingExpressionSyntax:
            if (Unwrap(model.GetOperation(node, cancellationToken), node) is IImplicitIndexerReferenceOperation access)
            {
               var bracket = node is ElementAccessExpressionSyntax elementAccess
                  ? elementAccess.ArgumentList.OpenBracketToken
                  : ((ElementBindingExpressionSyntax)node).ArgumentList.OpenBracketToken;
               add.Add(bracket, access.LengthSymbol, access.Instance?.Type);
               if (access.IndexerSymbol is IMethodSymbol slice)
                  add.Add(bracket, slice, access.Instance?.Type);
            }

            break;
         case ListPatternSyntax listPattern:
            if (model.GetOperation(listPattern, cancellationToken) is IListPatternOperation list)
            {
               add.Add(listPattern.OpenBracketToken, list.LengthSymbol, list.NarrowedType);
               add.Add(listPattern.OpenBracketToken, list.IndexerSymbol, list.NarrowedType);
            }

            foreach (var slicePattern in listPattern.Patterns.OfType<SlicePatternSyntax>())
            {
               if (model.GetOperation(slicePattern, cancellationToken) is ISlicePatternOperation slice)
                  add.Add(slicePattern.DotDotToken, slice.SliceSymbol, slice.InputType);
            }

            break;
         case InvocationExpressionSyntax invocation:
            // Code that names Invoke calls it explicitly, and find-references reports the name.
            if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } invoke
               && model.GetSymbolInfo(invocation.Expression, cancellationToken).Symbol is not IMethodSymbol { MethodKind: MethodKind.DelegateInvoke })
               add.Add(invocation.ArgumentList.OpenParenToken, invoke);

            break;
         case RecursivePatternSyntax or ParenthesizedVariableDesignationSyntax:
            // A positional pattern sits at the parentheses that deconstruct.
            if (model.GetOperation(node, cancellationToken) is IRecursivePatternOperation { DeconstructSymbol: IMethodSymbol deconstruct } recursive)
               add.Add(node is RecursivePatternSyntax { PositionalPatternClause: { } clause } ? clause : node, deconstruct, recursive.NarrowedType);

            break;
         case AssignmentExpressionSyntax assignment:
            AddDeconstructionConversions(model.GetDeconstructionInfo(assignment), assignment.Left, add);
            break;
         default:
            throw new InvalidOperationException($"Unexpected candidate: {node.Kind()}");
      }
   }

   /// <summary>
   /// Adds the awaiter members that an await calls.
   /// </summary>
   /// <remarks>
   /// The async method builder calls the awaiter's UnsafeOnCompleted when the awaiter implements
   /// ICriticalNotifyCompletion, and its OnCompleted otherwise. See <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Compilers/CSharp/Portable/Lowering/AsyncRewriter/AsyncMethodToStateMachineRewriter.cs#L646-L652">GenerateAwaitForIncompleteTask</see>.
   /// </remarks>
   private static void AddAwaiterCalls(
      SemanticModel model, AwaitExpressionInfo info, SyntaxToken site, bool includeGetAwaiter, CallSites add)
   {
      if (info.IsDynamic || info.GetAwaiterMethod is not { } getAwaiter)
         return;

      var awaiter = getAwaiter.ReturnType;
      if (includeGetAwaiter)
         add.Add(site, getAwaiter, getAwaiter.ReceiverType);

      add.Add(site, info.IsCompletedProperty, awaiter);
      add.Add(site, info.GetResultMethod, awaiter);

      var compilation = model.Compilation;
      var critical = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.ICriticalNotifyCompletion");
      var notify = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.INotifyCompletion");
      var (contract, name) = critical is not null && compilation.ClassifyCommonConversion(awaiter, critical).IsImplicit
         ? (critical, "UnsafeOnCompleted")
         : (notify, "OnCompleted");
      if (contract is not null && compilation.ClassifyCommonConversion(awaiter, contract).IsImplicit)
         add.Add(site, contract.GetMembers(name).FirstOrDefault(), awaiter);
   }

   /// <summary>
   /// Adds the calls of a foreach that find-references misses: GetAsyncEnumerator, MoveNextAsync, DisposeAsync and
   /// their awaiters for await foreach, Dispose for foreach, and the user-defined conversion of each element.
   /// </summary>
   private static void AddForEachCalls(SemanticModel model, CommonForEachStatementSyntax forEach, CallSites add)
   {
      var info = model.GetForEachStatementInfo(forEach);
      var enumerator = info.GetEnumeratorMethod?.ReturnType;

      // The compiler loops over an array or a string by index, without an enumerator to dispose.
      var loopsByIndex = model.GetTypeInfo(forEach.Expression).Type is IArrayTypeSymbol or { SpecialType: SpecialType.System_String };
      if (forEach.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword))
      {
         add.Add(forEach.AwaitKeyword, info.GetEnumeratorMethod, model.GetTypeInfo(forEach.Expression).Type);
         add.Add(forEach.AwaitKeyword, info.MoveNextMethod, enumerator);
         add.Add(forEach.AwaitKeyword, info.DisposeMethod, enumerator);
         AddAwaiterCalls(model, info.MoveNextAwaitableInfo, forEach.AwaitKeyword, includeGetAwaiter: true, add);
         AddAwaiterCalls(model, info.DisposeAwaitableInfo, forEach.AwaitKeyword, includeGetAwaiter: true, add);
      }
      else if (!loopsByIndex)
      {
         add.Add(forEach.ForEachKeyword, info.DisposeMethod, enumerator);
      }

      switch (forEach)
      {
         case ForEachStatementSyntax single:
            add.Add(single.Identifier, info.ElementConversion.MethodSymbol);
            add.Add(single.Identifier, info.CurrentConversion.MethodSymbol);
            break;
         case ForEachVariableStatementSyntax deconstruction:
            AddDeconstructionConversions(model.GetDeconstructionInfo(deconstruction), deconstruction.Variable, add);
            break;
         default:
            throw new InvalidOperationException($"Unexpected foreach: {forEach.Kind()}");
      }
   }

   /// <summary>
   /// Adds the calls of a using: for await using, the awaiter members and the DisposeAsync of each resource at the
   /// await keyword, and for using, the Dispose of each resource whose type is a type parameter at the using keyword.
   /// Find-references reports the Dispose of a using on a value of any other type itself.
   /// </summary>
   private static void AddUsingCalls(
      SemanticModel model,
      SyntaxNode statement,
      SyntaxToken awaitKeyword,
      SyntaxToken usingKeyword,
      IReadOnlyList<SyntaxNode?> resources,
      Dictionary<SyntaxNode, List<IInvocationOperation>> disposeCalls,
      CallSites add,
      CancellationToken cancellationToken)
   {
      if (awaitKeyword.IsKind(SyntaxKind.AwaitKeyword))
      {
         var info = statement is UsingStatementSyntax @using ? model.GetAwaitExpressionInfo(@using) : model.GetAwaitExpressionInfo((LocalDeclarationStatementSyntax)statement);
         AddAwaiterCalls(model, info, awaitKeyword, includeGetAwaiter: true, add);
         AddDisposeCalls(model, statement, awaitKeyword, resources, disposeCalls, add, cancellationToken);
      }
      else
      {
         AddDisposeCalls(model, statement, usingKeyword, resources, disposeCalls, add, cancellationToken, onTypeParameters: true);
      }
   }

   /// <summary>
   /// Adds the Dispose or DisposeAsync call of each resource of a using, at <paramref name="site"/>.
   /// </summary>
   /// <remarks>
   /// The semantic model does not expose the method, so the control flow graph of the enclosing body decides, where the
   /// compiler's lowering calls it on each resource. The graphs are kept by body in <paramref name="disposeCalls"/>.
   /// </remarks>
   private static void AddDisposeCalls(
      SemanticModel model,
      SyntaxNode statement,
      SyntaxToken site,
      IReadOnlyList<SyntaxNode?> resources,
      Dictionary<SyntaxNode, List<IInvocationOperation>> disposeCalls,
      CallSites add,
      CancellationToken cancellationToken,
      bool onTypeParameters = false)
   {
      if (onTypeParameters && !resources.Any(resource => GetResourceType(model, resource, cancellationToken) is ITypeParameterSymbol))
         return;

      var operation = model.GetOperation(statement, cancellationToken);
      while (operation?.Parent is { } parent)
         operation = parent;

      if (operation is null)
         return;

      if (!disposeCalls.TryGetValue(operation.Syntax, out var invocations))
      {
         invocations = [];
         if (CreateControlFlowGraph(operation, cancellationToken) is { } graph)
            AddImplicitInvocations(graph, invocations, cancellationToken);

         disposeCalls[operation.Syntax] = invocations;
      }

      foreach (var invocation in invocations.Where(invocation => resources.Contains(invocation.Syntax)))
      {
         var receiver = GetReceiverType(invocation.Instance);
         if (!onTypeParameters || receiver is ITypeParameterSymbol)
            add.Add(site, invocation.TargetMethod, receiver);
      }
   }

   private static ITypeSymbol? GetResourceType(SemanticModel model, SyntaxNode? resource, CancellationToken cancellationToken) => resource switch
   {
      ExpressionSyntax expression => model.GetTypeInfo(expression, cancellationToken).Type,
      VariableDeclaratorSyntax variable => (model.GetDeclaredSymbol(variable, cancellationToken) as ILocalSymbol)?.Type,
      _ => null,
   };

   private static ControlFlowGraph? CreateControlFlowGraph(IOperation root, CancellationToken cancellationToken) => root switch
   {
      IBlockOperation block => ControlFlowGraph.Create(block, cancellationToken),
      IMethodBodyOperation body => ControlFlowGraph.Create(body, cancellationToken),
      IConstructorBodyOperation body => ControlFlowGraph.Create(body, cancellationToken),
      IFieldInitializerOperation initializer => ControlFlowGraph.Create(initializer, cancellationToken),
      IPropertyInitializerOperation initializer => ControlFlowGraph.Create(initializer, cancellationToken),
      IParameterInitializerOperation initializer => ControlFlowGraph.Create(initializer, cancellationToken),
      _ => null,
   };

   private static void AddImplicitInvocations(ControlFlowGraph graph, List<IInvocationOperation> invocations, CancellationToken cancellationToken)
   {
      foreach (var block in graph.Blocks)
      {
         foreach (var operation in block.Operations.Append(block.BranchValue).OfType<IOperation>().SelectMany(operation => operation.DescendantsAndSelf()))
         {
            if (operation is IInvocationOperation { IsImplicit: true } invocation)
               invocations.Add(invocation);
            else if (operation is IFlowAnonymousFunctionOperation function)
               AddImplicitInvocations(graph.GetAnonymousFunctionControlFlowGraph(function, cancellationToken), invocations, cancellationToken);
         }
      }

      foreach (var localFunction in graph.LocalFunctions)
         AddImplicitInvocations(graph.GetLocalFunctionControlFlowGraph(localFunction, cancellationToken), invocations, cancellationToken);
   }

   /// <summary>
   /// Returns the type of the value that a call's receiver holds, looking through the implicit conversion to the
   /// interface that declares the member.
   /// </summary>
   private static ITypeSymbol? GetReceiverType(IOperation? instance) =>
      instance is IConversionOperation { IsImplicit: true, Operand: { } operand } ? operand.Type : instance?.Type;

   /// <summary>
   /// Adds the query pattern methods that a from, let, where or join clause calls: Cast for an explicit range variable
   /// type, at the type, and the clause's own method at its keyword.
   /// </summary>
   private static void AddQueryClauseCalls(
      SemanticModel model, QueryClauseSyntax clause, CallSites add, CancellationToken cancellationToken)
   {
      var info = model.GetQueryClauseInfo(clause, cancellationToken);
      switch (clause)
      {
         case FromClauseSyntax from:
            if (from.Type is { } fromType)
               add.Add(fromType, info.CastInfo.Symbol);
            add.Add(from.FromKeyword, info.OperationInfo.Symbol, GetQueryReceiver(model, from, cancellationToken));
            break;
         case JoinClauseSyntax join:
            if (join.Type is { } joinType)
               add.Add(joinType, info.CastInfo.Symbol);
            add.Add(join.JoinKeyword, info.OperationInfo.Symbol, GetQueryReceiver(model, join, cancellationToken));
            break;
         case LetClauseSyntax let:
            add.Add(let.LetKeyword, info.OperationInfo.Symbol, GetQueryReceiver(model, let, cancellationToken));
            break;
         case WhereClauseSyntax where:
            add.Add(where.WhereKeyword, info.OperationInfo.Symbol, GetQueryReceiver(model, where, cancellationToken));
            break;
         case OrderByClauseSyntax:
            // Each ordering of the clause calls its own method.
            break;
         default:
            throw new InvalidOperationException($"Unexpected query clause: {clause.Kind()}");
      }
   }

   /// <summary>
   /// Returns the type of the source that a query clause calls its method on, or null when the method is an extension
   /// method or the clause binds to no call.
   /// </summary>
   private static ITypeSymbol? GetQueryReceiver(SemanticModel model, SyntaxNode clause, CancellationToken cancellationToken) =>
      model.GetOperation(clause, cancellationToken) is IInvocationOperation { Instance: { } instance } ? instance.Type : null;

   /// <summary>
   /// Adds the handler constructor of an interpolated string that converts to a handler, at the whole string, and each
   /// append call, at the text or the interpolation that it appends.
   /// </summary>
   private static void AddInterpolatedStringHandlerCalls(
      SemanticModel model, InterpolatedStringExpressionSyntax syntax, CallSites add, CancellationToken cancellationToken)
   {
      if (model.GetOperation(syntax, cancellationToken) is not IInterpolatedStringOperation interpolatedString)
         return;

      // Strings joined with + build one handler, which the whole addition creates.
      var creation = interpolatedString.Parent;
      while (creation is IInterpolatedStringAdditionOperation)
         creation = creation.Parent;

      if (creation is not IInterpolatedStringHandlerCreationOperation handler)
         return;

      add.Add(handler.Syntax, (handler.HandlerCreation as IObjectCreationOperation)?.Constructor);
      foreach (var append in interpolatedString.Parts.OfType<IInterpolatedStringAppendOperation>())
         add.Add(append.Syntax, (append.AppendCall as IInvocationOperation)?.TargetMethod);
   }

   /// <summary>
   /// Returns the GetPinnableReference method that a fixed statement calls on the value, or null when it calls none.
   /// </summary>
   /// <remarks>
   /// The semantic model does not expose the method, so a call of it on the value is bound in its place. The compiler
   /// looks the method up as such a call does, extension methods included.
   /// </remarks>
   private static IMethodSymbol? GetPinnableReference(SemanticModel model, ExpressionSyntax value, CancellationToken cancellationToken)
   {
      if (model.GetTypeInfo(value, cancellationToken).Type is not INamedTypeSymbol { SpecialType: not SpecialType.System_String })
         return null;

      var call = SyntaxFactory.InvocationExpression(SyntaxFactory.MemberAccessExpression(
         SyntaxKind.SimpleMemberAccessExpression,
         SyntaxFactory.ParenthesizedExpression(value.WithoutTrivia()),
         SyntaxFactory.IdentifierName("GetPinnableReference")));
      return model.GetSpeculativeSymbolInfo(value.SpanStart, call, SpeculativeBindingOption.BindAsExpression).Symbol as IMethodSymbol;
   }

   /// <summary>
   /// Adds the user-defined conversion of each element of a deconstruction, at the element that receives the value.
   /// </summary>
   private static void AddDeconstructionConversions(DeconstructionInfo info, SyntaxNode target, CallSites add)
   {
      var site = target is DeclarationExpressionSyntax { Designation: SingleVariableDesignationSyntax designation } ? designation : target;
      add.Add(site, info.Conversion?.MethodSymbol);

      IReadOnlyList<SyntaxNode> elements = target switch
      {
         TupleExpressionSyntax tuple => [.. tuple.Arguments.Select(argument => argument.Expression)],
         DeclarationExpressionSyntax { Designation: ParenthesizedVariableDesignationSyntax designations } => designations.Variables,
         ParenthesizedVariableDesignationSyntax designations => designations.Variables,
         _ => [],
      };
      foreach (var (nested, element) in info.Nested.Zip(elements))
         AddDeconstructionConversions(nested, element, add);
   }

   /// <summary>
   /// Adds the user-defined conversions that no cast names, and the operator true or false that a condition,
   /// <c>&amp;&amp;</c> or <c>||</c> calls. Find-references reports the conversion of a cast itself.
   /// </summary>
   private static void AddOperatorCalls(IOperation operation, CallSites add)
   {
      switch (operation)
      {
         case IConversionOperation { OperatorMethod: { } conversion } converted when !IsInCast(converted):
            add.Add(converted.Syntax, conversion);
            break;
         case IUnaryOperation { OperatorKind: UnaryOperatorKind.True or UnaryOperatorKind.False, OperatorMethod: { } test } unary:
            add.Add(unary.Syntax, test);
            break;
         case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr, OperatorMethod: { } logical, Syntax: BinaryExpressionSyntax binary } shortCircuit:
            add.Add(binary.OperatorToken, GetShortCircuitTest(logical, shortCircuit.OperatorKind));
            break;
         case ICompoundAssignmentOperation compound:
            add.Add(compound.Target.Syntax, compound.InConversion.MethodSymbol);
            add.Add(compound.Target.Syntax, compound.OutConversion.MethodSymbol);
            break;
      }
   }

   private static bool IsInCast(IConversionOperation conversion)
   {
      for (IOperation? current = conversion; current is IConversionOperation chained; current = current.Parent)
      {
         if (!chained.IsImplicit)
            return true;
      }

      return false;
   }

   /// <summary>
   /// Returns the operator false that <c>&amp;&amp;</c>, or the operator true that <c>||</c>, calls on its left operand before
   /// the user-defined <paramref name="logical"/>, or null when the declaring type has none.
   /// </summary>
   /// <remarks>
   /// The compiler takes the test from the type that declares the logical operator. For an extension operator, that is
   /// any extension block of the static class that declares it.
   /// </remarks>
   private static IMethodSymbol? GetShortCircuitTest(IMethodSymbol logical, BinaryOperatorKind kind)
   {
      var name = kind == BinaryOperatorKind.ConditionalAnd ? WellKnownMemberNames.FalseOperatorName : WellKnownMemberNames.TrueOperatorName;
      IEnumerable<INamedTypeSymbol> owners = logical.ContainingType is { IsExtension: true, ContainingType: { } holder }
         ? holder.GetTypeMembers().Where(type => type.IsExtension)
         : [logical.ContainingType];
      return owners
         .SelectMany(owner => owner.GetMembers(name))
         .OfType<IMethodSymbol>()
         .FirstOrDefault(test => test.Parameters.Length == 1
            && SymbolEqualityComparer.Default.Equals(test.Parameters[0].Type.OriginalDefinition, logical.ReturnType.OriginalDefinition));
   }

   /// <summary>
   /// Returns the operations of the document's code: method bodies, initializers, attributes and top-level statements.
   /// </summary>
   /// <remarks>
   /// The operation of a type with a primary constructor holds only the constructor, so the walk continues into the
   /// type's members. It can then return an operation twice.
   /// </remarks>
   private static IEnumerable<IOperation> GetOperationRoots(SemanticModel model, SyntaxNode root, CancellationToken cancellationToken)
   {
      var pending = new Stack<SyntaxNode>([root]);
      while (pending.TryPop(out var node))
      {
         if (model.GetOperation(node, cancellationToken) is { } operation)
         {
            yield return operation;
            if (node is not (CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or BaseTypeDeclarationSyntax))
               continue;
         }

         foreach (var child in node.ChildNodes())
            pending.Push(child);
      }
   }

   /// <summary>
   /// Returns the operation below the implicit conversions that share <paramref name="syntax"/> with it.
   /// </summary>
   private static IOperation? Unwrap(IOperation? operation, SyntaxNode syntax)
   {
      while (operation is IConversionOperation { IsImplicit: true } conversion && conversion.Operand.Syntax == syntax)
         operation = conversion.Operand;

      return operation;
   }
}
