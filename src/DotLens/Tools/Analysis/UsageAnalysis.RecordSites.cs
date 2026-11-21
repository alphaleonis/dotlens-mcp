using Microsoft.CodeAnalysis.Operations;

namespace DotLens.Tools.Analysis;

internal sealed partial class UsageAnalysis
{
   private SiteIndex? _siteIndex;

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
   /// The sites of the solution that the analysis finds in one scan of its code.
   /// </summary>
   /// <param name="Sites">
   /// The referrers of the sites that start an entry, keyed by the entry and <see cref="SymbolKey"/> of the record or
   /// interface.
   /// </param>
   /// <param name="Holders">
   /// The members that an entry reads whose types mention a record or interface, keyed the same way.
   /// </param>
   /// <param name="Formats">
   /// The referrers of the sites that format a value, keyed by each key that <see cref="FormatKeys"/> finds in the
   /// value's type. The index keeps the keys of <see cref="GetFormatterKeysAsync"/>.
   /// </param>
   /// <param name="ToStringCalls">
   /// The referrers of the sites that call object.ToString on a value of a type of
   /// <see cref="RunsToStringOfSourceType"/>, see <see cref="GetToStringReceiverTypes"/>, keyed as
   /// <paramref name="Formats"/> is. <paramref name="Formats"/> holds the calls on values of other types.
   /// </param>
   /// <param name="Equalities">
   /// The referrers of the sites that can run Equals or GetHashCode on a value, keyed by each key that
   /// <see cref="HeldValueKeys"/> finds in the value's type with the reach of <see cref="GetComparedTypes"/>. The index
   /// keeps the keys of <see cref="GetEquatedKeysAsync"/>, and resolves type parameter keys by the keys that
   /// <see cref="ValueReach.OutsideCode"/> finds in the type arguments that code supplies.
   /// </param>
   /// <param name="EqualityHolders">
   /// The members that the equality of a record or struct reads, keyed by each key that <see cref="HeldValueKeys"/> finds
   /// in the member's type with <see cref="ValueReach.EqualsCall"/>, as <paramref name="Equalities"/> is.
   /// </param>
   /// <param name="DynamicUses">
   /// The sites that use a member on a dynamic value, keyed by the kind of use and the name it matches, see
   /// <see cref="GetDynamicUses"/>.
   /// </param>
   private sealed record SiteIndex(
      Dictionary<(RecordEntry Entry, string Target), List<ISymbol?>> Sites,
      Dictionary<(RecordEntry Entry, string Target), List<ISymbol>> Holders,
      Dictionary<string, List<ISymbol?>> Formats,
      Dictionary<string, List<ISymbol?>> ToStringCalls,
      Dictionary<string, List<ISymbol?>> Equalities,
      Dictionary<string, List<ISymbol>> EqualityHolders,
      Dictionary<(DynamicUseKind Kind, string Name), List<DynamicSite>> DynamicUses);

   /// <summary>
   /// Returns the sites of the solution, found in one scan of its code.
   /// </summary>
   /// <remarks>
   /// A generic type in source starts an entry on its type parameter when its code starts the entry on a value of the type
   /// parameter, or hands the type parameter on to a generic type that starts it. A record that is a type argument for such
   /// a type parameter starts the entry where code uses the constructed type.
   /// </remarks>
   private async Task<SiteIndex> GetSiteIndexAsync(CancellationToken cancellationToken)
   {
      if (_siteIndex is { } known)
         return known;

      var index = new SiteIndex([], [], [], [], [], [], []);
      await FillDerivedRecordsAsync(cancellationToken);
      var formatted = await GetFormatterKeysAsync(cancellationToken);
      var equated = await GetEquatedKeysAsync(cancellationToken);
      var supplied = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
      var suppliedToEqualities = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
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

         foreach (var (parameter, argument) in types.SelectMany(GetInheritedTypeArgumentSupplies))
            Supply(parameter, argument);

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
               {
                  AddHolder(RecordEntry.Equality, member.OriginalDefinition, type);
                  AddEqualityHolder(member.OriginalDefinition, type);
               }
            }
         }

         foreach (var compared in types.Where(type => type.IsRecord || IsComparedByFields(type)))
         {
            foreach (var (member, type) in EquatedMembersOf(compared))
            {
               AddHolder(RecordEntry.Equality, member, type);
               AddEqualityHolder(member, type);
            }
         }

         IEnumerable<Document> documents = [.. project.Documents, .. await project.GetSourceGeneratedDocumentsAsync(cancellationToken)];
         foreach (var document in documents)
         {
            if (await document.GetSemanticModelAsync(cancellationToken) is not { } model)
               continue;

            var root = await model.SyntaxTree.GetRootAsync(cancellationToken);
            var referrersAt = new Dictionary<TextSpan, List<ISymbol?>>();
            foreach (var operation in FindOperations(model, root, cancellationToken))
            {
               var span = operation.Syntax.Span;
               foreach (var site in GetRecordSites(operation, cancellationToken))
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
                        if (site.Through is null)
                           AddRange(index.Sites, (site.Entry, recordKey), ReferrersAt(span));
                        else if (through is not null)
                           recordFlows.Add((site.Entry, recordKey, through, ReferrersAt(span)));
                        break;
                  }
               }

               foreach (var key in GetFormattedTypes(operation).SelectMany(FormatKeys).Where(IsIndexedFormat).Distinct())
                  AddRange(index.Formats, key, ReferrersAt(span));

               foreach (var called in GetToStringReceiverTypes(operation).SelectMany(GetToStringCallTypes))
               {
                  var calls = RunsToStringOfSourceType(called) ? index.ToStringCalls : index.Formats;
                  foreach (var key in FormatKeys(called).Where(IsIndexedFormat).Distinct())
                     AddRange(calls, key, ReferrersAt(span));
               }

               foreach (var key in GetComparedTypes(operation).SelectMany(compared => HeldValueKeys(compared.Type, compared.Reach)).Where(IsIndexedEquality).Distinct())
                  AddRange(index.Equalities, key, ReferrersAt(span));

               foreach (var (parameter, argument) in GetTypeArgumentSupplies(operation))
                  Supply(parameter, argument);

               foreach (var use in GetDynamicUses(operation))
               {
                  var site = new DynamicSite(use.Arguments, use.TypeArguments, ReferrersAt(span));
                  AddRange(index.DynamicUses, (use.Kind, use.Name), [site]);
               }
            }

            List<ISymbol?> ReferrersAt(TextSpan span)
            {
               if (!referrersAt.TryGetValue(span, out var referrers))
                  referrersAt[span] = referrers = GetReferrersAt(model, root, span, cancellationToken);
               return referrers;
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

      ResolveTypeParameterKeys(index.Formats, supplied, formatted);
      ResolveTypeParameterKeys(index.ToStringCalls, supplied, formatted);
      ResolveTypeParameterKeys(index.Equalities, suppliedToEqualities, equated);
      ResolveTypeParameterKeys(index.EqualityHolders, suppliedToEqualities, equated);

      _siteIndex = index;
      return index;

      bool IsIndexedFormat(string key) =>
         formatted.Contains(key) || key.StartsWith(TypeParameterKeyPrefix, StringComparison.Ordinal);

      bool IsIndexedEquality(string key) =>
         equated.Contains(key) || key.StartsWith(TypeParameterKeyPrefix, StringComparison.Ordinal);

      void Supply(ITypeParameterSymbol parameter, ITypeSymbol argument)
      {
         if (FormatTypeParameterKey(parameter) is not { } parameterKey)
            return;

         AddKeys(supplied, parameterKey, FormatKeys(argument));
         AddKeys(suppliedToEqualities, parameterKey, HeldValueKeys(argument, ValueReach.OutsideCode));
      }

      static void AddKeys(Dictionary<string, HashSet<string>> keysByParameter, string parameterKey, IEnumerable<string> keys)
      {
         if (!keysByParameter.TryGetValue(parameterKey, out var known))
            keysByParameter[parameterKey] = known = new HashSet<string>(StringComparer.Ordinal);
         known.UnionWith(keys);
      }

      void AddEqualityHolder(ISymbol member, ITypeSymbol type)
      {
         foreach (var key in HeldValueKeys(type, ValueReach.EqualsCall).Where(IsIndexedEquality).Distinct())
            AddRange(index.EqualityHolders, key, [member]);
      }

      void AddHolder(RecordEntry entry, ISymbol member, ITypeSymbol type)
      {
         foreach (var held in TargetsIn(type).OfType<INamedTypeSymbol>())
         {
            if (SymbolKey(held) is { } key)
               AddRange(index.Holders, (entry, key), [member]);
         }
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

            foreach (var through in TargetsIn(supertype.TypeArguments[i]).OfType<ITypeParameterSymbol>().Select(TypeParameterKey).OfType<string>())
               yield return (target, through);
         }
      }
   }

   private static string? TypeParameterKey(ITypeParameterSymbol parameter) =>
      parameter.DeclaringType is { } type && SymbolKey(type) is { } key ? $"{key}`{parameter.Ordinal}" : null;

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
   /// Returns the sites of the operation that start an entry on a record.
   /// </summary>
   /// <remarks>
   /// The value of an escape, see <see cref="GetEscapes"/>, can reach code that formats it or compares it, so an escape
   /// starts both entries.
   /// </remarks>
   private static IEnumerable<RecordSite> GetRecordSites(IOperation operation, CancellationToken cancellationToken)
   {
      var escapes = GetEscapes(operation, cancellationToken).ToList();
      return
      [
         .. Starts(RecordEntry.Format, escapes),
         .. Starts(RecordEntry.Equality, escapes),
         .. GetPrintSites(operation),
         .. GetEqualitySites(operation),
      ];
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
