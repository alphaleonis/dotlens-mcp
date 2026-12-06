using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace DotLens.Tools.Shared;

/// <summary>
/// The kinds of code in which the compiler inserts calls. Each kind names the code that a scan for such calls visits.
/// </summary>
[Flags]
internal enum ImplicitCallShapes
{
   None = 0,

   /// <summary>The Deconstruct call of a positional or var pattern.</summary>
   PositionalPattern = 1 << 0,

   /// <summary>The GetAwaiter and the awaiter members that an await, await foreach or await using calls.</summary>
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

   /// <summary>
   /// The Dispose call of a using statement or declaration without await. Find-references reports some of these calls
   /// under another member than the one they bind to, see <see cref="ImplicitCalls.BindDispose"/>.
   /// </summary>
   Using = 1 << 13,

   /// <summary>The user-defined <c>==</c> or <c>!=</c> that a tuple equality calls for a pair of elements.</summary>
   TupleEquality = 1 << 14,

   /// <summary>
   /// The Add calls of a collection expression, and the constructor or builder method of a params collection.
   /// </summary>
   CollectionExpression = 1 << 15,

   /// <summary>The members of the async method builder that an async method, lambda or local function calls.</summary>
   AsyncMethodBuilder = 1 << 16,

   /// <summary>The instance compound assignment, increment or decrement operator that a compound assignment, ++ or -- calls.</summary>
   CompoundAssignment = 1 << 17,

   /// <summary>
   /// The Length or Count, and the GetEnumerator, MoveNext, Current and Dispose, that a spread of a collection expression
   /// calls on its operand.
   /// </summary>
   Spread = 1 << 18,

   /// <summary>The GetEnumerator, MoveNext and Current of a foreach, and the Current of await foreach.</summary>
   ForEach = 1 << 19,

   /// <summary>The Deconstruct calls of a deconstruction assignment or a deconstructing foreach.</summary>
   Deconstruction = 1 << 20,

   /// <summary>The Add call of each element of a collection initializer.</summary>
   CollectionInitializer = 1 << 21,
}

/// <summary>
/// A call that the compiler inserts: where it sits and the member it calls.
/// </summary>
/// <param name="Location">The token or the expression that makes the call.</param>
/// <param name="Member">The member that the call binds to.</param>
/// <param name="Receiver">The static type of the value that the call is made on, or null when the call has no such
/// value or its type is not known.</param>
/// <param name="Shape">The kind of code that makes the call.</param>
/// <param name="InterfaceMember">The interface member that the compiler calls when <paramref name="Member"/> is the
/// receiver type's implementation of it, see <see cref="ImplicitCalls.BindDispose"/>, or null when the call binds to the
/// member that the compiler calls.</param>
/// <param name="IsRun">Whether the compiled code makes the call. A foreach that the compiler runs by index binds to
/// enumerator members that it never calls, see <see cref="ImplicitCalls.LoopsByIndex"/>. Find-references lists such a
/// call, and the call tools do not.</param>
internal sealed record ImplicitCallSite(
   Location Location, ISymbol Member, ITypeSymbol? Receiver, ImplicitCallShapes Shape, IMethodSymbol? InterfaceMember = null, bool IsRun = true);

/// <summary>
/// A base constructor call that the compiler inserts, see <see cref="ImplicitCalls.FindImplicitBaseCall"/>.
/// </summary>
/// <param name="Model">The semantic model that holds <paramref name="Call"/>: the declaration's own, or that of a copy of
/// the compilation that writes out a call without syntax.</param>
/// <param name="Call">The call.</param>
/// <param name="Site">The name where find-callers reports the call.</param>
internal sealed record ImplicitBaseCall(SemanticModel Model, IInvocationOperation Call, SyntaxToken Site);

/// <summary>
/// Finds the calls that the compiler inserts, each with the member it calls.
/// </summary>
/// <remarks>
/// <see cref="Microsoft.CodeAnalysis.FindSymbols.SymbolFinder"/> reports some of these calls itself, such as those of a
/// foreach, a using, a deconstruction, an await's GetAwaiter and a collection initializer. It matches each only to the
/// framework member of the calling project's target framework, so a scan lists them too, and a search lists a site that
/// both report once.
/// <para>
/// Each call sits at the code that makes it, such as the await keyword of an await, the foreach keyword, the keyword
/// of a query clause, the bracket of an index or a list pattern, the operator of a tuple equality, the async keyword of
/// an async function, or the expression that a conversion converts. Each call
/// also has the static type of the value it is made on, which decides which implementations an interface member can
/// reach.
/// </para>
/// </remarks>
internal static class ImplicitCalls
{
   private const string InterpolatedStringHandlerAttribute = "System.Runtime.CompilerServices.InterpolatedStringHandlerAttribute";
   private const string AsyncMethodBuilderAttribute = "System.Runtime.CompilerServices.AsyncMethodBuilderAttribute";
   private const string CollectionBuilderAttribute = "System.Runtime.CompilerServices.CollectionBuilderAttribute";
   private const string InlineArrayAttribute = "System.Runtime.CompilerServices.InlineArrayAttribute";

   // Every search for a member that spreads call reads each spread, and each spread costs a speculative bind.
   private static readonly ConditionalWeakTable<Compilation, ConcurrentDictionary<SpreadElementSyntax, ImplicitCallSite[]>> SpreadCallsByCompilation = new();

   // The metadata names of the instance compound assignment, increment and decrement operators.
   private static readonly FrozenSet<string> CompoundAssignmentOperatorNames = FrozenSet.Create(
      WellKnownMemberNames.AdditionAssignmentOperatorName,
      WellKnownMemberNames.CheckedAdditionAssignmentOperatorName,
      WellKnownMemberNames.SubtractionAssignmentOperatorName,
      WellKnownMemberNames.CheckedSubtractionAssignmentOperatorName,
      WellKnownMemberNames.MultiplicationAssignmentOperatorName,
      WellKnownMemberNames.CheckedMultiplicationAssignmentOperatorName,
      WellKnownMemberNames.DivisionAssignmentOperatorName,
      WellKnownMemberNames.CheckedDivisionAssignmentOperatorName,
      WellKnownMemberNames.ModulusAssignmentOperatorName,
      WellKnownMemberNames.BitwiseAndAssignmentOperatorName,
      WellKnownMemberNames.BitwiseOrAssignmentOperatorName,
      WellKnownMemberNames.ExclusiveOrAssignmentOperatorName,
      WellKnownMemberNames.LeftShiftAssignmentOperatorName,
      WellKnownMemberNames.RightShiftAssignmentOperatorName,
      WellKnownMemberNames.UnsignedRightShiftAssignmentOperatorName,
      WellKnownMemberNames.IncrementAssignmentOperatorName,
      WellKnownMemberNames.CheckedIncrementAssignmentOperatorName,
      WellKnownMemberNames.DecrementAssignmentOperatorName,
      WellKnownMemberNames.CheckedDecrementAssignmentOperatorName);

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
         (type.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == InterpolatedStringHandlerAttribute)
            ? ImplicitCallShapes.InterpolatedStringHandler
            : ImplicitCallShapes.None)
         | (IsEnumerable(type) ? ImplicitCallShapes.CollectionExpression : ImplicitCallShapes.None),

      IMethodSymbol method =>
         GetPatternShapes(method) | (IsCollectionBuilder(method) ? ImplicitCallShapes.CollectionExpression : ImplicitCallShapes.None),
      IPropertySymbol { IsIndexer: true } => ImplicitCallShapes.ListPattern,
      IPropertySymbol property => (GetPatternName(property), property.Type.SpecialType) switch
      {
         ("IsCompleted", _) => ImplicitCallShapes.Await,
         ("Task", _) when IsAsyncMethodBuilder(property.ContainingType) => ImplicitCallShapes.AsyncMethodBuilder,
         ("Length" or "Count", SpecialType.System_Int32) => ImplicitCallShapes.IndexOrRange | ImplicitCallShapes.ListPattern | ImplicitCallShapes.Spread,
         ("Current", _) => ImplicitCallShapes.Spread | ImplicitCallShapes.ForEach,
         _ => ImplicitCallShapes.None,
      },
      _ => ImplicitCallShapes.None,
   };

   /// <summary>The kinds of code that can call a collection's Add without naming it.</summary>
   public const ImplicitCallShapes CollectionAddShapes = ImplicitCallShapes.CollectionExpression | ImplicitCallShapes.CollectionInitializer;

   private static ImplicitCallShapes GetPatternShapes(IMethodSymbol method) => GetPatternName(method) switch
   {
      var name when CompoundAssignmentOperatorNames.Contains(name) => ImplicitCallShapes.CompoundAssignment,
      WellKnownMemberNames.EqualityOperatorName or WellKnownMemberNames.InequalityOperatorName => ImplicitCallShapes.TupleEquality,
      "Add" when CanBeCollection(GetAddReceiver(method)) => CollectionAddShapes,
      "Create" when method is { IsStatic: true, Parameters: [] } && IsAsyncMethodBuilder(method.ContainingType) => ImplicitCallShapes.AsyncMethodBuilder,
      "Start" or "SetStateMachine" or "SetException" or "SetResult" or "AwaitOnCompleted" or "AwaitUnsafeOnCompleted"
         when !method.IsStatic && IsAsyncMethodBuilder(method.ContainingType) => ImplicitCallShapes.AsyncMethodBuilder,
      WellKnownMemberNames.DeconstructMethodName => ImplicitCallShapes.PositionalPattern | ImplicitCallShapes.Deconstruction,
      WellKnownMemberNames.TrueOperatorName or WellKnownMemberNames.FalseOperatorName => ImplicitCallShapes.TrueOrFalse,
      "GetAwaiter" or "GetResult" or "OnCompleted" or "UnsafeOnCompleted" => ImplicitCallShapes.Await,
      "GetAsyncEnumerator" or "MoveNextAsync" => ImplicitCallShapes.AsyncForEach,
      "DisposeAsync" => ImplicitCallShapes.AsyncForEach | ImplicitCallShapes.AsyncUsing,
      "Dispose" => ImplicitCallShapes.ForEachDispose | ImplicitCallShapes.Using | ImplicitCallShapes.Spread,
      "GetEnumerator" or "MoveNext" => ImplicitCallShapes.Spread | ImplicitCallShapes.ForEach,
      "Select" or "SelectMany" or "Where" or "Join" or "GroupJoin" or "OrderBy" or "OrderByDescending" or "ThenBy"
         or "ThenByDescending" or "GroupBy" or "Cast" => ImplicitCallShapes.Query,
      "AppendLiteral" or "AppendFormatted" => ImplicitCallShapes.InterpolatedStringHandler,
      "GetPinnableReference" => ImplicitCallShapes.Fixed,
      "Slice" => ImplicitCallShapes.IndexOrRange | ImplicitCallShapes.ListPattern,
      _ => ImplicitCallShapes.None,
   };

   /// <summary>
   /// Returns whether a collection type names the method as its builder, with a CollectionBuilder attribute on the
   /// method's return type or on a base type or interface of it.
   /// </summary>
   /// <remarks>
   /// The compiler takes a builder method only when its return type converts to the collection type by identity, an
   /// implicit reference conversion or boxing, so no other type can name it, see
   /// <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Compilers/CSharp/Portable/Binder/Binder_Conversions.cs#L1604-L1613">GetCollectionBuilderMethods</see>.
   /// </remarks>
   private static bool IsCollectionBuilder(IMethodSymbol method)
   {
      if (method is not { IsStatic: true, Parameters: [.., { Type: var elements }] } || !IsReadOnlySpan(elements))
         return false;

      IEnumerable<ITypeSymbol> returned = method.ReturnType is ITypeParameterSymbol parameter ? parameter.ConstraintTypes : [method.ReturnType];
      return returned
         .SelectMany(type => (IEnumerable<ITypeSymbol>)[type, .. GetBaseTypes(type), .. type.AllInterfaces])
         .Any(collection => collection.OriginalDefinition.GetAttributes().Any(attribute =>
            attribute.AttributeClass?.ToDisplayString() == CollectionBuilderAttribute
            && attribute.ConstructorArguments is [{ Value: INamedTypeSymbol builder }, { Value: string name }]
            && name == method.Name
            && SymbolEqualityComparer.Default.Equals(builder.OriginalDefinition, method.ContainingType.OriginalDefinition)));

      static IEnumerable<ITypeSymbol> GetBaseTypes(ITypeSymbol type)
      {
         for (var current = type.BaseType; current is not null; current = current.BaseType)
            yield return current;
      }
   }

   /// <summary>
   /// Returns the type of the collection that an Add method adds to: the receiver of an extension method or an extension
   /// block member, or else the type that declares the method.
   /// </summary>
   /// <returns>The type, or null when the method has none, as a static method without parameters.</returns>
   private static ITypeSymbol? GetAddReceiver(IMethodSymbol method) => method switch
   {
      { ContainingType: { IsExtension: true } extension } => extension.ExtensionParameter?.Type,
      { IsStatic: true, Parameters: [var receiver, ..] } => receiver.Type,
      { IsStatic: true } => null,
      _ => method.ContainingType,
   };

   /// <summary>
   /// Returns whether a value of the type can be a collection that a collection expression or initializer adds to: the
   /// type implements IEnumerable, or it is object, an interface, a type parameter, or a class outside the solution that
   /// a collection can derive from.
   /// </summary>
   /// <remarks>
   /// A class in the solution that a collection derives from is decided by its derived classes, see
   /// <see cref="GetAddBaseClass"/>.
   /// </remarks>
   private static bool CanBeCollection(ITypeSymbol? type) =>
      IsEnumerable(type)
      || type is { SpecialType: SpecialType.System_Object } or { TypeKind: TypeKind.Interface } or ITypeParameterSymbol
      || (type is INamedTypeSymbol { TypeKind: TypeKind.Class, IsSealed: false, IsStatic: false } open && !open.Locations.Any(location => location.IsInSource));

   /// <summary>
   /// Returns the class in the solution whose derived classes decide whether an Add method can be a collection's Add: the
   /// class that declares the method, or that its extension extends, when it is not sealed and does not implement
   /// IEnumerable itself.
   /// </summary>
   /// <returns>The class, or null when <see cref="GetShapes"/> decides the method alone.</returns>
   /// <remarks>
   /// When a class derived from it implements IEnumerable, the method can make <see cref="CollectionAddShapes"/>.
   /// </remarks>
   public static INamedTypeSymbol? GetAddBaseClass(ISymbol symbol) =>
      symbol is IMethodSymbol method
      && GetPatternName(method) == "Add"
      && GetAddReceiver(method) is INamedTypeSymbol { TypeKind: TypeKind.Class, IsSealed: false, IsStatic: false } owner
      && !CanBeCollection(owner)
         ? owner
         : null;

   public static bool IsEnumerable(ITypeSymbol? type) => type switch
   {
      null => false,
      ITypeParameterSymbol parameter => parameter.ConstraintTypes.Any(IsEnumerable),
      _ => type.SpecialType == SpecialType.System_Collections_IEnumerable
         || type.AllInterfaces.Any(contract => contract.SpecialType == SpecialType.System_Collections_IEnumerable),
   };

   /// <summary>
   /// Returns whether the type can be an async method builder: it declares a public static parameterless Create that
   /// returns the type, as the compiler requires of every custom builder.
   /// </summary>
   private static bool IsAsyncMethodBuilder(INamedTypeSymbol? type) =>
      type?.GetMembers("Create").Any(member => member is IMethodSymbol { IsStatic: true, Parameters: [], IsGenericMethod: false, DeclaredAccessibility: Accessibility.Public } create
         && SymbolEqualityComparer.Default.Equals(create.ReturnType.OriginalDefinition, type.OriginalDefinition)) == true;

   private static bool IsSpan(ITypeSymbol type) =>
      type is INamedTypeSymbol { Name: "Span", Arity: 1, ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } };

   private static bool IsReadOnlySpan(ITypeSymbol type) =>
      type is INamedTypeSymbol { Name: "ReadOnlySpan", Arity: 1, ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } };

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
      root.DescendantNodes().Where(node => IsCandidate(node, shapes)).ToList();

   /// <summary>
   /// Returns whether <see cref="FindCandidates"/> returns the node for the given kinds.
   /// </summary>
   public static bool IsCandidate(SyntaxNode node, ImplicitCallShapes shapes) => (GetCandidateShapes(node) & shapes) != 0;

   public static bool NeedsOperations(ImplicitCallShapes shapes) =>
      (shapes & (ImplicitCallShapes.Conversion | ImplicitCallShapes.TrueOrFalse)) != 0;

   private static ImplicitCallShapes GetCandidateShapes(SyntaxNode node) => node switch
   {
      AwaitExpressionSyntax => ImplicitCallShapes.Await,
      CommonForEachStatementSyntax forEach when forEach.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword) =>
         ImplicitCallShapes.Await | ImplicitCallShapes.AsyncForEach | ImplicitCallShapes.ForEach | ImplicitCallShapes.Deconstruction | ImplicitCallShapes.Conversion,
      CommonForEachStatementSyntax =>
         ImplicitCallShapes.ForEachDispose | ImplicitCallShapes.ForEach | ImplicitCallShapes.Deconstruction | ImplicitCallShapes.Conversion,
      UsingStatementSyntax @using when @using.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword) =>
         ImplicitCallShapes.Await | ImplicitCallShapes.AsyncUsing,
      UsingStatementSyntax => ImplicitCallShapes.Using,
      LocalDeclarationStatementSyntax declaration
         when declaration.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword) && declaration.UsingKeyword.IsKind(SyntaxKind.UsingKeyword) =>
         ImplicitCallShapes.Await | ImplicitCallShapes.AsyncUsing,
      LocalDeclarationStatementSyntax declaration when declaration.UsingKeyword.IsKind(SyntaxKind.UsingKeyword) =>
         ImplicitCallShapes.Using,
      QueryClauseSyntax or SelectOrGroupClauseSyntax or OrderingSyntax => ImplicitCallShapes.Query,
      InterpolatedStringExpressionSyntax => ImplicitCallShapes.InterpolatedStringHandler,
      FixedStatementSyntax => ImplicitCallShapes.Fixed,
      ElementAccessExpressionSyntax or ElementBindingExpressionSyntax => ImplicitCallShapes.IndexOrRange | ImplicitCallShapes.CollectionExpression,
      ListPatternSyntax => ImplicitCallShapes.ListPattern,
      InvocationExpressionSyntax => ImplicitCallShapes.DelegateInvoke | ImplicitCallShapes.CollectionExpression,
      BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax or CollectionExpressionSyntax =>
         ImplicitCallShapes.CollectionExpression,
      InitializerExpressionSyntax initializer when initializer.IsKind(SyntaxKind.CollectionInitializerExpression) => CollectionAddShapes,
      InitializerExpressionSyntax initializer when initializer.IsKind(SyntaxKind.ObjectInitializerExpression) => ImplicitCallShapes.CollectionExpression,
      ConstructorDeclarationSyntax { Initializer: null } constructor when !constructor.Modifiers.Any(SyntaxKind.StaticKeyword) =>
         ImplicitCallShapes.CollectionExpression,
      ClassDeclarationSyntax or RecordDeclarationSyntax { ClassOrStructKeyword.RawKind: not (int)SyntaxKind.StructKeyword } =>
         ImplicitCallShapes.CollectionExpression,
      BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.EqualsExpression) || binary.IsKind(SyntaxKind.NotEqualsExpression) =>
         ImplicitCallShapes.TupleEquality | ImplicitCallShapes.Conversion | ImplicitCallShapes.TrueOrFalse,
      MethodDeclarationSyntax method when method.Modifiers.Any(SyntaxKind.AsyncKeyword) => ImplicitCallShapes.AsyncMethodBuilder,
      LocalFunctionStatementSyntax function when function.Modifiers.Any(SyntaxKind.AsyncKeyword) => ImplicitCallShapes.AsyncMethodBuilder,
      AnonymousFunctionExpressionSyntax function when function.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword) => ImplicitCallShapes.AsyncMethodBuilder,
      RecursivePatternSyntax { PositionalPatternClause: not null } => ImplicitCallShapes.PositionalPattern,
      ParenthesizedVariableDesignationSyntax when IsVarPatternDesignation(node) => ImplicitCallShapes.PositionalPattern,
      AssignmentExpressionSyntax { Left: TupleExpressionSyntax or DeclarationExpressionSyntax } => ImplicitCallShapes.Conversion | ImplicitCallShapes.Deconstruction,
      AssignmentExpressionSyntax assignment
         when !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) && !assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression) =>
         ImplicitCallShapes.CompoundAssignment,
      PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax when IsIncrementOrDecrement(node) => ImplicitCallShapes.CompoundAssignment,
      SpreadElementSyntax => ImplicitCallShapes.Spread,
      _ => ImplicitCallShapes.None,
   };

   private static bool IsIncrementOrDecrement(SyntaxNode node) =>
      node.IsKind(SyntaxKind.PreIncrementExpression) || node.IsKind(SyntaxKind.PreDecrementExpression)
      || node.IsKind(SyntaxKind.PostIncrementExpression) || node.IsKind(SyntaxKind.PostDecrementExpression);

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
         AddCalls(model, candidate, shapes, disposeCalls, calls, cancellationToken);

      if (NeedsOperations(shapes))
      {
         foreach (var operation in GetOperationRoots(model, root, cancellationToken).SelectMany(operation => operation.DescendantsAndSelf()))
            AddOperatorCalls(model, operation, calls);
      }

      return calls.Sites;
   }

   private sealed class CallSites
   {
      public List<ImplicitCallSite> Sites { get; } = [];

      public void Add(
         ImplicitCallShapes shape, SyntaxNodeOrToken site, ISymbol? member, ITypeSymbol? receiver = null, IMethodSymbol? interfaceMember = null, bool isRun = true)
      {
         if (member is not null && site.GetLocation() is { } location)
            Sites.Add(new ImplicitCallSite(location, member, receiver, shape, interfaceMember, isRun));
      }

      /// <summary>
      /// Adds a Dispose or DisposeAsync call under the member of <see cref="BindDispose"/>.
      /// </summary>
      public void AddDispose(ImplicitCallShapes shape, SyntaxNodeOrToken site, IMethodSymbol? method, ITypeSymbol? receiver, bool isRun = true)
      {
         var bound = BindDispose(method, receiver);
         Add(shape, site, bound, receiver, SymbolEqualityComparer.Default.Equals(bound, method) ? null : method, isRun);
      }
   }

   private static void AddCalls(
      SemanticModel model,
      SyntaxNode node,
      ImplicitCallShapes shapes,
      Dictionary<SyntaxNode, List<IInvocationOperation>> disposeCalls,
      CallSites add,
      CancellationToken cancellationToken)
   {
      switch (node)
      {
         case AwaitExpressionSyntax await:
            AddAwaiterCalls(model, model.GetAwaitExpressionInfo(await), await.AwaitKeyword, add);
            break;
         case CommonForEachStatementSyntax forEach:
            AddForEachCalls(model, forEach, add);
            break;
         case UsingStatementSyntax or LocalDeclarationStatementSyntax:
            AddUsingCalls(model, node, disposeCalls, add, cancellationToken);
            break;
         case QueryClauseSyntax clause:
            AddQueryClauseCalls(model, clause, add, cancellationToken);
            break;
         case SelectClauseSyntax select:
            add.Add(ImplicitCallShapes.Query, select.SelectKeyword, model.GetSymbolInfo(select, cancellationToken).Symbol, GetQueryReceiver(model, select, cancellationToken));
            break;
         case GroupClauseSyntax group:
            add.Add(ImplicitCallShapes.Query, group.GroupKeyword, model.GetSymbolInfo(group, cancellationToken).Symbol, GetQueryReceiver(model, group, cancellationToken));
            break;
         case OrderingSyntax ordering:
            add.Add(ImplicitCallShapes.Query, ordering, model.GetSymbolInfo(ordering, cancellationToken).Symbol, GetQueryReceiver(model, ordering, cancellationToken));
            break;
         case InterpolatedStringExpressionSyntax interpolatedString:
            AddInterpolatedStringHandlerCalls(model, interpolatedString, add, cancellationToken);
            break;
         case FixedStatementSyntax @fixed:
            foreach (var variable in @fixed.Declaration.Variables)
            {
               if (variable.Initializer?.Value is { } value)
                  add.Add(ImplicitCallShapes.Fixed, value, GetPinnableReference(model, value, cancellationToken), model.GetTypeInfo(value, cancellationToken).Type);
            }

            break;
         case ElementAccessExpressionSyntax or ElementBindingExpressionSyntax:
            if (Unwrap(model.GetOperation(node, cancellationToken), node) is IImplicitIndexerReferenceOperation access)
            {
               var bracket = node is ElementAccessExpressionSyntax elementAccess
                  ? elementAccess.ArgumentList.OpenBracketToken
                  : ((ElementBindingExpressionSyntax)node).ArgumentList.OpenBracketToken;
               add.Add(ImplicitCallShapes.IndexOrRange, bracket, access.LengthSymbol, access.Instance?.Type);
               if (access.IndexerSymbol is IMethodSymbol slice)
                  add.Add(ImplicitCallShapes.IndexOrRange, bracket, slice, access.Instance?.Type);
            }

            if ((shapes & ImplicitCallShapes.CollectionExpression) != 0)
               AddParamsCollectionCalls(model, node, add, cancellationToken);

            break;
         case ListPatternSyntax listPattern:
            if (model.GetOperation(listPattern, cancellationToken) is IListPatternOperation list)
            {
               add.Add(ImplicitCallShapes.ListPattern, listPattern.OpenBracketToken, list.LengthSymbol, list.NarrowedType);
               add.Add(ImplicitCallShapes.ListPattern, listPattern.OpenBracketToken, list.IndexerSymbol, list.NarrowedType);
            }

            foreach (var slicePattern in listPattern.Patterns.OfType<SlicePatternSyntax>())
            {
               if (model.GetOperation(slicePattern, cancellationToken) is ISlicePatternOperation slice)
                  add.Add(ImplicitCallShapes.ListPattern, slicePattern.DotDotToken, slice.SliceSymbol, slice.InputType);
            }

            break;
         case InvocationExpressionSyntax invocation:
            // Code that names Invoke calls it explicitly, and find-references reports the name.
            if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } invoke
               && model.GetSymbolInfo(invocation.Expression, cancellationToken).Symbol is not IMethodSymbol { MethodKind: MethodKind.DelegateInvoke })
               add.Add(ImplicitCallShapes.DelegateInvoke, invocation.ArgumentList.OpenParenToken, invoke);

            if ((shapes & ImplicitCallShapes.CollectionExpression) != 0)
               AddParamsCollectionCalls(model, node, add, cancellationToken);

            break;
         case BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax:
            AddParamsCollectionCalls(model, node, add, cancellationToken);
            break;
         case InitializerExpressionSyntax initializer:
            AddInitializerCalls(model, initializer, add, cancellationToken);
            break;
         case ConstructorDeclarationSyntax or ClassDeclarationSyntax or StructDeclarationSyntax or RecordDeclarationSyntax:
            AddImplicitBaseCallParamsCollections(model, node, add, cancellationToken);
            break;
         case CollectionExpressionSyntax collection:
            if (model.GetOperation(collection, cancellationToken) is ICollectionExpressionOperation collectionOperation)
               AddCollectionAddCalls(model, collectionOperation, add);

            break;
         case BinaryExpressionSyntax binary:
            if (model.GetOperation(binary, cancellationToken) is ITupleBinaryOperation)
               AddTupleEqualityCalls(model, binary, add, cancellationToken);

            break;
         case MethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax:
            AddBuilderCalls(model, node, add, cancellationToken);
            break;
         case RecursivePatternSyntax or ParenthesizedVariableDesignationSyntax:
            // A positional pattern sits at the parentheses that deconstruct.
            if (model.GetOperation(node, cancellationToken) is IRecursivePatternOperation { DeconstructSymbol: IMethodSymbol deconstruct } recursive)
               add.Add(ImplicitCallShapes.PositionalPattern, node is RecursivePatternSyntax { PositionalPatternClause: { } clause } ? clause : node, deconstruct, recursive.NarrowedType);

            break;
         case AssignmentExpressionSyntax { Left: TupleExpressionSyntax or DeclarationExpressionSyntax } assignment:
            var deconstructed = model.GetTypeInfo(assignment.Right, cancellationToken).Type;
            var deconstruction = model.GetDeconstructionInfo(assignment);
            AddDeconstructCalls(deconstruction, deconstructed, assignment.Left, add);
            AddDeconstructionConversions(model, deconstruction, assignment.Left, deconstructed, add);
            break;
         case AssignmentExpressionSyntax or PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax:
            AddCompoundAssignmentCall(model, (ExpressionSyntax)node, add, cancellationToken);
            break;
         case SpreadElementSyntax spread:
            add.Sites.AddRange(GetSpreadCalls(model, spread, cancellationToken));
            break;
         default:
            throw new InvalidOperationException($"Unexpected candidate: {node.Kind()}");
      }
   }

   /// <summary>
   /// Adds the GetAwaiter and the awaiter members that an await calls.
   /// </summary>
   /// <remarks>
   /// The async method builder calls the awaiter's UnsafeOnCompleted when the awaiter implements
   /// ICriticalNotifyCompletion, and its OnCompleted otherwise. See <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Compilers/CSharp/Portable/Lowering/AsyncRewriter/AsyncMethodToStateMachineRewriter.cs#L646-L652">GenerateAwaitForIncompleteTask</see>.
   /// </remarks>
   private static void AddAwaiterCalls(SemanticModel model, AwaitExpressionInfo info, SyntaxToken site, CallSites add)
   {
      if (info.IsDynamic || info.GetAwaiterMethod is not { } getAwaiter)
         return;

      var awaiter = getAwaiter.ReturnType;
      add.Add(ImplicitCallShapes.Await, site, getAwaiter, getAwaiter.ReceiverType);

      add.Add(ImplicitCallShapes.Await, site, info.IsCompletedProperty, awaiter);
      add.Add(ImplicitCallShapes.Await, site, info.GetResultMethod, awaiter);

      var compilation = model.Compilation;
      var (contract, name) = IsCriticalAwaiter(compilation, awaiter)
         ? (compilation.GetTypeByMetadataName(CriticalNotifyCompletion), "UnsafeOnCompleted")
         : (compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.INotifyCompletion"), "OnCompleted");
      if (contract is not null && compilation.ClassifyCommonConversion(awaiter, contract).IsImplicit)
         add.Add(ImplicitCallShapes.Await, site, contract.GetMembers(name).FirstOrDefault(), awaiter);
   }

   private const string CriticalNotifyCompletion = "System.Runtime.CompilerServices.ICriticalNotifyCompletion";

   private static bool IsCriticalAwaiter(Compilation compilation, ITypeSymbol awaiter) =>
      compilation.GetTypeByMetadataName(CriticalNotifyCompletion) is { } critical && compilation.ClassifyCommonConversion(awaiter, critical).IsImplicit;

   /// <summary>
   /// Adds the calls of a foreach: GetAsyncEnumerator, MoveNextAsync, Current, DisposeAsync and the awaiters for await
   /// foreach, GetEnumerator, MoveNext, Current and Dispose for foreach, the Deconstruct calls of a deconstructing foreach,
   /// and the user-defined conversion of each element.
   /// </summary>
   /// <remarks>
   /// The enumerator calls of a loop by index are not run, see <see cref="LoopsByIndex"/>. Such a loop over an array or
   /// a string has no Dispose call listed at all.
   /// </remarks>
   private static void AddForEachCalls(SemanticModel model, CommonForEachStatementSyntax forEach, CallSites add)
   {
      var info = model.GetForEachStatementInfo(forEach);
      var collection = model.GetTypeInfo(forEach.Expression).Type;
      var enumerator = info.GetEnumeratorMethod?.ReturnType;
      var loopsByIndex = LoopsByIndex(model, forEach, info);
      if (forEach.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword))
      {
         add.Add(ImplicitCallShapes.AsyncForEach, forEach.AwaitKeyword, info.GetEnumeratorMethod, collection);
         add.Add(ImplicitCallShapes.AsyncForEach, forEach.AwaitKeyword, info.MoveNextMethod, enumerator);
         add.Add(ImplicitCallShapes.ForEach, forEach.AwaitKeyword, info.CurrentProperty, enumerator);
         add.AddDispose(ImplicitCallShapes.AsyncForEach, forEach.AwaitKeyword, info.DisposeMethod, enumerator);
         AddAwaiterCalls(model, info.MoveNextAwaitableInfo, forEach.AwaitKeyword, add);
         AddAwaiterCalls(model, info.DisposeAwaitableInfo, forEach.AwaitKeyword, add);
      }
      else
      {
         add.Add(ImplicitCallShapes.ForEach, forEach.ForEachKeyword, info.GetEnumeratorMethod, collection, isRun: !loopsByIndex);
         add.Add(ImplicitCallShapes.ForEach, forEach.ForEachKeyword, info.MoveNextMethod, enumerator, isRun: !loopsByIndex);
         add.Add(ImplicitCallShapes.ForEach, forEach.ForEachKeyword, info.CurrentProperty, enumerator, isRun: !loopsByIndex);
         if (collection is not (IArrayTypeSymbol or { SpecialType: SpecialType.System_String }))
            add.AddDispose(ImplicitCallShapes.ForEachDispose, forEach.ForEachKeyword, info.DisposeMethod, enumerator, isRun: !loopsByIndex);
      }

      if (forEach is ForEachVariableStatementSyntax deconstructing)
         AddDeconstructCalls(model.GetDeconstructionInfo(deconstructing), info.ElementType, deconstructing.Variable, add);

      switch (forEach)
      {
         case ForEachStatementSyntax single:
            add.Add(ImplicitCallShapes.Conversion, single.Identifier, info.ElementConversion.MethodSymbol);
            add.Add(ImplicitCallShapes.Conversion, single.Identifier, info.CurrentConversion.MethodSymbol);
            if (info.ElementConversion.MethodSymbol is null
               && info.ElementType is { } element
               && model.GetDeclaredSymbol(single) is ILocalSymbol { Type: var variable })
               AddTupleElementConversions(model.Compilation, element, variable, single.Identifier, add);

            break;
         case ForEachVariableStatementSyntax deconstruction:
            AddDeconstructionConversions(model, model.GetDeconstructionInfo(deconstruction), deconstruction.Variable, info.ElementType, add);
            break;
         default:
            throw new InvalidOperationException($"Unexpected foreach: {forEach.Kind()}");
      }
   }

   /// <summary>
   /// Returns whether the compiler runs the foreach by index, without calling the GetEnumerator, MoveNext, Current or
   /// Dispose that it binds to: a loop over an array, a string, a Span&lt;T&gt; or a ReadOnlySpan&lt;T&gt;, or over an inline
   /// array, which binds to a span's enumerator members.
   /// </summary>
   /// <remarks>
   /// See <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Compilers/CSharp/Portable/Lowering/LocalRewriter/LocalRewriter_ForEachStatement.cs#L34-L101">VisitForEachStatement</see>.
   /// A span counts when it is the type GetTypeByMetadataName returns and has an int Length and an int indexer returning
   /// by ref or ref readonly. A loop over an inline array binds to the enumerator members of the span it runs over, see
   /// LoopByIndexTests.
   /// </remarks>
   private static bool LoopsByIndex(SemanticModel model, CommonForEachStatementSyntax forEach, ForEachStatementInfo info)
   {
      if (forEach.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword))
         return false;

      var collection = model.GetTypeInfo(forEach.Expression).Type;
      return collection is IArrayTypeSymbol or { SpecialType: SpecialType.System_String }
         || (collection?.OriginalDefinition is INamedTypeSymbol type && IsIndexedSpan(model.Compilation, type))
         || (collection is not null
            && collection.GetAttributes().Any(attribute => IsSameType(attribute.AttributeClass, model.Compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.InlineArrayAttribute")))
            && info.GetEnumeratorMethod?.ContainingType.OriginalDefinition is { } enumerable
            && (IsSameType(enumerable, model.Compilation.GetTypeByMetadataName("System.Span`1"))
               || IsSameType(enumerable, model.Compilation.GetTypeByMetadataName("System.ReadOnlySpan`1"))));
   }

   /// <summary>
   /// Returns whether <paramref name="type"/> is a span with the Length and indexer that the compiler indexes it with.
   /// </summary>
   private static bool IsIndexedSpan(Compilation compilation, INamedTypeSymbol type) =>
      (IsSameType(type, compilation.GetTypeByMetadataName("System.Span`1")) || IsSameType(type, compilation.GetTypeByMetadataName("System.ReadOnlySpan`1")))
      && type.GetMembers("Length").Any(member => member is IPropertySymbol
      {
         IsStatic: false, DeclaredAccessibility: Accessibility.Public, Type.SpecialType: SpecialType.System_Int32, GetMethod: not null, Parameters: [],
      })
      && type.GetMembers(WellKnownMemberNames.Indexer).Any(member => member is IPropertySymbol
      {
         IsStatic: false, DeclaredAccessibility: Accessibility.Public, RefKind: RefKind.Ref or RefKind.RefReadOnly, GetMethod: not null,
         Parameters: [{ RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 }],
      } indexer && IsSameType(indexer.Type, type.TypeParameters[0]));

   private static bool IsSameType(ITypeSymbol? type, ITypeSymbol? other) => type is not null && SymbolEqualityComparer.Default.Equals(type, other);

   /// <summary>
   /// Returns the GetEnumerator, MoveNext, Current and Dispose that the foreach binds to but makes no call of, see
   /// <see cref="LoopsByIndex"/>.
   /// </summary>
   /// <returns>The members, or none when the loop calls them.</returns>
   public static IEnumerable<ISymbol> GetUnrunEnumeratorMembers(SemanticModel model, CommonForEachStatementSyntax forEach)
   {
      var info = model.GetForEachStatementInfo(forEach);
      return LoopsByIndex(model, forEach, info)
         ? new ISymbol?[] { info.GetEnumeratorMethod, info.MoveNextMethod, info.CurrentProperty, info.DisposeMethod }.OfType<ISymbol>()
         : [];
   }

   /// <summary>
   /// Adds the instance operator that a compound assignment, ++ or -- calls, at its operator token. Find-references
   /// reports a static operator there itself.
   /// </summary>
   private static void AddCompoundAssignmentCall(SemanticModel model, ExpressionSyntax expression, CallSites add, CancellationToken cancellationToken)
   {
      var operatorToken = expression switch
      {
         AssignmentExpressionSyntax assignment => assignment.OperatorToken,
         PrefixUnaryExpressionSyntax prefix => prefix.OperatorToken,
         PostfixUnaryExpressionSyntax postfix => postfix.OperatorToken,
         _ => throw new InvalidOperationException($"Unexpected compound assignment: {expression.Kind()}"),
      };
      var (method, target) = Unwrap(model.GetOperation(expression, cancellationToken), expression) switch
      {
         ICompoundAssignmentOperation compound => (compound.OperatorMethod, compound.Target),
         IIncrementOrDecrementOperation step => (step.OperatorMethod, step.Target),
         _ => (null, null),
      };
      if (method is { IsStatic: false })
         add.Add(ImplicitCallShapes.CompoundAssignment, operatorToken, method, target?.Type);
   }

   /// <summary>
   /// Returns the members that a spread calls: those that it calls on its operand, see <see cref="FindSpreadCalls"/>,
   /// and the user-defined conversions that it applies to its values, see <see cref="AddSpreadConversions"/>.
   /// </summary>
   public static IEnumerable<ISymbol> GetSpreadMembers(SemanticModel model, ISpreadOperation spread, CancellationToken cancellationToken)
   {
      if (spread.Syntax is not SpreadElementSyntax syntax)
         return [];

      var calls = new CallSites();
      calls.Sites.AddRange(GetSpreadCalls(model, syntax, cancellationToken));
      AddSpreadConversions(model, spread, syntax.OperatorToken, calls);
      return calls.Sites.Select(site => site.Member);
   }

   private static ImplicitCallSite[] GetSpreadCalls(SemanticModel model, SpreadElementSyntax spread, CancellationToken cancellationToken) =>
      SpreadCallsByCompilation.GetOrCreateValue(model.Compilation).GetOrAdd(spread, _ => FindSpreadCalls(model, spread, cancellationToken));

   /// <summary>
   /// Returns the members that a spread calls on its operand, at the <c>..</c>: the Length or Count, and the
   /// GetEnumerator, MoveNext, Current and Dispose of the operand's enumeration.
   /// </summary>
   /// <remarks>
   /// The compiler binds the count and the enumeration for every spread, and lowering picks among them by the target
   /// type, so each counts as called. It binds the enumeration as a foreach binds its collection, see
   /// <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Compilers/CSharp/Portable/Binder/Binder_Expressions.cs#L5394-L5458">bindSpreadElement</see>.
   /// An array is spread by index, without these members.
   /// </remarks>
   private static ImplicitCallSite[] FindSpreadCalls(SemanticModel model, SpreadElementSyntax spread, CancellationToken cancellationToken)
   {
      var add = new CallSites();
      if (model.GetTypeInfo(spread.Expression, cancellationToken).Type is not { } operand || operand is IArrayTypeSymbol)
         return [];

      add.Add(ImplicitCallShapes.Spread, spread.OperatorToken, FindLengthOrCount(model, spread.SpanStart, operand), operand);
      if (BindSpreadEnumeration(model, spread) is { } info)
      {
         var enumerator = info.GetEnumeratorMethod?.ReturnType;
         add.Add(ImplicitCallShapes.Spread, spread.OperatorToken, info.GetEnumeratorMethod, operand);
         add.Add(ImplicitCallShapes.Spread, spread.OperatorToken, info.MoveNextMethod, enumerator);
         add.Add(ImplicitCallShapes.Spread, spread.OperatorToken, info.CurrentProperty, enumerator);
         add.AddDispose(ImplicitCallShapes.Spread, spread.OperatorToken, info.DisposeMethod, enumerator);
      }

      return [.. add.Sites];
   }

   /// <summary>
   /// Returns the Length or Count property that the compiler binds to count the operand of a spread.
   /// </summary>
   /// <returns>The property, or null when the type has neither or its length is a constant, as for an inline array.</returns>
   /// <remarks>
   /// The compiler looks up Length, then Count, without extension members, and takes the only member it finds when that
   /// is an instance property with an accessible getter that returns int by value, see
   /// <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Compilers/CSharp/Portable/Binder/Binder_Expressions.cs#L11469-L11569">TryBindNonExtensionLengthOrCount</see>.
   /// </remarks>
   private static IPropertySymbol? FindLengthOrCount(SemanticModel model, int position, ITypeSymbol type)
   {
      if (type.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == InlineArrayAttribute))
         return null;

      foreach (var name in (ReadOnlySpan<string>)["Length", "Count"])
      {
         var found = model.LookupSymbols(position, type, name).Where(symbol => symbol.ContainingType is not { IsExtension: true }).ToList();
         if (found is [IPropertySymbol { IsStatic: false, RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 } property]
            && GetOwnOrInheritedGetter(property) is { } getter
            && model.IsAccessible(position, getter))
            return property;
      }

      return null;

      static IMethodSymbol? GetOwnOrInheritedGetter(IPropertySymbol property)
      {
         for (IPropertySymbol? current = property; current is not null; current = current.OverriddenProperty)
         {
            if (current.GetMethod is { } getter)
               return getter;
         }

         return null;
      }
   }

   /// <summary>
   /// Returns the enumeration of a foreach over the operand of the spread, bound at the spread: as a statement in a
   /// body, or in a lambda in a field or property initializer.
   /// </summary>
   /// <returns>The enumeration, or null when neither binds at the spread.</returns>
   private static ForEachStatementInfo? BindSpreadEnumeration(SemanticModel model, SpreadElementSyntax spread)
   {
      // The operand can hold loops of its own, so the annotation tells the synthesized loop apart from them.
      var marker = new SyntaxAnnotation();
      var loop = SyntaxFactory.ForEachStatement(
         SyntaxFactory.IdentifierName("var"),
         SyntaxFactory.Identifier("element"),
         Parenthesize(spread.Expression.WithoutTrivia()),
         SyntaxFactory.Block()).WithAdditionalAnnotations(marker);
      if (model.TryGetSpeculativeSemanticModel(spread.SpanStart, loop, out var speculative))
         return speculative.GetForEachStatementInfo(loop);

      var initializer = SyntaxFactory.EqualsValueClause(SyntaxFactory.CastExpression(
         SyntaxFactory.ParseTypeName("global::System.Action"),
         SyntaxFactory.ParenthesizedExpression(SyntaxFactory.ParenthesizedLambdaExpression(SyntaxFactory.Block(loop)))));
      return model.TryGetSpeculativeSemanticModel(spread.SpanStart, initializer, out speculative)
         && initializer.GetAnnotatedNodes(marker).FirstOrDefault() is ForEachStatementSyntax bound
         ? speculative.GetForEachStatementInfo(bound)
         : null;
   }

   /// <summary>
   /// Adds the calls of a using: for await using, the awaiter members and the DisposeAsync of each resource at the
   /// await keyword, and for using, the Dispose of each resource at the using keyword.
   /// </summary>
   private static void AddUsingCalls(
      SemanticModel model,
      SyntaxNode statement,
      Dictionary<SyntaxNode, List<IInvocationOperation>> disposeCalls,
      CallSites add,
      CancellationToken cancellationToken)
   {
      var (awaitKeyword, usingKeyword, resources) = GetUsingParts(statement);
      if (awaitKeyword.IsKind(SyntaxKind.AwaitKeyword))
      {
         var info = statement is UsingStatementSyntax @using ? model.GetAwaitExpressionInfo(@using) : model.GetAwaitExpressionInfo((LocalDeclarationStatementSyntax)statement);
         AddAwaiterCalls(model, info, awaitKeyword, add);
         AddDisposeCalls(model, statement, awaitKeyword, ImplicitCallShapes.AsyncUsing, resources, disposeCalls, add, cancellationToken);
      }
      else
      {
         AddDisposeCalls(model, statement, usingKeyword, ImplicitCallShapes.Using, resources, disposeCalls, add, cancellationToken);
      }
   }

   /// <summary>
   /// Returns the Dispose or DisposeAsync call that a using statement or declaration makes on each of its resources,
   /// whatever the resource's type, with the static type of the resource. Each call has the member of
   /// <see cref="BindDispose"/>.
   /// </summary>
   /// <param name="disposeCalls">The implicit calls of each body, which this fills and reuses, see <see cref="AddDisposeCalls"/>.</param>
   public static IEnumerable<(IMethodSymbol Method, ITypeSymbol? Receiver)> GetUsingDisposeCalls(
      SemanticModel model,
      SyntaxNode statement,
      Dictionary<SyntaxNode, List<IInvocationOperation>> disposeCalls,
      CancellationToken cancellationToken)
   {
      var (awaitKeyword, usingKeyword, resources) = GetUsingParts(statement);
      var (site, shape) = awaitKeyword.IsKind(SyntaxKind.AwaitKeyword)
         ? (awaitKeyword, ImplicitCallShapes.AsyncUsing)
         : (usingKeyword, ImplicitCallShapes.Using);
      var calls = new CallSites();
      AddDisposeCalls(model, statement, site, shape, resources, disposeCalls, calls, cancellationToken);
      return [.. calls.Sites.Where(call => call.Member is IMethodSymbol).Select(call => ((IMethodSymbol)call.Member, call.Receiver))];
   }

   private static (SyntaxToken AwaitKeyword, SyntaxToken UsingKeyword, IReadOnlyList<SyntaxNode?> Resources) GetUsingParts(SyntaxNode statement) => statement switch
   {
      UsingStatementSyntax @using => (@using.AwaitKeyword, @using.UsingKeyword, [@using.Expression, .. @using.Declaration?.Variables ?? []]),
      LocalDeclarationStatementSyntax declaration => (declaration.AwaitKeyword, declaration.UsingKeyword, [.. declaration.Declaration.Variables]),
      _ => throw new InvalidOperationException($"Unexpected using: {statement.Kind()}"),
   };

   /// <summary>
   /// Adds the Dispose or DisposeAsync call of each resource of a using, at <paramref name="site"/>, under the member
   /// of <see cref="BindDispose"/>.
   /// </summary>
   /// <remarks>
   /// The semantic model does not expose the method, so the control flow graph of the enclosing body decides, where the
   /// compiler's lowering calls it on each resource. The graphs are kept by body in <paramref name="disposeCalls"/>.
   /// </remarks>
   private static void AddDisposeCalls(
      SemanticModel model,
      SyntaxNode statement,
      SyntaxToken site,
      ImplicitCallShapes shape,
      IReadOnlyList<SyntaxNode?> resources,
      Dictionary<SyntaxNode, List<IInvocationOperation>> disposeCalls,
      CallSites add,
      CancellationToken cancellationToken)
   {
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
         add.AddDispose(shape, site, invocation.TargetMethod, receiver);
      }
   }

   /// <summary>
   /// Returns the member that a Dispose or DisposeAsync call of a using, a foreach or a spread binds to.
   /// </summary>
   /// <param name="method">The method that the compiler calls: IDisposable.Dispose, IAsyncDisposable.DisposeAsync, or
   /// a pattern method such as a ref struct's Dispose.</param>
   /// <param name="receiver">The static type of the value that the call is made on: the resource or the enumerator, or
   /// null when it is not known.</param>
   /// <returns>For a value of a class or struct, the type's implementation of the interface method, explicit ones
   /// included. For any other value, and for a pattern method, <paramref name="method"/> itself.</returns>
   /// <remarks>
   /// The compiler names the interface method even on a class or struct. Taking the type's implementation lists the
   /// call under that type's member, and not under every other implementation of the interface.
   /// </remarks>
   private static IMethodSymbol? BindDispose(IMethodSymbol? method, ITypeSymbol? receiver) =>
      method is { ContainingType.TypeKind: TypeKind.Interface }
      && receiver is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } type
      && type.FindImplementationForInterfaceMember(method) is IMethodSymbol implementation
         ? implementation
         : method;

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
               add.Add(ImplicitCallShapes.Query, fromType, info.CastInfo.Symbol);
            add.Add(ImplicitCallShapes.Query, from.FromKeyword, info.OperationInfo.Symbol, GetQueryReceiver(model, from, cancellationToken));
            break;
         case JoinClauseSyntax join:
            if (join.Type is { } joinType)
               add.Add(ImplicitCallShapes.Query, joinType, info.CastInfo.Symbol);
            add.Add(ImplicitCallShapes.Query, join.JoinKeyword, info.OperationInfo.Symbol, GetQueryReceiver(model, join, cancellationToken));
            break;
         case LetClauseSyntax let:
            add.Add(ImplicitCallShapes.Query, let.LetKeyword, info.OperationInfo.Symbol, GetQueryReceiver(model, let, cancellationToken));
            break;
         case WhereClauseSyntax where:
            add.Add(ImplicitCallShapes.Query, where.WhereKeyword, info.OperationInfo.Symbol, GetQueryReceiver(model, where, cancellationToken));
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

      add.Add(ImplicitCallShapes.InterpolatedStringHandler, handler.Syntax, (handler.HandlerCreation as IObjectCreationOperation)?.Constructor);
      foreach (var append in interpolatedString.Parts.OfType<IInterpolatedStringAppendOperation>())
         add.Add(ImplicitCallShapes.InterpolatedStringHandler, append.Syntax, (append.AppendCall as IInvocationOperation)?.TargetMethod, handler.HandlerCreation.Type);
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
   /// Returns the types of the parts that a deconstruction splits a value of <paramref name="source"/> into: the out
   /// parameters of the Deconstruct that it calls, or the elements of the tuple that it splits.
   /// </summary>
   /// <returns>The types, or an empty list when the deconstruction splits a tuple whose type is not known.</returns>
   private static List<ITypeSymbol?> GetDeconstructedParts(DeconstructionInfo info, ITypeSymbol? source) =>
      info.Method is { } deconstruct
         ? [.. deconstruct.Parameters.Where(parameter => parameter.RefKind == RefKind.Out).Select(parameter => parameter.Type)]
         : source is INamedTypeSymbol { IsTupleType: true } tuple ? [.. tuple.TupleElements.Select(element => element.Type)] : [];

   /// <summary>
   /// Adds the Deconstruct calls of a deconstruction and of each nested one, all at the outermost target, each made on
   /// the part that it splits.
   /// </summary>
   /// <param name="source">The static type of the deconstructed value, or null when it is not known.</param>
   private static void AddDeconstructCalls(DeconstructionInfo info, ITypeSymbol? source, SyntaxNode target, CallSites add)
   {
      add.Add(ImplicitCallShapes.Deconstruction, target, info.Method, source);
      var parts = GetDeconstructedParts(info, source);
      for (var index = 0; index < info.Nested.Length; index++)
         AddDeconstructCalls(info.Nested[index], index < parts.Count ? parts[index] : null, target, add);
   }

   /// <summary>
   /// Adds the user-defined conversion of each element of a deconstruction, and those of a tuple conversion of an
   /// element, at the element that receives the value.
   /// </summary>
   /// <param name="source">The static type of the deconstructed value, or null when it is not known.</param>
   private static void AddDeconstructionConversions(SemanticModel model, DeconstructionInfo info, SyntaxNode target, ITypeSymbol? source, CallSites add)
   {
      var site = target is DeclarationExpressionSyntax { Designation: SingleVariableDesignationSyntax designation } ? designation : target;
      add.Add(ImplicitCallShapes.Conversion, site, info.Conversion?.MethodSymbol);
      if (info.Conversion is { MethodSymbol: null, IsIdentity: false }
         && source is not null
         && target is ExpressionSyntax expression
         && model.GetTypeInfo(expression).Type is { } destination)
         AddTupleElementConversions(model.Compilation, source, destination, site, add);

      IReadOnlyList<SyntaxNode> elements = target switch
      {
         TupleExpressionSyntax tuple => [.. tuple.Arguments.Select(argument => argument.Expression)],
         DeclarationExpressionSyntax { Designation: ParenthesizedVariableDesignationSyntax designations } => designations.Variables,
         ParenthesizedVariableDesignationSyntax designations => designations.Variables,
         _ => [],
      };
      var parts = GetDeconstructedParts(info, source);
      for (var index = 0; index < info.Nested.Length && index < elements.Count; index++)
         AddDeconstructionConversions(model, info.Nested[index], elements[index], index < parts.Count ? parts[index] : null, add);
   }

   /// <summary>
   /// Adds the user-defined conversions that no cast names, those of the elements of a tuple conversion, those that a
   /// spread applies to its values, and the operator true or false that a condition, <c>&amp;&amp;</c> or <c>||</c> calls.
   /// Find-references reports the conversion of a cast itself.
   /// </summary>
   private static void AddOperatorCalls(SemanticModel model, IOperation operation, CallSites add)
   {
      var compilation = model.Compilation;
      switch (operation)
      {
         case IConversionOperation { OperatorMethod: { } conversion } converted when !IsInCast(converted):
            add.Add(ImplicitCallShapes.Conversion, converted.Syntax, conversion);
            break;
         case IConversionOperation { OperatorMethod: null, Operand.Type: { } source, Type: { } destination } converted:
            AddTupleElementConversions(compilation, source, destination, converted.Syntax, add);
            break;
         case IUnaryOperation { OperatorKind: UnaryOperatorKind.True or UnaryOperatorKind.False, OperatorMethod: { } test } unary:
            add.Add(ImplicitCallShapes.TrueOrFalse, unary.Syntax, test);
            break;
         case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr, OperatorMethod: { } logical, Syntax: BinaryExpressionSyntax binary } shortCircuit:
            add.Add(ImplicitCallShapes.TrueOrFalse, binary.OperatorToken, GetShortCircuitTest(logical, shortCircuit.OperatorKind));
            break;
         case ICompoundAssignmentOperation compound:
            add.Add(ImplicitCallShapes.Conversion, compound.Target.Syntax, compound.InConversion.MethodSymbol);
            add.Add(ImplicitCallShapes.Conversion, compound.Target.Syntax, compound.OutConversion.MethodSymbol);
            break;
         case ISpreadOperation { Syntax: SpreadElementSyntax syntax } spread:
            AddSpreadConversions(model, spread, syntax.OperatorToken, add);
            break;
      }
   }

   /// <summary>
   /// Adds the user-defined conversion that a spread applies to each of its values, or those of the elements of a tuple
   /// conversion that it applies, at <paramref name="site"/>.
   /// </summary>
   /// <remarks>
   /// The semantic model does not expose the type that a spread converts a tuple to, see
   /// <see cref="GetElementTarget"/>.
   /// </remarks>
   private static void AddSpreadConversions(SemanticModel model, ISpreadOperation spread, SyntaxToken site, CallSites add)
   {
      var conversion = spread.ElementConversion;
      if (conversion.MethodSymbol is { } method)
      {
         add.Add(ImplicitCallShapes.Conversion, site, method);
         return;
      }

      if (conversion is { Exists: true, IsIdentity: false }
         && spread.ElementType is { } source
         && StripNullable(source) is INamedTypeSymbol { IsTupleType: true }
         && spread.Parent is ICollectionExpressionOperation collection
         && GetElementTarget(model, collection, spread) is { } destination)
         AddTupleElementConversions(model.Compilation, source, destination, site, add);
   }

   /// <summary>
   /// Returns the type that the collection expression converts each value of the spread to.
   /// </summary>
   /// <returns>The type, or null when it is not known.</returns>
   /// <remarks>
   /// An array, a span, a builder's span or an interface names the type itself. A collection with Add methods converts
   /// the value to the parameter of the Add that it binds, so a value of the spread is bound as an element in its
   /// place, see <see cref="BindElementTarget"/>.
   /// </remarks>
   private static ITypeSymbol? GetElementTarget(SemanticModel model, ICollectionExpressionOperation collection, ISpreadOperation spread) =>
      (collection.Type, collection.ConstructMethod) switch
      {
         (IArrayTypeSymbol array, _) => array.ElementType,
         (_, { MethodKind: not MethodKind.Constructor, Parameters: [.., { Type: INamedTypeSymbol { TypeArguments: [var item] } items }] }) when IsReadOnlySpan(items) => item,
         (INamedTypeSymbol { TypeArguments: [var item] } span, _) when IsSpan(span) || IsReadOnlySpan(span) => item,
         (INamedTypeSymbol { TypeKind: TypeKind.Interface, TypeArguments: [var item] }, _) => item,
         ({ } type, _) => BindElementTarget(model, collection, type, spread),
         _ => null,
      };

   /// <summary>
   /// Returns the type that a collection expression of <paramref name="type"/> converts a value of the spread to.
   /// </summary>
   /// <returns>The type, or null when the value does not bind.</returns>
   /// <remarks>
   /// The value is the element of a collection expression: one cast to the type when the type has a name in source, and
   /// one in the place of <paramref name="collection"/> otherwise, see <see cref="BindInPlace"/>.
   /// </remarks>
   private static ITypeSymbol? BindElementTarget(SemanticModel model, ICollectionExpressionOperation collection, ITypeSymbol type, ISpreadOperation spread)
   {
      if (SpreadValue(model, spread) is not { } value)
         return null;

      var marker = new SyntaxAnnotation();
      var holder = SyntaxFactory.CollectionExpression(
         SyntaxFactory.SingletonSeparatedList<CollectionElementSyntax>(SyntaxFactory.ExpressionElement(value.WithAdditionalAnnotations(marker))));
      var bound = HasSourceName(type)
         ? BindSpeculatively(model, spread.Syntax.SpanStart, SyntaxFactory.CastExpression(ParseCollectionType(type), holder))
         : BindInPlace(model, collection, type, holder);
      return bound is { } speculative && speculative.Root.GetAnnotatedNodes(marker).FirstOrDefault() is ExpressionSyntax boundValue
         ? speculative.Model.GetTypeInfo(boundValue).ConvertedType
         : null;
   }

   /// <summary>
   /// Adds the user-defined conversion of each element of a tuple conversion from <paramref name="source"/> to
   /// <paramref name="destination"/>, at any depth and through nullable tuples, at <paramref name="site"/>.
   /// </summary>
   /// <remarks>
   /// The semantic model does not expose the conversions of the elements, so each pair of element types is classified as
   /// the compiler classifies it: the implicit conversion when there is one, and the explicit conversion of a cast
   /// otherwise.
   /// </remarks>
   private static void AddTupleElementConversions(
      Compilation compilation, ITypeSymbol source, ITypeSymbol destination, SyntaxNodeOrToken site, CallSites add)
   {
      if (StripNullable(source) is not INamedTypeSymbol { IsTupleType: true } from
         || StripNullable(destination) is not INamedTypeSymbol { IsTupleType: true } to
         || from.TupleElements.Length != to.TupleElements.Length)
         return;

      foreach (var (element, target) in from.TupleElements.Zip(to.TupleElements))
      {
         if (compilation.ClassifyCommonConversion(element.Type, target.Type).MethodSymbol is { } conversion)
            add.Add(ImplicitCallShapes.Conversion, site, conversion);
         else
            AddTupleElementConversions(compilation, element.Type, target.Type, site, add);
      }
   }

   private static ITypeSymbol StripNullable(ITypeSymbol type) =>
      type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var underlying] } ? underlying : type;

   /// <summary>
   /// An operand of a tuple equality, or an element of one: the code that gives its value, and its natural type, or null
   /// when it has none.
   /// </summary>
   /// <param name="IsLiteral">Whether the code is a tuple literal, whose elements the compiler compares as written.</param>
   /// <param name="IsDefault">Whether the code is a default literal, which takes the type of the other operand.</param>
   private readonly record struct TupleOperand(ExpressionSyntax Syntax, ITypeSymbol? Type, bool IsLiteral, bool IsDefault);

   /// <summary>
   /// Adds the user-defined operator that a tuple equality calls for each pair of elements, at the operator token. For an
   /// operator that does not return bool, it also adds the conversion to bool that tests the result, or else the
   /// operator false of <c>==</c> or the operator true of <c>!=</c>.
   /// </summary>
   /// <remarks>
   /// The semantic model does not expose these operators, so each pair is bound as a comparison in place of the tuple
   /// equality. The compiler compares the elements of a tuple literal as written, and the elements of any other tuple as
   /// values of their types, see <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Compilers/CSharp/Portable/Binder/Binder_TupleOperators.cs#L376-L394">GetTupleArgumentsOrPlaceholders</see>.
   /// A field access stands for such a value, as it is never a constant. The result's test follows
   /// <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Compilers/CSharp/Portable/Binder/Binder_TupleOperators.cs#L120-L172">PrepareBoolConversionAndTruthOperator</see>.
   /// </remarks>
   private static void AddTupleEqualityCalls(SemanticModel model, BinaryExpressionSyntax binary, CallSites add, CancellationToken cancellationToken)
   {
      AddElementComparisons(GetTupleOperand(model, binary.Left, cancellationToken), GetTupleOperand(model, binary.Right, cancellationToken));

      void AddElementComparisons(TupleOperand left, TupleOperand right)
      {
         if (GetTupleParts(model, left, right, cancellationToken) is { } leftParts
            && GetTupleParts(model, right, left, cancellationToken) is { } rightParts
            && !(left.IsDefault && right.IsDefault))
         {
            if (leftParts.Count == rightParts.Count)
            {
               foreach (var (leftPart, rightPart) in leftParts.Zip(rightParts))
                  AddElementComparisons(leftPart, rightPart);
            }

            return;
         }

         var comparison = SyntaxFactory.BinaryExpression(
            binary.Kind(), Parenthesize(left.Syntax.WithoutTrivia()), Parenthesize(right.Syntax.WithoutTrivia()));
         if (model.GetSpeculativeSymbolInfo(binary.SpanStart, comparison, SpeculativeBindingOption.BindAsExpression).Symbol
            is not IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator } comparer)
            return;

         add.Add(ImplicitCallShapes.TupleEquality, binary.OperatorToken, comparer);
         if (comparer.ReturnType.SpecialType == SpecialType.System_Boolean)
            return;

         var toBool = model.Compilation.ClassifyCommonConversion(comparer.ReturnType, model.Compilation.GetSpecialType(SpecialType.System_Boolean));
         add.Add(
            ImplicitCallShapes.TupleEquality,
            binary.OperatorToken,
            toBool.IsImplicit
               ? toBool.MethodSymbol
               : FindTruthOperator(comparer.ReturnType, binary.IsKind(SyntaxKind.EqualsExpression) ? WellKnownMemberNames.FalseOperatorName : WellKnownMemberNames.TrueOperatorName));
      }
   }

   private static TupleOperand GetTupleOperand(SemanticModel model, ExpressionSyntax syntax, CancellationToken cancellationToken)
   {
      var unwrapped = syntax.WithoutParentheses();
      return new TupleOperand(
         syntax,
         model.GetTypeInfo(syntax, cancellationToken).Type,
         unwrapped is TupleExpressionSyntax,
         unwrapped.IsKind(SyntaxKind.DefaultLiteralExpression));
   }

   /// <summary>
   /// Returns the elements of <paramref name="operand"/> that a tuple equality compares with those of
   /// <paramref name="other"/>.
   /// </summary>
   /// <returns>The elements, or null when the operand is not a tuple with more than one element.</returns>
   private static List<TupleOperand>? GetTupleParts(SemanticModel model, TupleOperand operand, TupleOperand other, CancellationToken cancellationToken)
   {
      if (operand.IsLiteral && operand.Syntax.WithoutParentheses() is TupleExpressionSyntax literal)
         return [.. literal.Arguments.Select(argument => GetTupleOperand(model, argument.Expression, cancellationToken))];

      // A default literal compares as a value of the other operand's type, so the other operand's elements stand for it.
      var (holder, type) = operand.IsDefault ? (other.Syntax, other.Type) : (operand.Syntax, operand.Type);
      if (type is null || StripNullable(type) is not INamedTypeSymbol { IsTupleType: true, TupleElements.Length: > 1 } tuple)
         return null;

      var value = SyntaxFactory.ParenthesizedExpression(holder.WithoutTrivia());
      ExpressionSyntax tupleValue = SymbolEqualityComparer.Default.Equals(type, tuple)
         ? value
         : SyntaxFactory.InvocationExpression(SyntaxFactory.MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression, value, SyntaxFactory.IdentifierName("GetValueOrDefault")));
      return [.. tuple.TupleElements.Select((element, index) => new TupleOperand(
         SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, tupleValue, SyntaxFactory.IdentifierName($"Item{index + 1}")),
         element.Type,
         IsLiteral: false,
         IsDefault: false))];
   }

   private static ExpressionSyntax WithoutParentheses(this ExpressionSyntax expression)
   {
      while (expression is ParenthesizedExpressionSyntax parenthesized)
         expression = parenthesized.Expression;

      return expression;
   }

   private static ExpressionSyntax Parenthesize(ExpressionSyntax expression) =>
      expression is ParenthesizedExpressionSyntax ? expression : SyntaxFactory.ParenthesizedExpression(expression);

   /// <summary>
   /// Returns the user-defined operator true or false that tests a value of <paramref name="type"/>: the first that the
   /// type or one of its base classes declares.
   /// </summary>
   /// <returns>The operator, or null when there is none.</returns>
   /// <remarks>
   /// An operator true or false takes a value of its declaring type, so only the type and its base classes declare one
   /// that applies.
   /// </remarks>
   private static IMethodSymbol? FindTruthOperator(ITypeSymbol type, string name)
   {
      for (var current = StripNullable(type); current is not null; current = current.BaseType)
      {
         if (current.GetMembers(name).OfType<IMethodSymbol>().FirstOrDefault(method => method.Parameters.Length == 1) is { } found)
            return found;
      }

      return null;
   }

   /// <summary>
   /// Adds the constructor or builder method that each params collection of a call creates its collection with, at the
   /// start of the argument list, and the Add calls of its elements, see <see cref="AddCollectionAddCalls"/>.
   /// </summary>
   private static void AddParamsCollectionCalls(SemanticModel model, SyntaxNode call, CallSites add, CancellationToken cancellationToken)
   {
      // The symbol rules out most calls before their operations are built.
      var parameters = model.GetSymbolInfo(call, cancellationToken).Symbol switch
      {
         IMethodSymbol method => method.Parameters,
         IPropertySymbol property => property.Parameters,
         _ => [],
      };
      if (parameters is not [.., { IsParamsCollection: true }] || Unwrap(model.GetOperation(call, cancellationToken), call) is not { } operation)
         return;

      SyntaxNodeOrToken site = call switch
      {
         InvocationExpressionSyntax invocation => invocation.ArgumentList.OpenParenToken,
         BaseObjectCreationExpressionSyntax { ArgumentList: { } arguments } => arguments.OpenParenToken,
         ElementAccessExpressionSyntax access => access.ArgumentList.OpenBracketToken,
         ElementBindingExpressionSyntax binding => binding.ArgumentList.OpenBracketToken,
         ConstructorInitializerSyntax initializer => initializer.ArgumentList.OpenParenToken,
         PrimaryConstructorBaseTypeSyntax baseType => baseType.ArgumentList.OpenParenToken,
         _ => call,
      };
      AddParamsCollections(model, operation, site, add);
   }

   private static void AddParamsCollections(SemanticModel model, IOperation call, SyntaxNodeOrToken site, CallSites add)
   {
      foreach (var argument in call.ChildOperations.OfType<IArgumentOperation>())
      {
         if (argument is not { ArgumentKind: ArgumentKind.ParamCollection, Value: ICollectionExpressionOperation collection })
            continue;

         add.Add(ImplicitCallShapes.CollectionExpression, site, collection.ConstructMethod);
         AddCollectionAddCalls(model, collection, add);
      }
   }

   /// <summary>
   /// Adds the Add call of each element of a collection initializer and the params collections of those calls, at the
   /// element's first token, and the params collections of the indexers of an object initializer, at the bracket, see
   /// <see cref="AddParamsCollectionCalls"/>.
   /// </summary>
   /// <remarks>
   /// Find-references reports an initializer's Add at the element's first token too, so a search lists it once.
   /// </remarks>
   private static void AddInitializerCalls(
      SemanticModel model, InitializerExpressionSyntax initializer, CallSites add, CancellationToken cancellationToken)
   {
      if (model.GetOperation(initializer, cancellationToken) is not IObjectOrCollectionInitializerOperation initialized)
         return;

      foreach (var element in initialized.Initializers)
      {
         if (element is IInvocationOperation { IsImplicit: true } elementAdd)
            add.Add(ImplicitCallShapes.CollectionInitializer, elementAdd.Syntax.GetFirstToken(), elementAdd.TargetMethod, initialized.Type);

         IOperation? call = element switch
         {
            IInvocationOperation invocation => invocation,
            ISimpleAssignmentOperation { Target: IPropertyReferenceOperation indexer } => indexer,
            IMemberInitializerOperation { InitializedMember: IPropertyReferenceOperation indexer } => indexer,
            _ => null,
         };
         if (call is not null)
            AddParamsCollections(model, call, call.Syntax is ImplicitElementAccessSyntax access ? access.ArgumentList.OpenBracketToken : call.Syntax, add);
      }
   }

   /// <summary>
   /// Adds the params collection of the base constructor call that the compiler inserts, at the site of
   /// <see cref="FindImplicitBaseCall"/>.
   /// </summary>
   private static void AddImplicitBaseCallParamsCollections(SemanticModel model, SyntaxNode declaration, CallSites add, CancellationToken cancellationToken)
   {
      // A base constructor with a params collection is rare, so it decides before any body is bound.
      if (model.GetDeclaredSymbol(declaration, cancellationToken) switch { IMethodSymbol constructor => constructor.ContainingType, INamedTypeSymbol declared => declared, _ => null }
         is not { BaseType.InstanceConstructors: var baseConstructors }
         || !baseConstructors.Any(constructor => constructor.Parameters is [.., { IsParamsCollection: true }]))
         return;

      if (FindImplicitBaseCall(model, declaration, cancellationToken) is { } call)
         AddParamsCollections(call.Model, call.Call, call.Site, add);
   }

   /// <summary>
   /// Returns the base constructor call that the compiler inserts in the constructor that a declaration holds: a
   /// constructor without an initializer, or a class's implicitly declared constructor or primary constructor without
   /// base arguments.
   /// </summary>
   /// <returns>
   /// The call at the constructor's name, or at the type's name for an implicitly declared or primary constructor, or
   /// null when the declaration holds no such call or the call does not bind.
   /// </returns>
   /// <remarks>
   /// The call of an implicitly declared constructor belongs to <see cref="GetImplicitConstructorDeclaration"/>.
   /// </remarks>
   internal static ImplicitBaseCall? FindImplicitBaseCall(SemanticModel model, SyntaxNode declaration, CancellationToken cancellationToken)
   {
      switch (declaration)
      {
         case ConstructorDeclarationSyntax { Initializer: null } constructor when !constructor.Modifiers.Any(SyntaxKind.StaticKeyword):
            return model.GetOperation(constructor, cancellationToken) is IConstructorBodyOperation { Initializer: IExpressionStatementOperation { Operation: IInvocationOperation call } }
               ? new ImplicitBaseCall(model, call, constructor.Identifier)
               : null;
         case TypeDeclarationSyntax type:
            return FindImplicitBaseCalls(model.Compilation, [type], cancellationToken) is [var (_, found)] ? found : null;
         default:
            return null;
      }
   }

   /// <summary>
   /// Returns the base constructor calls that the compiler inserts in the implicitly declared and primary constructors
   /// that type declarations of one compilation hold, as <see cref="FindImplicitBaseCall"/> does for each.
   /// </summary>
   /// <returns>Each declaration that holds such a call, with the call, at the type's name.</returns>
   /// <remarks>
   /// Each binding builds a copy of the compilation, so one copy writes out the calls of all the declarations.
   /// </remarks>
   internal static List<(TypeDeclarationSyntax Declaration, ImplicitBaseCall Call)> FindImplicitBaseCalls(
      Compilation compilation, IEnumerable<TypeDeclarationSyntax> declarations, CancellationToken cancellationToken)
   {
      var markers = new Dictionary<TypeDeclarationSyntax, SyntaxAnnotation>();
      foreach (var declaration in declarations)
      {
         if (!markers.ContainsKey(declaration)
            && compilation.GetSemanticModel(declaration.SyntaxTree).GetDeclaredSymbol(declaration, cancellationToken) is { } declared
            && HasImplicitBaseCall(declared, declaration))
            markers.Add(declaration, new SyntaxAnnotation());
      }

      var copy = compilation;
      var writtenTrees = new List<(SyntaxTree Tree, IGrouping<SyntaxTree, TypeDeclarationSyntax> Declarations)>();
      foreach (var group in markers.Keys.GroupBy(declaration => declaration.SyntaxTree))
      {
         var model = compilation.GetSemanticModel(group.Key);
         var root = group.Key.GetRoot(cancellationToken).ReplaceNodes(
            group,
            (original, rewritten) => WriteBaseCall(original, rewritten, markers[original], model, cancellationToken));
         var writtenTree = group.Key.WithRootAndOptions(root, group.Key.Options);
         copy = copy.ReplaceSyntaxTree(group.Key, writtenTree);
         writtenTrees.Add((writtenTree, group));
      }

      var calls = new List<(TypeDeclarationSyntax Declaration, ImplicitBaseCall Call)>();
      foreach (var (tree, group) in writtenTrees)
      {
         var writtenModel = copy.GetSemanticModel(tree);
         var root = tree.GetRoot(cancellationToken);
         foreach (var declaration in group)
         {
            if (root.GetAnnotatedNodes(markers[declaration]).FirstOrDefault() is not { } node)
               continue;

            var call = Unwrap(writtenModel.GetOperation(node, cancellationToken), node) switch
            {
               IConstructorBodyOperation { Initializer: IExpressionStatementOperation { Operation: IInvocationOperation invocation } } => invocation,
               IInvocationOperation invocation => invocation,
               _ => null,
            };
            if (call is not null)
               calls.Add((declaration, new ImplicitBaseCall(writtenModel, call, declaration.Identifier)));
         }
      }

      return calls;
   }

   /// <summary>
   /// Returns whether the declaration holds a constructor of a class whose base call has no syntax: a primary constructor
   /// without base arguments, or, on <see cref="GetImplicitConstructorDeclaration"/>, an implicitly declared
   /// parameterless constructor.
   /// </summary>
   private static bool HasImplicitBaseCall(INamedTypeSymbol type, TypeDeclarationSyntax declaration) =>
      type.TypeKind == TypeKind.Class
      && (declaration.ParameterList is not null
         ? declaration.BaseList?.Types.FirstOrDefault() is not PrimaryConstructorBaseTypeSyntax
         : type.InstanceConstructors.Any(constructor => constructor is { IsImplicitlyDeclared: true, Parameters: [] })
            && GetImplicitConstructorDeclaration(type)?.GetSyntax() == declaration);

   /// <summary>
   /// Returns the declaration that holds the base call of a type's implicitly declared constructor: its first type
   /// declaration, or null when it has none.
   /// </summary>
   /// <remarks>
   /// The Program of top-level statements also has compilation units among its declarations, which hold the statements.
   /// </remarks>
   internal static SyntaxReference? GetImplicitConstructorDeclaration(INamedTypeSymbol type) =>
      type.DeclaringSyntaxReferences.FirstOrDefault(reference => reference.GetSyntax() is TypeDeclarationSyntax);

   /// <summary>
   /// Returns <paramref name="rewritten"/> with the base call of the implicit or primary constructor of
   /// <paramref name="original"/> written out, which the annotation marks: an empty constructor, or base arguments
   /// <c>()</c>.
   /// </summary>
   /// <remarks>
   /// The semantic model exposes no operation for such a call and cannot speculate a constructor initializer outside a
   /// constructor.
   /// </remarks>
   private static TypeDeclarationSyntax WriteBaseCall(
      TypeDeclarationSyntax original, TypeDeclarationSyntax rewritten, SyntaxAnnotation marker, SemanticModel model, CancellationToken cancellationToken)
   {
      if (original.ParameterList is not null)
         return WithBaseArguments(original, rewritten, marker, model, cancellationToken);

      // The written constructor keeps the implicit one's accessibility, so a derived class in the same copy can call it.
      var accessibility = model.GetDeclaredSymbol(original, cancellationToken)?.InstanceConstructors
         .FirstOrDefault(constructor => constructor is { IsImplicitlyDeclared: true, Parameters: [] })?.DeclaredAccessibility ?? Accessibility.Public;
      var withBody = rewritten.OpenBraceToken.IsKind(SyntaxKind.None)
         ? rewritten.WithOpenBraceToken(SyntaxFactory.Token(SyntaxKind.OpenBraceToken))
            .WithCloseBraceToken(SyntaxFactory.Token(SyntaxKind.CloseBraceToken))
            .WithSemicolonToken(default)
         : rewritten;
      return withBody.AddMembers(
         SyntaxFactory.ConstructorDeclaration(original.Identifier.WithoutTrivia())
            .WithModifiers(GetAccessibilityModifiers(accessibility))
            .WithBody(SyntaxFactory.Block())
            .WithAdditionalAnnotations(marker));
   }

   internal static SyntaxTokenList GetAccessibilityModifiers(Accessibility accessibility)
   {
      SyntaxKind[] keywords = accessibility switch
      {
         Accessibility.Public => [SyntaxKind.PublicKeyword],
         Accessibility.Protected => [SyntaxKind.ProtectedKeyword],
         Accessibility.Internal => [SyntaxKind.InternalKeyword],
         Accessibility.ProtectedOrInternal => [SyntaxKind.ProtectedKeyword, SyntaxKind.InternalKeyword],
         Accessibility.ProtectedAndInternal => [SyntaxKind.PrivateKeyword, SyntaxKind.ProtectedKeyword],
         Accessibility.Private => [SyntaxKind.PrivateKeyword],
         _ => throw new InvalidOperationException($"Unexpected accessibility: {accessibility}")
      };

      return SyntaxFactory.TokenList(keywords.Select(SyntaxFactory.Token));
   }

   /// <summary>
   /// Returns <paramref name="rewritten"/> with empty base arguments on the base class, which the annotation marks, so
   /// the primary constructor of <paramref name="original"/> calls its base constructor explicitly.
   /// </summary>
   /// <param name="original">The declaration with the primary constructor, in the tree of <paramref name="model"/>.</param>
   /// <param name="rewritten">The declaration to add the base arguments to: <paramref name="original"/> or a rewrite of it.</param>
   /// <param name="annotation">The annotation to mark the base type with.</param>
   /// <param name="model">The semantic model of the tree that holds <paramref name="original"/>.</param>
   /// <param name="cancellationToken">The token to cancel the binding.</param>
   /// <remarks>
   /// The base class comes first in a base list, but another part of a partial type may name it instead, so the base
   /// class is then added by its full name.
   /// </remarks>
   internal static TypeDeclarationSyntax WithBaseArguments(
      TypeDeclarationSyntax original, TypeDeclarationSyntax rewritten, SyntaxAnnotation annotation, SemanticModel model, CancellationToken cancellationToken)
   {
      var baseList = rewritten.BaseList ?? SyntaxFactory.BaseList();
      var namesBaseClass = original.BaseList?.Types.FirstOrDefault() is { } first
         && model.GetTypeInfo(first.Type, cancellationToken).Type is { TypeKind: TypeKind.Class };
      var baseClass = model.GetDeclaredSymbol(original, cancellationToken)?.BaseType;
      var call = SyntaxFactory.PrimaryConstructorBaseType(
            namesBaseClass ? baseList.Types[0].Type : SyntaxFactory.ParseTypeName(baseClass?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ?? "object"),
            SyntaxFactory.ArgumentList())
         .WithAdditionalAnnotations(annotation);

      return rewritten.WithBaseList(baseList.WithTypes(namesBaseClass ? baseList.Types.Replace(baseList.Types[0], call) : baseList.Types.Insert(0, call)));
   }

   /// <summary>
   /// Returns the Add methods that a collection expression or params collection calls, see <see cref="AddCollectionAddCalls"/>.
   /// </summary>
   public static IEnumerable<IMethodSymbol> GetCollectionAddMethods(SemanticModel model, ICollectionExpressionOperation collection)
   {
      var calls = new CallSites();
      AddCollectionAddCalls(model, collection, calls);
      return calls.Sites.Select(call => call.Member).OfType<IMethodSymbol>();
   }

   /// <summary>
   /// Adds the Add call of each element of a collection expression whose type has Add methods, at the element, or at
   /// the <c>..</c> of a spread.
   /// </summary>
   /// <remarks>
   /// The semantic model does not expose the Add methods, so each element is bound as the element of a collection
   /// initializer, as the compiler binds it, see
   /// <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Compilers/CSharp/Portable/Binder/Binder_Conversions.cs#L1060-L1081">the collection expression conversion</see>.
   /// The initializer names the type when it has a name in source, and is target-typed in the collection's place
   /// otherwise, see <see cref="BindCollectionAddsInPlace"/>. A spread adds values of its element type, see
   /// <see cref="SpreadValue"/>.
   /// </remarks>
   private static void AddCollectionAddCalls(SemanticModel model, ICollectionExpressionOperation collection, CallSites add)
   {
      // The compiler calls Add only on a collection that it creates with the type's own constructor, or of a type parameter.
      if (collection.Type is not { } type
         || !(collection.ConstructMethod is { MethodKind: MethodKind.Constructor } constructor
            ? SymbolEqualityComparer.Default.Equals(constructor.ContainingType, type)
            : collection.ConstructMethod is null && type is ITypeParameterSymbol))
         return;

      var elements = new List<(SyntaxNodeOrToken Site, int Position, ExpressionSyntax Value)>();
      foreach (var element in collection.Elements)
      {
         var (site, value) = element switch
         {
            ISpreadOperation { Syntax: SpreadElementSyntax syntax } spread => ((SyntaxNodeOrToken)syntax.OperatorToken, SpreadValue(model, spread)),
            { Syntax: ExpressionSyntax expression } => (expression, expression.WithoutTrivia()),
            _ => (default(SyntaxNodeOrToken), null),
         };
         if (value is not null)
            elements.Add((site, element.Syntax.SpanStart, value));
      }

      var methods = HasSourceName(type)
         ? [.. elements.Select(element => BindCollectionAdd(model, element.Position, type, element.Value))]
         : BindCollectionAddsInPlace(model, collection, type, [.. elements.Select(element => element.Value)]);
      for (var index = 0; index < elements.Count; index++)
         add.Add(ImplicitCallShapes.CollectionExpression, elements[index].Site, methods[index], type);
   }

   /// <summary>
   /// Returns the Add method that a collection initializer of <paramref name="type"/> calls for <paramref name="element"/>,
   /// bound at <paramref name="position"/>.
   /// </summary>
   /// <returns>The method, or null when the element binds to none.</returns>
   private static IMethodSymbol? BindCollectionAdd(SemanticModel model, int position, ITypeSymbol type, ExpressionSyntax element)
   {
      // The annotation finds the element whatever initializers it holds.
      var marker = new SyntaxAnnotation();
      var item = AsInitializerElement(element).WithAdditionalAnnotations(marker);
      var creation = SyntaxFactory.ObjectCreationExpression(
         ParseCollectionType(type),
         argumentList: null,
         SyntaxFactory.InitializerExpression(SyntaxKind.CollectionInitializerExpression, SyntaxFactory.SingletonSeparatedList(item)));

      return BindSpeculatively(model, position, creation) is { } speculative
         && speculative.Root.GetAnnotatedNodes(marker).FirstOrDefault() is ExpressionSyntax bound
         ? speculative.Model.GetCollectionInitializerSymbolInfo(bound).Symbol as IMethodSymbol
         : null;
   }

   /// <summary>
   /// Returns the Add method that the collection expression calls for each of the values, bound as the elements of a
   /// target-typed collection initializer in its place, see <see cref="BindInPlace"/>.
   /// </summary>
   /// <returns>The methods in the order of the values, each null when its value binds to none.</returns>
   private static IMethodSymbol?[] BindCollectionAddsInPlace(
      SemanticModel model, ICollectionExpressionOperation collection, ITypeSymbol type, IReadOnlyList<ExpressionSyntax> values)
   {
      var methods = new IMethodSymbol?[values.Count];
      if (values.Count == 0)
         return methods;

      var markers = values.Select(_ => new SyntaxAnnotation()).ToList();
      var creation = SyntaxFactory.ImplicitObjectCreationExpression(
         SyntaxFactory.ArgumentList(),
         SyntaxFactory.InitializerExpression(
            SyntaxKind.CollectionInitializerExpression,
            SyntaxFactory.SeparatedList(values.Select((value, index) => AsInitializerElement(value).WithAdditionalAnnotations(markers[index])))));
      if (BindInPlace(model, collection, type, creation) is not { } bound)
         return methods;

      for (var index = 0; index < values.Count; index++)
      {
         if (bound.Root.GetAnnotatedNodes(markers[index]).FirstOrDefault() is ExpressionSyntax item)
            methods[index] = bound.Model.GetCollectionInitializerSymbolInfo(item).Symbol as IMethodSymbol;
      }

      return methods;
   }

   /// <summary>
   /// Returns the element as an initializer holds it: an assignment is parenthesized, as it would set a member otherwise.
   /// </summary>
   private static ExpressionSyntax AsInitializerElement(ExpressionSyntax element) =>
      element is AssignmentExpressionSyntax ? SyntaxFactory.ParenthesizedExpression(element) : element;

   /// <summary>
   /// Returns a semantic model that binds the code around the collection expression with <paramref name="replacement"/>
   /// in the expression's place, with the copy of that code.
   /// </summary>
   /// <returns>The model and the copy, or null when the replacement does not bind to <paramref name="type"/>.</returns>
   /// <remarks>
   /// Source cannot name a type built on an anonymous type, so the replacement takes the type as the collection
   /// expression takes it: from the code around it, which is a statement, expression body, constructor initializer,
   /// base type or field or property initializer. The innermost that binds is used, as a statement in a lambda in an
   /// initializer binds only as the initializer. Where overload resolution finds the replacement alone ambiguous, it
   /// binds as the other branch of a conditional whose first branch is the collection expression, which only the
   /// expression's own overload can take. A replacement that gets another type binds to nothing.
   /// </remarks>
   private static (SemanticModel Model, SyntaxNode Root)? BindInPlace(
      SemanticModel model, ICollectionExpressionOperation collection, ITypeSymbol type, ExpressionSyntax replacement)
   {
      if (GetWrittenCollection(collection) is not var (written, original, place))
         return null;

      // The copied code can hold expressions like the replacement, so the annotation finds the replacement.
      var marker = new SyntaxAnnotation();
      var placedReplacement = replacement.WithAdditionalAnnotations(marker);
      ExpressionSyntax[] forms =
      [
         placedReplacement,
         SyntaxFactory.ParenthesizedExpression(SyntaxFactory.ConditionalExpression(
            SyntaxFactory.LiteralExpression(SyntaxKind.TrueLiteralExpression), original, placedReplacement)),
      ];
      foreach (var (root, form) in written.Ancestors().Where(IsSpeculationRoot).SelectMany(root => forms.Select(form => (root, form))))
      {
         var copy = root.ReplaceNode(written, place(form));
         SemanticModel? speculative = null;
         var binds = copy switch
         {
            StatementSyntax statement => model.TryGetSpeculativeSemanticModel(root.SpanStart, statement, out speculative),
            ArrowExpressionClauseSyntax body => model.TryGetSpeculativeSemanticModel(root.SpanStart, body, out speculative),
            EqualsValueClauseSyntax initializer => model.TryGetSpeculativeSemanticModel(root.SpanStart, initializer, out speculative),
            ConstructorInitializerSyntax initializer => model.TryGetSpeculativeSemanticModel(root.SpanStart, initializer, out speculative),
            PrimaryConstructorBaseTypeSyntax baseType => model.TryGetSpeculativeSemanticModel(root.SpanStart, baseType, out speculative),
            _ => throw new InvalidOperationException($"Unexpected speculation root: {copy.Kind()}"),
         };

         // A nullable struct target converts the collection, so the collection's type is the one the nullable holds.
         if (binds
            && speculative is not null
            && copy.GetAnnotatedNodes(marker).FirstOrDefault() is ExpressionSyntax placed
            && speculative.GetTypeInfo(placed).ConvertedType is { } converted
            && SymbolEqualityComparer.Default.Equals(StripNullable(converted), type))
            return (speculative, copy);
      }

      return null;
   }

   /// <summary>
   /// Returns the syntax that writes the collection, the collection as a collection expression, and the syntax with an
   /// expression in the collection's place.
   /// </summary>
   /// <returns>The three, or null when the collection is written otherwise.</returns>
   /// <remarks>
   /// A params collection is written as the arguments it takes: the last of an argument list or of a collection
   /// initializer element. The expression takes the place of the first of them, with its name if it has one.
   /// </remarks>
   private static (SyntaxNode Written, ExpressionSyntax Original, Func<ExpressionSyntax, SyntaxNode> Place)? GetWrittenCollection(
      ICollectionExpressionOperation collection)
   {
      if (collection.Syntax is CollectionExpressionSyntax expression)
         return (expression, expression.WithoutTrivia(), replacement => replacement);

      var elements = collection.Elements.Select(element => element.Syntax).OfType<ExpressionSyntax>().ToList();
      if (elements.Count == 0 || elements.Count != collection.Elements.Length)
         return null;

      var original = SyntaxFactory.CollectionExpression(
         SyntaxFactory.SeparatedList<CollectionElementSyntax>(elements.Select(element => SyntaxFactory.ExpressionElement(element.WithoutTrivia()))));
      switch (elements[0].Parent)
      {
         case ArgumentSyntax { Parent: BaseArgumentListSyntax list } when elements.All(element => element.Parent is ArgumentSyntax argument && argument.Parent == list):
            {
               var taken = elements.Select(element => element.Parent).ToHashSet();
               var first = list.Arguments.First(taken.Contains);
               return (list, original, replacement => list.WithArguments(SyntaxFactory.SeparatedList(
                  list.Arguments.Where(argument => argument == first || !taken.Contains(argument))
                     .Select(argument => argument == first ? argument.WithExpression(replacement) : argument))));
            }

         case InitializerExpressionSyntax { RawKind: (int)SyntaxKind.ComplexElementInitializerExpression } initializer
            when elements.All(element => element.Parent == initializer):
            {
               var taken = elements.ToHashSet<SyntaxNode>();
               var first = initializer.Expressions.First(taken.Contains);
               return (initializer, original, replacement => initializer.WithExpressions(SyntaxFactory.SeparatedList(
                  initializer.Expressions.Where(item => item == first || !taken.Contains(item))
                     .Select(item => item == first ? replacement : item))));
            }

         default:
            return null;
      }
   }

   private static bool IsSpeculationRoot(SyntaxNode node) =>
      node is StatementSyntax and not BlockSyntax
         or ArrowExpressionClauseSyntax
         or ConstructorInitializerSyntax
         or PrimaryConstructorBaseTypeSyntax
         or EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax or VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax } };

   /// <summary>
   /// Returns a semantic model that binds the expression at <paramref name="position"/>, with the node that holds the
   /// expression: a statement in a body, or the initializer of a field or property.
   /// </summary>
   /// <returns>The model and the node, or null when the expression binds as neither.</returns>
   private static (SemanticModel Model, SyntaxNode Root)? BindSpeculatively(SemanticModel model, int position, ExpressionSyntax expression)
   {
      var statement = SyntaxFactory.ExpressionStatement(expression);
      if (model.TryGetSpeculativeSemanticModel(position, statement, out var speculative))
         return (speculative, statement);

      var initializer = SyntaxFactory.EqualsValueClause(expression);
      return model.TryGetSpeculativeSemanticModel(position, initializer, out speculative) ? (speculative, initializer) : null;
   }

   private static TypeSyntax ParseCollectionType(ITypeSymbol type) =>
      SyntaxFactory.ParseTypeName(type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));

   /// <summary>
   /// Returns an expression for a value of the type: a field of a default tuple, which is never a constant.
   /// </summary>
   /// <remarks>
   /// The type must have a name in source, see <see cref="HasSourceName"/>.
   /// </remarks>
   private static ExpressionSyntax ValueOf(ITypeSymbol type) =>
      SyntaxFactory.ParseExpression($"default(global::System.ValueTuple<{type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}>).Item1");

   /// <summary>
   /// Returns an expression for a value that the spread adds.
   /// </summary>
   /// <returns>The expression, or null when no expression gives a value of the spread's element type.</returns>
   /// <remarks>
   /// An element type with a name in source gives <see cref="ValueOf"/>. Any other element type is reached through the
   /// operand: an element of an array, else the Current of its GetEnumerator, its first element as for an inline array,
   /// or Enumerable.First for an operand that implements IEnumerable&lt;T&gt; explicitly. Each is bound at the spread and
   /// kept only when its type is the element type.
   /// </remarks>
   private static ExpressionSyntax? SpreadValue(SemanticModel model, ISpreadOperation spread)
   {
      if (spread is not { ElementType: { } type, Syntax: SpreadElementSyntax syntax })
         return null;

      if (HasSourceName(type))
         return ValueOf(type);

      var operand = Parenthesize(syntax.Expression.WithoutTrivia());
      var element = SyntaxFactory.ElementAccessExpression(
         operand,
         SyntaxFactory.BracketedArgumentList(SyntaxFactory.SeparatedList(Enumerable.Repeat(
            SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(0))),
            spread.Operand.Type is IArrayTypeSymbol array ? array.Rank : 1))));
      ExpressionSyntax[] candidates = spread.Operand.Type is IArrayTypeSymbol
         ? [element]
         :
         [
            SyntaxFactory.MemberAccessExpression(
               SyntaxKind.SimpleMemberAccessExpression,
               SyntaxFactory.InvocationExpression(
                  SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, operand, SyntaxFactory.IdentifierName("GetEnumerator"))),
               SyntaxFactory.IdentifierName("Current")),
            element,
            SyntaxFactory.InvocationExpression(
               SyntaxFactory.ParseExpression("global::System.Linq.Enumerable.First"),
               SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(operand)))),
         ];
      return candidates.FirstOrDefault(candidate => IsValueOf(model, syntax.SpanStart, candidate, type));
   }

   private static bool IsValueOf(SemanticModel model, int position, ExpressionSyntax value, ITypeSymbol type)
   {
      var marker = new SyntaxAnnotation();
      return BindSpeculatively(model, position, value.WithAdditionalAnnotations(marker)) is { } bound
         && bound.Root.GetAnnotatedNodes(marker).FirstOrDefault() is ExpressionSyntax boundValue
         && SymbolEqualityComparer.Default.Equals(bound.Model.GetTypeInfo(boundValue).Type, type);
   }

   /// <summary>
   /// Returns whether source can name the type, which it cannot for a type built on an anonymous type.
   /// </summary>
   private static bool HasSourceName(ITypeSymbol type) => type switch
   {
      INamedTypeSymbol { IsAnonymousType: true } => false,
      INamedTypeSymbol named => named.TypeArguments.All(HasSourceName) && (named.ContainingType is not { } containing || HasSourceName(containing)),
      IArrayTypeSymbol array => HasSourceName(array.ElementType),
      IPointerTypeSymbol pointer => HasSourceName(pointer.PointedAtType),
      IFunctionPointerTypeSymbol functionPointer =>
         HasSourceName(functionPointer.Signature.ReturnType) && functionPointer.Signature.Parameters.All(parameter => HasSourceName(parameter.Type)),
      _ => true,
   };

   /// <summary>
   /// Adds the members of the async method builder that an async function calls: Create, Start, Task, SetResult,
   /// SetException and SetStateMachine at its async keyword, and AwaitOnCompleted or AwaitUnsafeOnCompleted at each await
   /// of its own body.
   /// </summary>
   /// <remarks>
   /// The compiler finds each public member by name and signature, see
   /// <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Compilers/CSharp/Portable/Lowering/AsyncRewriter/AsyncMethodBuilderMemberCollection.cs#L420-L533">TryGetBuilderMember</see>.
   /// It calls AwaitUnsafeOnCompleted for an awaiter that implements ICriticalNotifyCompletion, see
   /// <see cref="AddAwaiterCalls"/>. For a dynamic awaiter, it emits both calls and picks one at run time, see
   /// <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Compilers/CSharp/Portable/Lowering/AsyncRewriter/AsyncMethodToStateMachineRewriter.cs#L557-L635">GenerateAwaitOnCompletedDynamic</see>.
   /// </remarks>
   private static void AddBuilderCalls(SemanticModel model, SyntaxNode function, CallSites add, CancellationToken cancellationToken)
   {
      var (asyncKeyword, symbol) = function switch
      {
         MethodDeclarationSyntax method => (method.Modifiers.First(modifier => modifier.IsKind(SyntaxKind.AsyncKeyword)), model.GetDeclaredSymbol(method, cancellationToken)),
         LocalFunctionStatementSyntax local => (local.Modifiers.First(modifier => modifier.IsKind(SyntaxKind.AsyncKeyword)), model.GetDeclaredSymbol(local, cancellationToken) as IMethodSymbol),
         AnonymousFunctionExpressionSyntax anonymous => (anonymous.AsyncKeyword, model.GetSymbolInfo(anonymous, cancellationToken).Symbol as IMethodSymbol),
         _ => throw new InvalidOperationException($"Unexpected async function: {function.Kind()}"),
      };
      if (symbol is not { IsAsync: true } || GetBuilderType(symbol) is not { } builder)
         return;

      var isGeneric = builder.Arity == 1;
      add.Add(ImplicitCallShapes.AsyncMethodBuilder, asyncKeyword, FindBuilderMember(builder, "Create", member => member is IMethodSymbol { IsStatic: true, Parameters: [], IsGenericMethod: false, RefKind: RefKind.None } create
         && SymbolEqualityComparer.Default.Equals(create.ReturnType, builder.OriginalDefinition)));
      add.Add(ImplicitCallShapes.AsyncMethodBuilder, asyncKeyword, FindBuilderMember(builder, "Task", member => member is IPropertySymbol { IsStatic: false, Parameters: [] }), builder);
      add.Add(ImplicitCallShapes.AsyncMethodBuilder, asyncKeyword, FindBuilderMember(builder, "Start", member => IsBuilderMethod(member, arity: 1, RefKind.Ref)), builder);
      add.Add(ImplicitCallShapes.AsyncMethodBuilder, asyncKeyword, FindBuilderMember(builder, "SetResult", member => isGeneric
         ? IsBuilderMethod(member, arity: 0, RefKind.None) && member is IMethodSymbol { Parameters: [{ Type: ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Type, Ordinal: 0 } }] }
         : IsBuilderMethod(member, arity: 0)), builder);
      add.Add(ImplicitCallShapes.AsyncMethodBuilder, asyncKeyword, FindBuilderMember(builder, "SetException", member => IsBuilderMethod(member, arity: 0, RefKind.None)
         && member is IMethodSymbol { Parameters: [{ Type: { Name: "Exception", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } }] }), builder);
      add.Add(ImplicitCallShapes.AsyncMethodBuilder, asyncKeyword, FindBuilderMember(builder, "SetStateMachine", member => IsBuilderMethod(member, arity: 0, RefKind.None)
         && member is IMethodSymbol { Parameters: [{ Type: { Name: "IAsyncStateMachine", ContainingNamespace: { Name: "CompilerServices" } } }] }), builder);

      var awaitOnCompleted = FindBuilderMember(builder, "AwaitOnCompleted", member => IsBuilderMethod(member, arity: 2, RefKind.Ref, RefKind.Ref));
      var awaitUnsafeOnCompleted = FindBuilderMember(builder, "AwaitUnsafeOnCompleted", member => IsBuilderMethod(member, arity: 2, RefKind.Ref, RefKind.Ref));
      foreach (var (awaitKeyword, info) in GetSuspensions(model, function))
      {
         if (info.IsDynamic)
         {
            add.Add(ImplicitCallShapes.AsyncMethodBuilder, awaitKeyword, awaitOnCompleted, builder);
            add.Add(ImplicitCallShapes.AsyncMethodBuilder, awaitKeyword, awaitUnsafeOnCompleted, builder);
         }
         else if (info.GetAwaiterMethod is { ReturnType: var awaiter })
         {
            add.Add(ImplicitCallShapes.AsyncMethodBuilder, awaitKeyword, IsCriticalAwaiter(model.Compilation, awaiter) ? awaitUnsafeOnCompleted : awaitOnCompleted, builder);
         }
      }
   }

   /// <summary>
   /// Returns the builder type of an async function: the one that its own AsyncMethodBuilder attribute names, or else
   /// the one that the attribute of its return type names, constructed with the task's result type.
   /// </summary>
   /// <returns>The builder type, or null when no attribute names one.</returns>
   /// <remarks>
   /// An async void function or an async iterator always uses the framework's builder, whatever its attribute names, see
   /// <see href="https://github.com/dotnet/roslyn/blob/1324e1d34a0490454837a22370e75bbaeecffb87/src/Compilers/CSharp/Portable/Lowering/AsyncRewriter/AsyncMethodBuilderMemberCollection.cs#L112-L179">TryCreate</see>.
   /// </remarks>
   private static INamedTypeSymbol? GetBuilderType(IMethodSymbol function)
   {
      if (function.ReturnsVoid
         || function.IsIterator
         || function.ReturnType is not INamedTypeSymbol { Arity: <= 1 } returnType
         || (GetNamedBuilder(function.GetAttributes()) ?? GetNamedBuilder(returnType.OriginalDefinition.GetAttributes())) is not { } builder)
         return null;

      return returnType.TypeArguments switch
      {
         [] => builder.IsGenericType ? null : builder,
         [var result] => builder is { IsUnboundGenericType: true, Arity: 1 } ? builder.ConstructedFrom.Construct(result) : null,
         _ => null,
      };

      static INamedTypeSymbol? GetNamedBuilder(IEnumerable<AttributeData> attributes) =>
         attributes.FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == AsyncMethodBuilderAttribute)?.ConstructorArguments
            is [{ Value: INamedTypeSymbol builder }]
            ? builder
            : null;
   }

   /// <summary>
   /// Returns the public member of <paramref name="builder"/> with the name whose declaration matches, as the member of
   /// the constructed builder.
   /// </summary>
   /// <returns>The member, or null when the builder declares none.</returns>
   private static ISymbol? FindBuilderMember(INamedTypeSymbol builder, string name, Func<ISymbol, bool> matches)
   {
      var declared = builder.OriginalDefinition.GetMembers(name).FirstOrDefault(member => member.DeclaredAccessibility == Accessibility.Public && matches(member));
      return declared is null
         ? null
         : builder.GetMembers(name).FirstOrDefault(member => SymbolEqualityComparer.Default.Equals(member.OriginalDefinition, declared));
   }

   /// <summary>
   /// Returns whether the member is an instance method of a builder that returns void, with the arity and with one
   /// parameter of each ref kind, whose types are the method's type parameters in order when it is generic.
   /// </summary>
   private static bool IsBuilderMethod(ISymbol member, int arity, params RefKind[] refKinds) =>
      member is IMethodSymbol { IsStatic: false, ReturnsVoid: true } method
      && method.Arity == arity
      && method.Parameters.Select(parameter => parameter.RefKind).SequenceEqual(refKinds)
      && (arity == 0 || method.Parameters.Select(parameter => parameter.Type).SequenceEqual(method.TypeParameters, SymbolEqualityComparer.Default));

   /// <summary>
   /// Returns the points at which the body of an async function can suspend, each with the await keyword and the awaiter
   /// that it awaits on: each await, the MoveNextAsync and the DisposeAsync of each await foreach, and the DisposeAsync of
   /// each await using. The awaits of a nested function belong to that function.
   /// </summary>
   private static IEnumerable<(SyntaxToken Await, AwaitExpressionInfo Info)> GetSuspensions(SemanticModel model, SyntaxNode function)
   {
      foreach (var node in function.DescendantNodes(node => node == function || node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
      {
         switch (node)
         {
            case AwaitExpressionSyntax await:
               yield return (await.AwaitKeyword, model.GetAwaitExpressionInfo(await));
               break;
            case CommonForEachStatementSyntax forEach when forEach.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword):
               var info = model.GetForEachStatementInfo(forEach);
               yield return (forEach.AwaitKeyword, info.MoveNextAwaitableInfo);
               yield return (forEach.AwaitKeyword, info.DisposeAwaitableInfo);
               break;
            case UsingStatementSyntax @using when @using.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword):
               yield return (@using.AwaitKeyword, model.GetAwaitExpressionInfo(@using));
               break;
            case LocalDeclarationStatementSyntax declaration
               when declaration.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword) && declaration.UsingKeyword.IsKind(SyntaxKind.UsingKeyword):
               yield return (declaration.AwaitKeyword, model.GetAwaitExpressionInfo(declaration));
               break;
         }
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
