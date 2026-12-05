using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Operations;

namespace DotLens.Tools.Analysis;

internal sealed partial class UsageAnalysis
{
   private const string IndexerName = "this[]";

   private Dictionary<(DynamicUseKind Kind, string Name), List<DynamicSite>>? _dynamicUses;

   /// <summary>
   /// A way that code uses a member on a dynamic value, which the runtime binds by name.
   /// </summary>
   private enum DynamicUseKind
   {
      /// <summary>
      /// A call of an instance method, or of a delegate that an instance property, field or event holds.
      /// </summary>
      Invoke,

      /// <summary>A get, set, add or remove of an instance property, field or event.</summary>
      Member,

      /// <summary>An access of an instance indexer.</summary>
      Index,

      /// <summary>
      /// A call through an interface member, by its documentation ID, as a using of a dynamic value makes.
      /// </summary>
      /// <remarks>
      /// The ID matches every interface of that full name, a source polyfill included.
      /// </remarks>
      InterfaceCall,
   }

   /// <summary>
   /// A use of a member on a dynamic value, with the name that it matches members by.
   /// </summary>
   private readonly record struct DynamicUse(DynamicUseKind Kind, string Name, int Arguments = 0, int TypeArguments = 0);

   /// <summary>
   /// A site of a <see cref="DynamicUse"/>, with the counts of the arguments and the type arguments it passes and the
   /// referrers of its code.
   /// </summary>
   private sealed record DynamicSite(int Arguments, int TypeArguments, List<ISymbol?> Referrers);

   /// <summary>
   /// Returns the symbols whose code uses the symbol on a dynamic value, with null for code that belongs to no symbol.
   /// </summary>
   /// <remarks>
   /// Find-references reports no use on a dynamic value, because only the runtime binds it to a member of the value's
   /// type. So a use counts for every member that it can bind to by name and by the counts of its arguments, whatever
   /// the member's type and accessibility. Only instance members outside extension blocks count, because the runtime
   /// binder binds neither a static member nor an extension member to a dynamic receiver, as RuntimeBinderTests pins.
   /// The uses are those of <see cref="GetDynamicUses"/>.
   /// </remarks>
   private async Task<IReadOnlyList<ISymbol?>> GetDynamicReferrersAsync(ISymbol symbol, CancellationToken cancellationToken)
   {
      if (symbol is not (IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol))
         return [];

      var uses = await GetDynamicUseIndexAsync(cancellationToken);
      if (uses.Count == 0)
         return [];

      var referrers = new List<ISymbol?>();
      var isInstanceMember = symbol is { IsStatic: false, ContainingType.IsExtension: false };
      switch (symbol)
      {
         case IMethodSymbol { MethodKind: MethodKind.Ordinary } method when isInstanceMember:
            Add(DynamicUseKind.Invoke, method.Name, site =>
               Accepts(method.Parameters, site.Arguments) && (site.TypeArguments == 0 || site.TypeArguments == method.Arity));
            break;
         case IPropertySymbol { IsIndexer: true } indexer when isInstanceMember:
            Add(DynamicUseKind.Index, IndexerName, site => Accepts(indexer.Parameters, site.Arguments));
            break;
         case IPropertySymbol or IFieldSymbol or IEventSymbol when isInstanceMember:
            Add(DynamicUseKind.Member, symbol.Name, _ => true);
            Add(DynamicUseKind.Invoke, symbol.Name, _ => true);
            break;
      }

      if (symbol is IMethodSymbol or IPropertySymbol && uses.Keys.Any(use => use.Kind == DynamicUseKind.InterfaceCall))
      {
         foreach (var implemented in await SymbolFinder.FindImplementedInterfaceMembersAsync(symbol, _solution, cancellationToken: cancellationToken))
         {
            if (implemented.OriginalDefinition.GetDocumentationCommentId() is { } id)
               Add(DynamicUseKind.InterfaceCall, id, _ => true);
         }
      }

      return referrers;

      void Add(DynamicUseKind kind, string name, Func<DynamicSite, bool> binds)
      {
         if (uses.TryGetValue((kind, name), out var sites))
            referrers.AddRange(sites.Where(binds).SelectMany(site => site.Referrers));
      }
   }

   /// <summary>
   /// Returns the sites of the solution that use a member on a dynamic value, keyed by the kind of use and the name it
   /// matches, see <see cref="GetDynamicUses"/>, found in one scan of the solution's code.
   /// </summary>
   private async Task<Dictionary<(DynamicUseKind Kind, string Name), List<DynamicSite>>> GetDynamicUseIndexAsync(CancellationToken cancellationToken)
   {
      if (_dynamicUses is { } known)
         return known;

      var uses = new Dictionary<(DynamicUseKind Kind, string Name), List<DynamicSite>>();
      foreach (var project in _solution.Projects)
      {
         if (!project.SupportsCompilation)
            continue;

         IEnumerable<Document> documents = [.. project.Documents, .. await project.GetSourceGeneratedDocumentsAsync(cancellationToken)];
         foreach (var document in documents)
         {
            if (await document.GetSemanticModelAsync(cancellationToken) is not { } model)
               continue;

            var root = await model.SyntaxTree.GetRootAsync(cancellationToken);
            var referrersAt = new Dictionary<TextSpan, List<ISymbol?>>();
            foreach (var operation in FindOperations(model, root, cancellationToken))
            {
               foreach (var use in GetDynamicUses(operation))
               {
                  var span = operation.Syntax.Span;
                  if (!referrersAt.TryGetValue(span, out var referrers))
                     referrersAt[span] = referrers = GetReferrersAt(model, root, span, cancellationToken);

                  if (!uses.TryGetValue((use.Kind, use.Name), out var sites))
                     uses[(use.Kind, use.Name)] = sites = [];
                  sites.Add(new DynamicSite(use.Arguments, use.TypeArguments, referrers));
               }
            }
         }
      }

      _dynamicUses = uses;
      return uses;
   }

   /// <summary>
   /// Returns each operation in the syntax tree once.
   /// </summary>
   private static IEnumerable<IOperation> FindOperations(
      SemanticModel model, SyntaxNode root, CancellationToken cancellationToken)
   {
      var visited = new HashSet<IOperation>();
      var pending = new Stack<SyntaxNode>([root]);
      while (pending.TryPop(out var node))
      {
         if (model.GetOperation(node, cancellationToken) is { } operation)
         {
            var top = operation;
            while (top.Parent is { } parent)
               top = parent;

            if (visited.Add(top))
            {
               foreach (var descendant in top.DescendantsAndSelf())
                  yield return descendant;
            }

            // The operation of a type covers only its primary constructor, so its members need their own visit.
            if (node is not (CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or BaseTypeDeclarationSyntax))
               continue;
         }

         foreach (var child in node.ChildNodes())
            pending.Push(child);
      }
   }

   /// <summary>
   /// Returns whether a call with the count of arguments can bind to the parameters, with optional parameters left out
   /// and a params parameter that takes any count.
   /// </summary>
   private static bool Accepts(IReadOnlyList<IParameterSymbol> parameters, int arguments)
   {
      var required = parameters.Count(parameter => !parameter.IsOptional && !parameter.IsParams);
      return arguments >= required && (arguments <= parameters.Count || parameters.Any(parameter => parameter.IsParams));
   }

   /// <summary>
   /// Returns the uses of members that the operation makes on a dynamic value.
   /// </summary>
   /// <remarks>
   /// A member access, an invocation or an indexer access on a dynamic value uses a member of the value's runtime type.
   /// A using of a dynamic value calls Dispose or DisposeAsync through the interface. An await of a dynamic value calls
   /// GetAwaiter on it, and IsCompleted, GetResult and the completion interfaces on the awaiter. A call with a dynamic
   /// argument on a value that is not dynamic needs no use, because find-references reports its candidate members. An
   /// operator or a conversion of a dynamic value needs none either, because every user-defined operator and conversion
   /// is a root, see <see cref="IsOpen"/>.
   /// </remarks>
   private static IEnumerable<DynamicUse> GetDynamicUses(IOperation operation)
   {
      switch (operation)
      {
         case IDynamicInvocationOperation { Operation: IDynamicMemberReferenceOperation member } invocation when IsDynamic(member.Instance):
            return [new DynamicUse(DynamicUseKind.Invoke, member.MemberName, invocation.Arguments.Length, member.TypeArguments.Length)];
         case IDynamicMemberReferenceOperation member when IsDynamic(member.Instance) && !IsInvoked(member):
            return [new DynamicUse(DynamicUseKind.Member, member.MemberName)];
         case IDynamicIndexerAccessOperation indexer when IsDynamic(indexer.Operation):
            return [new DynamicUse(DynamicUseKind.Index, IndexerName, indexer.Arguments.Length)];
         case IUsingOperation { Resources: var resources } @using when IsDynamicResource(resources):
            return [DisposeUse(@using.IsAsynchronous)];
         case IUsingDeclarationOperation { DeclarationGroup: var declarations } declaration when IsDynamicResource(declarations):
            return [DisposeUse(declaration.IsAsynchronous)];
         case IAwaitOperation awaited when IsDynamic(awaited.Operation):
            return
            [
               new DynamicUse(DynamicUseKind.Invoke, WellKnownMemberNames.GetAwaiter),
               new DynamicUse(DynamicUseKind.Member, WellKnownMemberNames.IsCompleted),
               new DynamicUse(DynamicUseKind.Invoke, WellKnownMemberNames.GetResult),
               new DynamicUse(DynamicUseKind.InterfaceCall, "M:System.Runtime.CompilerServices.INotifyCompletion.OnCompleted(System.Action)"),
               new DynamicUse(DynamicUseKind.InterfaceCall, "M:System.Runtime.CompilerServices.ICriticalNotifyCompletion.UnsafeOnCompleted(System.Action)"),
            ];
         default:
            return [];
      }

      static bool IsDynamic(IOperation? value) => value?.Type?.TypeKind == TypeKind.Dynamic;

      static bool IsInvoked(IDynamicMemberReferenceOperation member) =>
         member.Parent is IDynamicInvocationOperation invocation && invocation.Operation == member;

      static bool IsDynamicResource(IOperation resources) => resources switch
      {
         IVariableDeclarationGroupOperation group => group.Declarations.SelectMany(declaration => declaration.Declarators).Any(declarator => declarator.Symbol.Type.TypeKind == TypeKind.Dynamic),
         _ => IsDynamic(resources),
      };

      static DynamicUse DisposeUse(bool isAsynchronous) => new(
         DynamicUseKind.InterfaceCall,
         isAsynchronous ? "M:System.IAsyncDisposable.DisposeAsync" : "M:System.IDisposable.Dispose");
   }
}
