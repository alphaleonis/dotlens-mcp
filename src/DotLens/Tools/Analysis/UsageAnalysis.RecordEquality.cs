using Microsoft.CodeAnalysis.Operations;

namespace DotLens.Tools.Analysis;

internal sealed partial class UsageAnalysis
{
   private readonly Dictionary<INamedTypeSymbol, IReadOnlyList<ISymbol>> _readByEquality = new(SymbolEqualityComparer.Default);

   /// <summary>
   /// Returns the symbols whose code compares or hashes a record or struct whose generated equality reads the symbol, with
   /// null for code that belongs to no symbol.
   /// </summary>
   /// <remarks>
   /// A record's generated Equals and GetHashCode read the members that <see cref="EquatedMembersOf"/> returns, and then
   /// call the base record's. A record with a hand-written Equals and GetHashCode ends that chain. A struct of
   /// <see cref="IsComparedByFields"/> reads the same members. Code runs the equality
   /// at the sites that <see cref="GetEqualitySites"/> and <see cref="GetEscapes"/> find, and a site counts for the records
   /// that <see cref="StartingTypes"/> names. A member whose type mentions a record compares that record whenever the
   /// record that declares the member is compared.
   /// </remarks>
   private async Task<IReadOnlyList<ISymbol?>> GetEqualityReferrersAsync(ISymbol symbol, CancellationToken cancellationToken)
   {
      if (symbol.ContainingType is not { } declaring
         || !(declaring.IsRecord || IsComparedByFields(declaring))
         || !EquatedMembersOf(declaring).Any(equated => IsSameDefinition(equated.Member, symbol)))
      {
         return [];
      }

      var index = await GetRecordSiteIndexAsync(cancellationToken);
      var referrers = new List<ISymbol?>();
      var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { symbol };
      var pending = new Queue<ISymbol>([symbol]);
      while (pending.TryDequeue(out var equated))
      {
         if (equated.ContainingType is not { } record)
            continue;

         foreach (var runtime in await GetSelfAndDerivedRecordsAsync(record.OriginalDefinition, cancellationToken))
         {
            if (!GetReadByEquality(runtime).Any(read => IsSameDefinition(read, equated)))
               continue;

            foreach (var key in StartingTypes(runtime).Select(SymbolKey).OfType<string>())
            {
               if (index.Sites.TryGetValue((RecordEntry.Equality, key), out var sites))
                  referrers.AddRange(sites);

               if (index.Holders.TryGetValue((RecordEntry.Equality, key), out var holders))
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
   /// Returns the members that the equality of a value of the record or struct reads: the equated members of each record
   /// whose generated Equals or GetHashCode runs, up to the first record that has neither, or those of the struct.
   /// </summary>
   private IReadOnlyList<ISymbol> GetReadByEquality(INamedTypeSymbol record)
   {
      if (_readByEquality.TryGetValue(record, out var known))
         return known;

      var read = new List<ISymbol>();
      if (IsComparedByFields(record))
         read.AddRange(EquatedMembersOf(record).Select(equated => equated.Member.OriginalDefinition));

      for (INamedTypeSymbol? current = record; current is { IsRecord: true } && HasGeneratedEquality(current); current = current.BaseType)
         read.AddRange(EquatedMembersOf(current).Select(equated => equated.Member.OriginalDefinition));

      _readByEquality[record] = read;
      return read;
   }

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
   /// Returns whether the type is a struct in source, not a record, that inherits Equals from ValueType, which compares
   /// and hashes every instance field and so runs the equality of each field's value.
   /// </summary>
   private static bool IsComparedByFields(INamedTypeSymbol type) =>
      type is { TypeKind: TypeKind.Struct, IsRecord: false, DeclaringSyntaxReferences.IsEmpty: false }
      && !type.GetMembers(WellKnownMemberNames.ObjectEquals).OfType<IMethodSymbol>()
         .Any(method => method is { IsOverride: true, Parameters: [{ Type.SpecialType: SpecialType.System_Object }] });

   /// <summary>
   /// Returns the members whose values a record's or struct's equality compares and hashes, each with the type of its value:
   /// every instance field that the record declares, with the property or event that a backing field belongs to in place of
   /// the field.
   /// </summary>
   private static IEnumerable<(ISymbol Member, ITypeSymbol Type)> EquatedMembersOf(INamedTypeSymbol record) =>
      record.GetMembers().SelectMany<ISymbol, (ISymbol, ITypeSymbol)>(member => member switch
      {
         IFieldSymbol { IsStatic: false, IsConst: false } field => [(field.AssociatedSymbol ?? field, field.Type)],
         // The members of a type do not include the backing field of a field-like event.
         IEventSymbol { IsStatic: false, IsAbstract: false, AddMethod.IsImplicitlyDeclared: true } fieldLike => [(fieldLike, fieldLike.Type)],
         _ => [],
      });

   /// <summary>
   /// Returns the sites of the operation that run a record's equality, apart from its escapes.
   /// </summary>
   /// <remarks>
   /// Code runs the equality of a value where it calls Equals or GetHashCode on it, compares it with == or !=, or compares a
   /// tuple that holds it. A conversion to an interface counts even when the interface mentions the value's type, as
   /// IEquatable does. Type arguments count as <see cref="TypeArgumentUses"/> says.
   /// </remarks>
   private static IEnumerable<RecordSite> GetEqualitySites(IOperation operation) =>
      operation switch
      {
         IConversionOperation { Conversion: { IsIdentity: false, IsUserDefined: false }, Type.TypeKind: TypeKind.Interface, Operand.Type: { } source } =>
            Starts(RecordEntry.Equality, TargetsIn(source).Where(target => SymbolEqualityComparer.Default.Equals(target, source.OriginalDefinition))),
         IInvocationOperation invocation => MemberUses(invocation.TargetMethod, invocation.Instance, invocation.TargetMethod.ContainingType),
         IMethodReferenceOperation reference => MemberUses(reference.Method, reference.Instance, reference.Method.ContainingType),
         IMemberReferenceOperation reference => MemberUses(reference.Member, instance: null, reference.Member.ContainingType),
         IObjectCreationOperation { Type: INamedTypeSymbol created } creation => MemberUses(creation.Constructor, instance: null, created),
         ICollectionExpressionOperation { Type: INamedTypeSymbol collection } expression => MemberUses(expression.ConstructMethod, instance: null, collection),
         IBinaryOperation { OperatorMethod: { } method } =>
         [
            .. method is { Name: WellKnownMemberNames.EqualityOperatorName or WellKnownMemberNames.InequalityOperatorName, ContainingType.IsRecord: true }
               ? Starts(RecordEntry.Equality, TargetsIn(method.ContainingType))
               : [],
            .. MemberUses(method, instance: null, method.ContainingType),
         ],
         ITupleBinaryOperation tuples =>
            Starts(RecordEntry.Equality, [.. TargetsIn(tuples.LeftOperand.Type), .. TargetsIn(tuples.RightOperand.Type)]),
         _ => [],
      };

   /// <summary>
   /// Returns the equality sites of a use of a member of the type: an Equals or GetHashCode call on the instance, the type
   /// arguments, see <see cref="TypeArgumentUses"/>, and the type arguments of a generic type in source.
   /// </summary>
   private static IEnumerable<RecordSite> MemberUses(ISymbol? member, IOperation? instance, INamedTypeSymbol? type)
   {
      IEnumerable<RecordSite> sites = [.. TypeArgumentUses(member, type), .. ThroughGenericTypes(type, RecordEntry.Equality)];
      return instance is not null && member is IMethodSymbol { IsStatic: false } method
         && (method is { Name: WellKnownMemberNames.ObjectEquals, Parameters.Length: 1 }
            or { Name: WellKnownMemberNames.ObjectGetHashCode, Parameters.IsEmpty: true })
         ? sites.Concat(Starts(RecordEntry.Equality, TargetsIn(instance.Type)))
         : sites;
   }

   /// <summary>
   /// Returns the equality sites of the type arguments of a use of a member: those of a generic method, and those of a
   /// generic type from outside the source that holds the member, unless <see cref="IsStorageOnly"/> holds for the member.
   /// </summary>
   /// <remarks>
   /// Code outside the source can compare and hash any value of a type argument. A field runs no code. A delegate runs the
   /// method that its creation hands it, so the scan sees that method at the creation.
   /// </remarks>
   private static IEnumerable<RecordSite> TypeArgumentUses(ISymbol? member, INamedTypeSymbol? type)
   {
      if (member is IFieldSymbol || (member is not null && IsStorageOnly(member)))
         return [];

      var arguments = new List<ITypeSymbol>(member is IMethodSymbol method ? method.TypeArguments : []);
      for (var current = type; current is not null; current = current.ContainingType)
      {
         if (current.OriginalDefinition is { DeclaringSyntaxReferences.IsEmpty: true, TypeKind: not TypeKind.Delegate })
            arguments.AddRange(current.TypeArguments);
      }

      return Starts(RecordEntry.Equality, arguments.SelectMany(TargetsIn));
   }

   /// <summary>
   /// Returns whether the member only stores, counts or enumerates the values of its type's type arguments: a constructor,
   /// Add, the indexer, Count or GetEnumerator of a List, a member of its enumerator, or the members that enumerate a sequence.
   /// </summary>
   private static bool IsStorageOnly(ISymbol member) =>
      member.ContainingType?.OriginalDefinition is { DeclaringSyntaxReferences.IsEmpty: true } owner
      && owner.ToDisplayString() switch
      {
         "System.Collections.Generic.List<T>" => member
            is IMethodSymbol { MethodKind: MethodKind.Constructor }
            or IMethodSymbol { Name: "Add" or "GetEnumerator" }
            or IPropertySymbol { IsIndexer: true }
            or IPropertySymbol { Name: "Count" },
         "System.Collections.Generic.List<T>.Enumerator" => true,
         "System.Collections.Generic.IEnumerable<T>" => member.Name == "GetEnumerator",
         "System.Collections.Generic.IEnumerator<T>" => member.Name == "Current",
         _ => false,
      };
}
