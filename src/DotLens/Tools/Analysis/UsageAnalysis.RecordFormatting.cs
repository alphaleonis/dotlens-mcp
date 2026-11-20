using Microsoft.CodeAnalysis.Operations;

namespace DotLens.Tools.Analysis;

internal sealed partial class UsageAnalysis
{
   private readonly Dictionary<INamedTypeSymbol, IReadOnlyList<ISymbol>> _printedByPrintMembers = new(SymbolEqualityComparer.Default);
   private FormattingIndex? _formattingIndex;

   /// <summary>
   /// A way that code starts a record's generated printing.
   /// </summary>
   private enum PrintEntry
   {
      /// <summary>A call of the record's ToString, such as a format of a value of the record.</summary>
      Format,

      /// <summary>A call of the record's PrintMembers.</summary>
      PrintMembers,
   }

   /// <summary>
   /// A site that starts the printing of a value of the target: a record, or a type parameter of a generic type.
   /// </summary>
   /// <param name="Through">
   /// The type parameter of a generic type in source that the target is a type argument for, or null when the site prints
   /// the target itself. Such a site prints the target only when the generic type's code prints its type parameter.
   /// </param>
   private readonly record struct PrintSite(PrintEntry Entry, ITypeSymbol Target, ITypeParameterSymbol? Through);

   /// <summary>
   /// The referrers of the sites that start a record's printing, keyed by the entry and <see cref="SymbolKey"/> of the
   /// record, and the printed members whose types mention a record, keyed by <see cref="SymbolKey"/> of that record.
   /// </summary>
   private sealed record FormattingIndex(
      Dictionary<(PrintEntry Entry, string Record), List<ISymbol?>> Sites,
      Dictionary<string, List<ISymbol>> Holders);

   /// <summary>
   /// Returns the symbols whose code formats a record whose generated printing reads the symbol, with null for code that
   /// belongs to no symbol.
   /// </summary>
   /// <remarks>
   /// A record's generated ToString calls PrintMembers. A generated PrintMembers reads the printed members that its
   /// record declares, see <see cref="IsPrintedMember"/>, and then calls the base record's PrintMembers. A hand-written
   /// ToString ends that chain, and so does a hand-written PrintMembers, which the chain then reaches as a symbol.
   /// Code starts the printing at the sites that <see cref="FindPrintSites"/> finds. A site on a base record or on an
   /// interface in source counts for the records that derive from it or implement it too, because reflection or a
   /// deserializer can create such a record without a conversion in source. A printed member whose type mentions a record formats that record whenever the record that declares
   /// the member prints it.
   /// </remarks>
   private async Task<IReadOnlyList<ISymbol?>> GetFormattingReferrersAsync(ISymbol symbol, CancellationToken cancellationToken)
   {
      if (!IsPrintedMember(symbol) && !IsHandWrittenPrintMembers(symbol))
         return [];

      var index = await GetFormattingIndexAsync(cancellationToken);
      var referrers = new List<ISymbol?>();
      var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { symbol };
      var pending = new Queue<ISymbol>([symbol]);
      while (pending.TryDequeue(out var printed))
      {
         if (printed.ContainingType is not { } record)
            continue;

         foreach (var runtime in await GetSelfAndDerivedRecordsAsync(record.OriginalDefinition, cancellationToken))
         {
            if (!GetPrintedByPrintMembers(runtime).Any(reached => IsSameDefinition(reached, printed)))
               continue;

            foreach (var key in BaseRecords(runtime).Select(SymbolKey).OfType<string>())
            {
               if (index.Sites.TryGetValue((PrintEntry.PrintMembers, key), out var sites))
                  referrers.AddRange(sites);
            }

            if (!HasGeneratedToString(runtime))
               continue;

            var formatted = BaseRecords(runtime).Concat(runtime.AllInterfaces.Select(implemented => implemented.OriginalDefinition));
            foreach (var key in formatted.Select(SymbolKey).OfType<string>())
            {
               if (index.Sites.TryGetValue((PrintEntry.Format, key), out var sites))
                  referrers.AddRange(sites);

               if (index.Holders.TryGetValue(key, out var holders))
               {
                  foreach (var holder in holders.Where(visited.Add))
                     pending.Enqueue(holder);
               }
            }
         }
      }

      return referrers;
   }

   /// <summary>
   /// Returns the record and the records it derives from.
   /// </summary>
   private static IEnumerable<INamedTypeSymbol> BaseRecords(INamedTypeSymbol record)
   {
      for (INamedTypeSymbol? current = record; current is { IsRecord: true }; current = current.BaseType)
         yield return current.OriginalDefinition;
   }

   /// <summary>
   /// Returns the symbols that the record's PrintMembers reaches: the printed members of each record whose generated
   /// PrintMembers runs, up to the first hand-written PrintMembers, which it includes.
   /// </summary>
   private IReadOnlyList<ISymbol> GetPrintedByPrintMembers(INamedTypeSymbol record)
   {
      if (_printedByPrintMembers.TryGetValue(record, out var known))
         return known;

      var printed = new List<ISymbol>();
      for (INamedTypeSymbol? current = record; current is { IsRecord: true }; current = current.BaseType)
      {
         if (current.GetMembers(WellKnownMemberNames.PrintMembersMethodName).OfType<IMethodSymbol>().FirstOrDefault(IsPrintMembers)
            is { IsImplicitlyDeclared: false } handWritten)
         {
            printed.Add(handWritten.OriginalDefinition);
            break;
         }

         printed.AddRange(current.GetMembers().Where(IsPrintedMember).Select(member => member.OriginalDefinition));
      }

      _printedByPrintMembers[record] = printed;
      return printed;
   }

   /// <summary>
   /// Returns whether the ToString that a value of the record calls is one that the compiler generates.
   /// </summary>
   /// <remarks>
   /// A record inherits ToString only when a base record seals it.
   /// </remarks>
   private static bool HasGeneratedToString(INamedTypeSymbol record)
   {
      for (INamedTypeSymbol? current = record; current is not null; current = current.BaseType)
      {
         if (current.GetMembers(WellKnownMemberNames.ObjectToString).OfType<IMethodSymbol>()
            .FirstOrDefault(method => method is { IsStatic: false, Parameters.IsEmpty: true }) is { } toString)
         {
            return current.IsRecord && toString.IsImplicitlyDeclared;
         }
      }

      return false;
   }

   /// <summary>
   /// Returns whether a record's generated PrintMembers prints the member: a public instance field, or a public instance
   /// property with a getter that is neither an indexer nor an override.
   /// </summary>
   private static bool IsPrintedMember(ISymbol member) =>
      member is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, ContainingType.IsRecord: true }
      && member switch
      {
         IFieldSymbol => true,
         IPropertySymbol property => property is { IsIndexer: false, IsOverride: false, GetMethod: not null },
         _ => false,
      };

   private static bool IsHandWrittenPrintMembers(ISymbol symbol) =>
      symbol is IMethodSymbol { IsImplicitlyDeclared: false, ContainingType.IsRecord: true } method && IsPrintMembers(method);

   private static bool IsPrintMembers(IMethodSymbol method) =>
      method is { Name: WellKnownMemberNames.PrintMembersMethodName, IsStatic: false, Parameters: [var builder] }
      && builder.Type.ToDisplayString() == "System.Text.StringBuilder";

   /// <summary>
   /// Returns the formatting sites of the solution, found in one scan of its code.
   /// </summary>
   /// <remarks>
   /// A generic type in source prints its type parameter when its code prints a value of the type parameter, or hands
   /// the type parameter on to a generic type that prints it. A record that is a type argument for such a type parameter
   /// prints where code uses the constructed type.
   /// </remarks>
   private async Task<FormattingIndex> GetFormattingIndexAsync(CancellationToken cancellationToken)
   {
      if (_formattingIndex is { } known)
         return known;

      var index = new FormattingIndex([], new Dictionary<string, List<ISymbol>>(StringComparer.Ordinal));
      var printedTypeParameters = new HashSet<string>(StringComparer.Ordinal);
      var typeParameterFlows = new List<(string Target, string Through)>();
      var recordFlows = new List<(string Record, string Through, List<ISymbol?> Referrers)>();
      foreach (var project in _solution.Projects)
      {
         if (!project.SupportsCompilation || await project.GetCompilationAsync(cancellationToken) is not { } compilation)
            continue;

         var types = compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type, cancellationToken).OfType<INamedTypeSymbol>().ToList();
         typeParameterFlows.AddRange(types.SelectMany(InheritedTypeParameterFlows));
         foreach (var member in types.Where(type => type.IsRecord).SelectMany(record => record.GetMembers()).Where(IsPrintedMember))
         {
            var type = member is IFieldSymbol field ? field.Type : ((IPropertySymbol)member).Type;
            foreach (var held in PrintablesIn(type).OfType<INamedTypeSymbol>())
               Add(index.Holders, SymbolKey(held), member);
         }

         IEnumerable<Document> documents = [.. project.Documents, .. await project.GetSourceGeneratedDocumentsAsync(cancellationToken)];
         foreach (var document in documents)
         {
            if (await document.GetSemanticModelAsync(cancellationToken) is not { } model)
               continue;

            var root = await model.SyntaxTree.GetRootAsync(cancellationToken);
            foreach (var (site, span) in FindPrintSites(model, root, cancellationToken))
            {
               var through = site.Through is { } parameter ? TypeParameterKey(parameter) : null;
               switch (site.Target)
               {
                  case ITypeParameterSymbol target when TypeParameterKey(target) is { } targetKey:
                     if (site.Through is null)
                        printedTypeParameters.Add(targetKey);
                     else if (through is not null)
                        typeParameterFlows.Add((targetKey, through));
                     break;
                  case INamedTypeSymbol record when SymbolKey(record) is { } recordKey:
                     var referrers = GetReferrersAt(model, root, span, cancellationToken);
                     if (site.Through is null)
                        AddRange(index.Sites, (site.Entry, recordKey), referrers);
                     else if (through is not null)
                        recordFlows.Add((recordKey, through, referrers));
                     break;
               }
            }
         }
      }

      bool added;
      do
      {
         added = false;
         foreach (var (target, through) in typeParameterFlows)
            added |= printedTypeParameters.Contains(through) && printedTypeParameters.Add(target);
      }
      while (added);

      foreach (var (record, _, referrers) in recordFlows.Where(flow => printedTypeParameters.Contains(flow.Through)))
         AddRange(index.Sites, (PrintEntry.Format, record), referrers);

      _formattingIndex = index;
      return index;

      static void Add<TKey, TValue>(Dictionary<TKey, List<TValue>> lists, TKey? key, TValue value)
         where TKey : notnull
      {
         if (key is not null)
            AddRange(lists, key, [value]);
      }

      static void AddRange<TKey, TValue>(Dictionary<TKey, List<TValue>> lists, TKey key, IEnumerable<TValue> values)
         where TKey : notnull
      {
         if (!lists.TryGetValue(key, out var list))
            lists[key] = list = [];
         list.AddRange(values);
      }
   }

   /// <summary>
   /// Returns the flows from the type parameters of a type to the type parameters of the generic base types and
   /// interfaces in source that it passes them to.
   /// </summary>
   /// <remarks>
   /// Code that calls a member of the base type or interface reaches the type's code when the type implements it, as
   /// a decorator registered as an open generic type does.
   /// </remarks>
   private static IEnumerable<(string Target, string Through)> InheritedTypeParameterFlows(INamedTypeSymbol type)
   {
      var inherited = new List<INamedTypeSymbol>(type.AllInterfaces);
      for (var current = type.BaseType; current is not null; current = current.BaseType)
         inherited.Add(current);

      foreach (var supertype in inherited)
      {
         var definition = supertype.OriginalDefinition;
         if (definition.DeclaringSyntaxReferences.IsEmpty)
            continue;

         for (var i = 0; i < definition.TypeParameters.Length; i++)
         {
            if (TypeParameterKey(definition.TypeParameters[i]) is not { } target)
               continue;

            foreach (var through in PrintablesIn(supertype.TypeArguments[i]).OfType<ITypeParameterSymbol>().Select(TypeParameterKey).OfType<string>())
               yield return (target, through);
         }
      }
   }

   private static string? TypeParameterKey(ITypeParameterSymbol parameter) =>
      parameter.DeclaringType is { } type && SymbolKey(type) is { } key ? $"{key}`{parameter.Ordinal}" : null;

   /// <summary>
   /// Returns the sites in the syntax tree that start a record's generated printing, each with the span of the code that
   /// holds it.
   /// </summary>
   /// <remarks>
   /// Code formats a value where it calls ToString on it, interpolates it, or converts it to a type that does not
   /// mention the value's type, such as object, dynamic, an interface, a base record or a covariant list of object.
   /// The code that receives a converted value can format it. A string concatenation converts its operands to object.
   /// A delegate converts in the other direction too: its parameters hand values to the parameters of the method or
   /// delegate behind it. A type argument of a generic method counts, and so do a pattern or a foreach that converts to
   /// such a type and an argument of a dynamic call. A value counts for each record and type parameter that its type
   /// mentions at any depth.
   /// </remarks>
   private static IEnumerable<(PrintSite Site, TextSpan Span)> FindPrintSites(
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
               {
                  foreach (var site in GetPrintSites(descendant, cancellationToken))
                     yield return (site, descendant.Syntax.Span);
               }
            }

            // The operation of a type covers only its primary constructor, so its members need their own visit.
            if (node is not (CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or BaseTypeDeclarationSyntax))
               continue;
         }

         foreach (var child in node.ChildNodes())
            pending.Push(child);
      }
   }

   private static IEnumerable<PrintSite> GetPrintSites(IOperation operation, CancellationToken cancellationToken)
   {
      switch (operation)
      {
         case IInterpolationOperation interpolation:
            return Formats(interpolation.Expression.Type, target: null);
         case IConversionOperation { Conversion: { IsIdentity: false, IsUserDefined: false }, Type: { } target } conversion:
            return target.TypeKind is TypeKind.Delegate or TypeKind.Interface
               ? [
                  .. Formats(conversion.Operand.Type, target),
                  .. Formats(target, conversion.Operand.Type).Where(site => !SymbolEqualityComparer.Default.Equals(site.Target, target.OriginalDefinition)),
               ]
               : Formats(conversion.Operand.Type, target);
         case IInvocationOperation invocation:
            return [.. Calls(invocation.TargetMethod, invocation.Instance), .. ThroughGenericTypes(invocation.TargetMethod.ContainingType)];
         case IDelegateCreationOperation { Target: IMethodReferenceOperation reference, Type: INamedTypeSymbol { DelegateInvokeMethod: { } invoke } }:
            return MethodGroupFormats(reference, invoke);
         case IMethodReferenceOperation reference:
            return [.. Calls(reference.Method, reference.Instance), .. ThroughGenericTypes(reference.Method.ContainingType)];
         case IMemberReferenceOperation reference:
            return ThroughGenericTypes(reference.Member.ContainingType);
         case IObjectCreationOperation { Type: INamedTypeSymbol created }:
            return ThroughGenericTypes(created);
         case IForEachLoopOperation { Syntax: ForEachStatementSyntax loop, SemanticModel: { } model }
            when model.GetForEachStatementInfo(loop) is { ElementConversion: { IsIdentity: false, IsUserDefined: false }, ElementType: { } element }:
            return Formats(element, model.GetTypeInfo(loop.Type, cancellationToken).Type);
         case IPatternOperation pattern:
            return Formats(pattern.InputType, pattern.NarrowedType);
         case IDynamicInvocationOperation or IDynamicObjectCreationOperation or IDynamicIndexerAccessOperation:
            return operation.ChildOperations.SelectMany(argument => Formats(argument.Type, target: null));
         default:
            return [];
      }
   }

   /// <summary>
   /// Returns the sites of the records and type parameters that the source type mentions and the target type does not.
   /// </summary>
   private static IEnumerable<PrintSite> Formats(ITypeSymbol? source, ITypeSymbol? target)
   {
      var kept = PrintablesIn(target).ToHashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
      return PrintablesIn(source)
         .Where(printable => !kept.Contains(printable))
         .Select(printable => new PrintSite(PrintEntry.Format, printable, Through: null));
   }

   private static List<PrintSite> Calls(IMethodSymbol method, IOperation? instance)
   {
      var sites = method.TypeArguments.SelectMany(argument => Formats(argument, target: null)).ToList();
      if (instance is null)
         return sites;

      var isBase = instance.Syntax is BaseExpressionSyntax;
      if (method is { Name: WellKnownMemberNames.ObjectToString, IsStatic: false, Parameters.IsEmpty: true })
      {
         if (!isBase)
            sites.AddRange(Formats(instance.Type, target: null));
         // A base record's generated ToString prints this through the virtual PrintMembers.
         else if (method.IsImplicitlyDeclared)
            sites.AddRange(Prints(instance.Type));
      }
      else if (IsPrintMembers(method) && method.ContainingType is { IsRecord: true })
      {
         sites.AddRange(Prints(instance.Type));
      }

      return sites;

      static IEnumerable<PrintSite> Prints(ITypeSymbol? type) =>
         PrintablesIn(type).OfType<INamedTypeSymbol>().Where(record => record.IsRecord).Select(record => new PrintSite(PrintEntry.PrintMembers, record, Through: null));
   }

   /// <summary>
   /// Returns the sites where a method group hands a value to a parameter, or returns one, of a type that does not
   /// mention the value's type.
   /// </summary>
   private static IEnumerable<PrintSite> MethodGroupFormats(IMethodReferenceOperation reference, IMethodSymbol invoke)
   {
      var method = reference.Method;
      var offset = 0;
      if (method.IsExtensionMethod && reference.Instance is { } receiver)
      {
         var receiverType = method.ReducedFrom is null ? method.Parameters.FirstOrDefault()?.Type : method.ReceiverType;
         foreach (var site in Formats(receiver.Type, receiverType))
            yield return site;

         offset = method.ReducedFrom is null ? 1 : 0;
      }
      else if (reference.Instance is { } blockReceiver && method.ContainingType is { IsExtension: true, ExtensionParameter: { } extensionReceiver })
      {
         foreach (var site in Formats(blockReceiver.Type, extensionReceiver.Type))
            yield return site;
      }

      for (var i = 0; i < invoke.Parameters.Length && i + offset < method.Parameters.Length; i++)
      {
         foreach (var site in Formats(invoke.Parameters[i].Type, method.Parameters[i + offset].Type))
            yield return site;
      }

      foreach (var site in Formats(method.ReturnType, invoke.ReturnType))
         yield return site;
   }

   /// <summary>
   /// Returns the sites where the type, or a type that contains it, is a constructed generic type in source, one for each
   /// record and type parameter that a type argument mentions.
   /// </summary>
   private static IEnumerable<PrintSite> ThroughGenericTypes(INamedTypeSymbol? type)
   {
      for (var current = type; current is not null; current = current.ContainingType)
      {
         var definition = current.OriginalDefinition;
         if (definition.DeclaringSyntaxReferences.IsEmpty)
            continue;

         for (var i = 0; i < definition.TypeParameters.Length; i++)
         {
            var parameter = definition.TypeParameters[i];
            foreach (var printable in PrintablesIn(current.TypeArguments[i]).Where(printable => !SymbolEqualityComparer.Default.Equals(printable, parameter)))
               yield return new PrintSite(PrintEntry.Format, printable, parameter);
         }
      }
   }

   /// <summary>
   /// Returns the definitions of the records and the interfaces in source, and the type parameters of generic types,
   /// that the type mentions at any depth, in type arguments, array elements and the properties of an anonymous type included.
   /// </summary>
   private static IEnumerable<ITypeSymbol> PrintablesIn(ITypeSymbol? type)
   {
      switch (type)
      {
         case ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Type } parameter:
            yield return parameter;
            break;
         case INamedTypeSymbol named:
            if (named.IsRecord || named is { TypeKind: TypeKind.Interface, DeclaringSyntaxReferences.IsEmpty: false })
               yield return named.OriginalDefinition;

            for (INamedTypeSymbol? current = named; current is not null; current = current.ContainingType)
            {
               foreach (var printable in current.TypeArguments.SelectMany(PrintablesIn))
                  yield return printable;
            }

            if (named.IsAnonymousType)
            {
               foreach (var printable in named.GetMembers().OfType<IPropertySymbol>().SelectMany(property => PrintablesIn(property.Type)))
                  yield return printable;
            }

            break;
         case IArrayTypeSymbol array:
            foreach (var printable in PrintablesIn(array.ElementType))
               yield return printable;
            break;
         case IPointerTypeSymbol pointer:
            foreach (var printable in PrintablesIn(pointer.PointedAtType))
               yield return printable;
            break;
      }
   }
}
