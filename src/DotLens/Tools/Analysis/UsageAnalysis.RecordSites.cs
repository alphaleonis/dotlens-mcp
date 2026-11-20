using Microsoft.CodeAnalysis.Operations;

namespace DotLens.Tools.Analysis;

internal sealed partial class UsageAnalysis
{
   private RecordSiteIndex? _recordSiteIndex;

   /// <summary>
   /// A way that code starts code that the compiler generates for a record.
   /// </summary>
   private enum RecordEntry
   {
      /// <summary>A call of the record's ToString, such as a format of a value of the record.</summary>
      Format,

      /// <summary>A call of the record's PrintMembers.</summary>
      PrintMembers,

      /// <summary>A call of the record's Equals or GetHashCode, such as an == on the record or a hash of a value of it.</summary>
      Equality,
   }

   /// <summary>
   /// A site that starts an entry on a value of the target: a record, an interface in source, or a type parameter of a
   /// generic type.
   /// </summary>
   /// <param name="Through">
   /// The type parameter of a generic type in source that the target is a type argument for, or null when the site starts
   /// the entry on the target itself. Such a site starts the entry only when the generic type's code starts it on its type
   /// parameter.
   /// </param>
   private readonly record struct RecordSite(RecordEntry Entry, ITypeSymbol Target, ITypeParameterSymbol? Through = null);

   /// <summary>
   /// The referrers of the sites that start an entry, keyed by the entry and <see cref="SymbolKey"/> of the record or
   /// interface, and the members that an entry reads whose types mention a record or interface, keyed the same way.
   /// </summary>
   private sealed record RecordSiteIndex(
      Dictionary<(RecordEntry Entry, string Target), List<ISymbol?>> Sites,
      Dictionary<(RecordEntry Entry, string Target), List<ISymbol>> Holders);

   /// <summary>
   /// Returns the sites of the solution that start an entry on a record, found in one scan of its code.
   /// </summary>
   /// <remarks>
   /// A generic type in source starts an entry on its type parameter when its code starts the entry on a value of the type
   /// parameter, or hands the type parameter on to a generic type that starts it. A record that is a type argument for such
   /// a type parameter starts the entry where code uses the constructed type.
   /// </remarks>
   private async Task<RecordSiteIndex> GetRecordSiteIndexAsync(CancellationToken cancellationToken)
   {
      if (_recordSiteIndex is { } known)
         return known;

      var index = new RecordSiteIndex([], []);
      var startedTypeParameters = new HashSet<(RecordEntry Entry, string TypeParameter)>();
      var typeParameterFlows = new HashSet<(RecordEntry Entry, string Target, string Through)>();
      var recordFlows = new List<(RecordEntry Entry, string Record, string Through, List<ISymbol?> Referrers)>();
      foreach (var project in _solution.Projects)
      {
         if (!project.SupportsCompilation || await project.GetCompilationAsync(cancellationToken) is not { } compilation)
            continue;

         var types = compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type, cancellationToken).OfType<INamedTypeSymbol>().ToList();
         foreach (var (target, through) in types.SelectMany(InheritedTypeParameterFlows))
         {
            typeParameterFlows.Add((RecordEntry.Format, target, through));
            typeParameterFlows.Add((RecordEntry.Equality, target, through));
         }

         foreach (var record in types.Where(type => type.IsRecord))
         {
            foreach (var member in record.GetMembers().Where(IsPrintedMember))
               AddHolder(RecordEntry.Format, member, member is IFieldSymbol field ? field.Type : ((IPropertySymbol)member).Type);

            // A constructed base record prints and compares its members as the types that its type arguments make them.
            for (INamedTypeSymbol? current = record.BaseType; current is { IsRecord: true }; current = current.BaseType)
            {
               if (SymbolEqualityComparer.Default.Equals(current, current.OriginalDefinition))
                  continue;

               foreach (var member in current.GetMembers().Where(IsPrintedMember))
                  AddHolder(RecordEntry.Format, member.OriginalDefinition, member is IFieldSymbol field ? field.Type : ((IPropertySymbol)member).Type);

               foreach (var (member, type) in EquatedMembersOf(current))
                  AddHolder(RecordEntry.Equality, member.OriginalDefinition, type);
            }
         }

         foreach (var compared in types.Where(type => type.IsRecord || IsComparedByFields(type)))
         {
            foreach (var (member, type) in EquatedMembersOf(compared))
               AddHolder(RecordEntry.Equality, member, type);
         }

         IEnumerable<Document> documents = [.. project.Documents, .. await project.GetSourceGeneratedDocumentsAsync(cancellationToken)];
         foreach (var document in documents)
         {
            if (await document.GetSemanticModelAsync(cancellationToken) is not { } model)
               continue;

            var root = await model.SyntaxTree.GetRootAsync(cancellationToken);
            var referrersAt = new Dictionary<TextSpan, List<ISymbol?>>();
            foreach (var (site, span) in FindRecordSites(model, root, cancellationToken))
            {
               var through = site.Through is { } parameter ? TypeParameterKey(parameter) : null;
               switch (site.Target)
               {
                  case ITypeParameterSymbol target when TypeParameterKey(target) is { } targetKey:
                     if (site.Through is null)
                        startedTypeParameters.Add((site.Entry, targetKey));
                     else if (through is not null)
                        typeParameterFlows.Add((site.Entry, targetKey, through));
                     break;
                  case INamedTypeSymbol record when SymbolKey(record) is { } recordKey:
                     if (!referrersAt.TryGetValue(span, out var referrers))
                        referrersAt[span] = referrers = GetReferrersAt(model, root, span, cancellationToken);

                     if (site.Through is null)
                        AddRange(index.Sites, (site.Entry, recordKey), referrers);
                     else if (through is not null)
                        recordFlows.Add((site.Entry, recordKey, through, referrers));
                     break;
               }
            }
         }
      }

      bool added;
      do
      {
         added = false;
         foreach (var (entry, target, through) in typeParameterFlows)
            added |= startedTypeParameters.Contains((entry, through)) && startedTypeParameters.Add((entry, target));
      }
      while (added);

      foreach (var (entry, record, _, referrers) in recordFlows.Where(flow => startedTypeParameters.Contains((flow.Entry, flow.Through))))
         AddRange(index.Sites, (entry, record), referrers);

      _recordSiteIndex = index;
      return index;

      void AddHolder(RecordEntry entry, ISymbol member, ITypeSymbol type)
      {
         foreach (var held in TargetsIn(type).OfType<INamedTypeSymbol>())
         {
            if (SymbolKey(held) is { } key)
               AddRange(index.Holders, (entry, key), [member]);
         }
      }

      static void AddRange<TValue>(Dictionary<(RecordEntry, string), List<TValue>> lists, (RecordEntry, string) key, IEnumerable<TValue> values)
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

            foreach (var through in TargetsIn(supertype.TypeArguments[i]).OfType<ITypeParameterSymbol>().Select(TypeParameterKey).OfType<string>())
               yield return (target, through);
         }
      }
   }

   private static string? TypeParameterKey(ITypeParameterSymbol parameter) =>
      parameter.DeclaringType is { } type && SymbolKey(type) is { } key ? $"{key}`{parameter.Ordinal}" : null;

   /// <summary>
   /// Returns the sites in the syntax tree that start an entry on a record, each with the span of the code that holds it.
   /// </summary>
   /// <remarks>
   /// The value of an escape, see <see cref="GetEscapes"/>, can reach code that formats it or compares it, so an escape
   /// starts both entries.
   /// </remarks>
   private static IEnumerable<(RecordSite Site, TextSpan Span)> FindRecordSites(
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
                  var escapes = GetEscapes(descendant, cancellationToken).ToList();
                  IEnumerable<RecordSite> sites =
                  [
                     .. Starts(RecordEntry.Format, escapes),
                     .. Starts(RecordEntry.Equality, escapes),
                     .. GetPrintSites(descendant),
                     .. GetEqualitySites(descendant),
                  ];
                  foreach (var site in sites)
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

   /// <summary>
   /// Returns the records, interfaces in source and type parameters whose values the operation hands on as a type that does
   /// not mention them.
   /// </summary>
   /// <remarks>
   /// Such a type is object, dynamic, an interface, a base record or a covariant list of object, and the code that receives
   /// the value as that type can do anything with it. A string concatenation converts its operands to object. A delegate
   /// converts in the other direction too: its parameters hand values to the parameters of the method or delegate behind
   /// it. A pattern or a foreach that converts to such a type counts, and so does an argument of a dynamic call. A value
   /// counts for each record and type parameter that its type mentions at any depth.
   /// </remarks>
   private static IEnumerable<ITypeSymbol> GetEscapes(IOperation operation, CancellationToken cancellationToken)
   {
      switch (operation)
      {
         case IConversionOperation { Conversion: { IsIdentity: false, IsUserDefined: false }, Type: { } target } conversion:
            return target.TypeKind is TypeKind.Delegate or TypeKind.Interface
               ? [
                  .. Escaped(conversion.Operand.Type, target),
                  .. Escaped(target, conversion.Operand.Type).Where(escaped => !SymbolEqualityComparer.Default.Equals(escaped, target.OriginalDefinition)),
               ]
               : Escaped(conversion.Operand.Type, target);
         case IDelegateCreationOperation { Target: IMethodReferenceOperation reference, Type: INamedTypeSymbol { DelegateInvokeMethod: { } invoke } }:
            return MethodGroupEscapes(reference, invoke);
         case IForEachLoopOperation { Syntax: ForEachStatementSyntax loop, SemanticModel: { } model }
            when model.GetForEachStatementInfo(loop) is { ElementConversion: { IsIdentity: false, IsUserDefined: false }, ElementType: { } element }:
            return Escaped(element, model.GetTypeInfo(loop.Type, cancellationToken).Type);
         case IPatternOperation pattern:
            return Escaped(pattern.InputType, pattern.NarrowedType);
         case IDynamicInvocationOperation or IDynamicObjectCreationOperation or IDynamicIndexerAccessOperation:
            return operation.ChildOperations.SelectMany(argument => TargetsIn(argument.Type));
         default:
            return [];
      }
   }

   /// <summary>
   /// Returns the records, interfaces in source and type parameters that the source type mentions and the target type does not.
   /// </summary>
   private static IEnumerable<ITypeSymbol> Escaped(ITypeSymbol? source, ITypeSymbol? target)
   {
      var kept = TargetsIn(target).ToHashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
      return TargetsIn(source).Where(escaped => !kept.Contains(escaped));
   }

   /// <summary>
   /// Returns what a method group hands to a parameter, or returns, as a type that does not mention it.
   /// </summary>
   private static IEnumerable<ITypeSymbol> MethodGroupEscapes(IMethodReferenceOperation reference, IMethodSymbol invoke)
   {
      var method = reference.Method;
      var offset = 0;
      if (method.IsExtensionMethod && reference.Instance is { } receiver)
      {
         var receiverType = method.ReducedFrom is null ? method.Parameters.FirstOrDefault()?.Type : method.ReceiverType;
         foreach (var escaped in Escaped(receiver.Type, receiverType))
            yield return escaped;

         offset = method.ReducedFrom is null ? 1 : 0;
      }
      else if (reference.Instance is { } blockReceiver && method.ContainingType is { IsExtension: true, ExtensionParameter: { } extensionReceiver })
      {
         foreach (var escaped in Escaped(blockReceiver.Type, extensionReceiver.Type))
            yield return escaped;
      }

      for (var i = 0; i < invoke.Parameters.Length && i + offset < method.Parameters.Length; i++)
      {
         foreach (var escaped in Escaped(invoke.Parameters[i].Type, method.Parameters[i + offset].Type))
            yield return escaped;
      }

      foreach (var escaped in Escaped(method.ReturnType, invoke.ReturnType))
         yield return escaped;
   }

   private static IEnumerable<RecordSite> Starts(RecordEntry entry, IEnumerable<ITypeSymbol> targets) =>
      targets.Select(target => new RecordSite(entry, target));

   /// <summary>
   /// Returns the sites where the type, or a type that contains it, is a constructed generic type in source, one for each
   /// record and type parameter that a type argument mentions.
   /// </summary>
   private static IEnumerable<RecordSite> ThroughGenericTypes(INamedTypeSymbol? type, RecordEntry entry)
   {
      for (var current = type; current is not null; current = current.ContainingType)
      {
         var definition = current.OriginalDefinition;
         if (definition.DeclaringSyntaxReferences.IsEmpty)
            continue;

         for (var i = 0; i < definition.TypeParameters.Length; i++)
         {
            var parameter = definition.TypeParameters[i];
            foreach (var target in TargetsIn(current.TypeArguments[i]).Where(target => !SymbolEqualityComparer.Default.Equals(target, parameter)))
               yield return new RecordSite(entry, target, parameter);
         }
      }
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
   /// Returns the types whose sites start an entry on a value of the record or struct: the type, the records it derives
   /// from and the interfaces it implements.
   /// </summary>
   /// <remarks>
   /// A site on a base record or on an interface in source counts for the record, because reflection or a deserializer can
   /// create the record without a conversion in source.
   /// </remarks>
   private static IEnumerable<INamedTypeSymbol> StartingTypes(INamedTypeSymbol record) =>
      (record.IsRecord ? BaseRecords(record) : [record.OriginalDefinition]).Concat(record.AllInterfaces.Select(implemented => implemented.OriginalDefinition));

   /// <summary>
   /// Returns the definitions of the records, the interfaces in source and the structs of <see cref="IsComparedByFields"/>,
   /// and the type parameters of generic types, that the type mentions at any depth, in type arguments, array elements and
   /// the properties of an anonymous type included.
   /// </summary>
   private static IEnumerable<ITypeSymbol> TargetsIn(ITypeSymbol? type)
   {
      switch (type)
      {
         case ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Type } parameter:
            yield return parameter;
            break;
         case INamedTypeSymbol named:
            if (named.IsRecord || named is { TypeKind: TypeKind.Interface, DeclaringSyntaxReferences.IsEmpty: false } || IsComparedByFields(named))
               yield return named.OriginalDefinition;

            for (INamedTypeSymbol? current = named; current is not null; current = current.ContainingType)
            {
               foreach (var target in current.TypeArguments.SelectMany(TargetsIn))
                  yield return target;
            }

            if (named.IsAnonymousType)
            {
               foreach (var target in named.GetMembers().OfType<IPropertySymbol>().SelectMany(property => TargetsIn(property.Type)))
                  yield return target;
            }

            break;
         case IArrayTypeSymbol array:
            foreach (var target in TargetsIn(array.ElementType))
               yield return target;
            break;
         case IPointerTypeSymbol pointer:
            foreach (var target in TargetsIn(pointer.PointedAtType))
               yield return target;
            break;
      }
   }
}
