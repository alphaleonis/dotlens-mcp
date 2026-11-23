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
   /// <para>
   /// Reflection or a deserializer can create the record without a conversion in source, so a site also counts where
   /// it compares a value whose static type can hold the record or a library holder of it, as the formats of a
   /// hand-written ToString count, see <see cref="GetTypeKeysWithLibraryHolders"/>. Those sites are the ones of
   /// <see cref="GetComparedTypes"/>. A member whose type can hold the record compares it in the same way, as
   /// RuntimeEqualityTests pins, see <see cref="SiteIndex.EqualityHolders"/>.
   /// </para>
   /// </remarks>
   internal async Task<IReadOnlyList<ISymbol?>> GetEqualityReferrersAsync(ISymbol symbol, CancellationToken cancellationToken)
   {
      if (symbol.ContainingType is not { } declaring
         || !(declaring.IsRecord || IsComparedByFields(declaring))
         || !EquatedMembersOf(declaring).Any(equated => IsSameDefinition(equated.Member, symbol)))
      {
         return [];
      }

      var index = await GetSiteIndexAsync(cancellationToken);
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

            foreach (var key in GetTypeKeysWithLibraryHolders(runtime))
            {
               if (index.Equalities.TryGetValue(key, out var sites))
                  referrers.AddRange(sites);

               if (index.EqualityHolders.TryGetValue(key, out var holders))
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
   /// Returns whether the type is a struct in source, not a record or ref struct, that inherits Equals from ValueType,
   /// which compares and hashes every instance field and so runs the equality of each field's value.
   /// </summary>
   /// <remarks>
   /// ValueType.Equals and GetHashCode run on a boxed value, and a ref struct cannot be boxed, so they never run on one.
   /// </remarks>
   private static bool IsComparedByFields(INamedTypeSymbol type) =>
      type is { TypeKind: TypeKind.Struct, IsRecord: false, IsRefLikeType: false, DeclaringSyntaxReferences.IsEmpty: false } && !OverridesObjectEquals(type);

   private static bool OverridesObjectEquals(INamedTypeSymbol type) =>
      type.GetMembers(WellKnownMemberNames.ObjectEquals).OfType<IMethodSymbol>()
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
   /// IEquatable does. Type arguments count as <see cref="ComparedTypeArguments"/> says.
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
   /// arguments, see <see cref="ComparedTypeArguments"/>, and the type arguments of a generic type in source.
   /// </summary>
   private static IEnumerable<RecordSite> MemberUses(ISymbol? member, IOperation? instance, INamedTypeSymbol? type)
   {
      IEnumerable<RecordSite> sites =
      [
         .. Starts(RecordEntry.Equality, ComparedTypeArguments(member, type).SelectMany(TargetsIn)),
         .. ThroughGenericTypes(type, RecordEntry.Equality),
      ];
      return instance is not null && IsEqualityMember(member)
         ? sites.Concat(Starts(RecordEntry.Equality, TargetsIn(instance.Type)))
         : sites;
   }

   /// <summary>
   /// Returns whether the member is an instance Equals of one parameter or an instance GetHashCode without one.
   /// </summary>
   private static bool IsEqualityMember(ISymbol? member) =>
      member is IMethodSymbol { IsStatic: false } method
      && (method is { Name: WellKnownMemberNames.ObjectEquals, Parameters.Length: 1 }
         or { Name: WellKnownMemberNames.ObjectGetHashCode, Parameters.IsEmpty: true });

   /// <summary>
   /// Returns the type arguments of a use of a member that the member's code can compare and hash values of: those of a
   /// generic method, and those of a generic type from outside the source that holds the member, unless
   /// <see cref="IsStorageOnly"/> holds for the member.
   /// </summary>
   /// <remarks>
   /// A field runs no code. A delegate runs the method that its creation hands it, so the scan sees that method at the
   /// creation. A collection expression of a span, such as the params span of string.Join, fills an inline array and
   /// calls no member.
   /// </remarks>
   private static List<ITypeSymbol> ComparedTypeArguments(ISymbol? member, INamedTypeSymbol? type)
   {
      if (member is IFieldSymbol || (member is not null && IsStorageOnly(member)) || (member is null && IsSpan(type)))
         return [];

      var arguments = new List<ITypeSymbol>(member is IMethodSymbol method ? method.TypeArguments : []);
      for (var current = type; current is not null; current = current.ContainingType)
      {
         if (current.OriginalDefinition is { DeclaringSyntaxReferences.IsEmpty: true, TypeKind: not TypeKind.Delegate })
            arguments.AddRange(current.TypeArguments);
      }

      return arguments;
   }

   /// <summary>
   /// Returns the static types of the values whose Equals or GetHashCode the operation can run, each with the reach of
   /// the code that runs it: the receiver of an Equals or GetHashCode call or method reference and the argument of such
   /// an Equals, the receiver of <see cref="IsStructuralEqualityMember"/>, the type arguments of
   /// <see cref="ComparedTypeArguments"/>, and the values that it hands to code outside the solution, see
   /// <see cref="GetHandedOutTypes"/>.
   /// </summary>
   /// <remarks>
   /// An Equals or GetHashCode call runs the method of the receiver's runtime type, so its type arguments and argument
   /// count only as far as that method reaches. A call through <c>base</c> does not count, because it runs exactly the
   /// method it names. A member of <see cref="NoValueComparers"/> counts for nothing. A receiver counts as the type it
   /// has before the conversions that the operation applies, and a dynamic receiver as dynamic.
   /// </remarks>
   private static List<(ITypeSymbol Type, ValueReach Reach)> GetComparedTypes(IOperation operation)
   {
      var (member, instance, type) = operation switch
      {
         IInvocationOperation invocation => ((ISymbol?)invocation.TargetMethod, invocation.Instance, invocation.TargetMethod.ContainingType),
         IMethodReferenceOperation reference => (reference.Method, reference.Instance, reference.Method.ContainingType),
         IMemberReferenceOperation reference => (reference.Member, null, reference.Member.ContainingType),
         IObjectCreationOperation { Type: INamedTypeSymbol created } creation => (creation.Constructor, null, created),
         ICollectionExpressionOperation { Type: INamedTypeSymbol collection } expression => (expression.ConstructMethod, null, collection),
         IBinaryOperation { OperatorMethod: { } method } => (method, null, method.ContainingType),
         _ => ((ISymbol?)null, (IOperation?)null, (INamedTypeSymbol?)null),
      };

      var handedTo = operation switch
      {
         IArgumentOperation { Parameter.ContainingSymbol: var callee } => callee,
         IDelegateCreationOperation { Target: IMethodReferenceOperation group } => group.Method,
         _ => null,
      };

      var compared = new List<(ITypeSymbol Type, ValueReach Reach)>();
      var callsEquality = instance is not null && IsEqualityMember(member);
      if (!callsEquality && !ComparesNoValue(member))
         compared.AddRange(ComparedTypeArguments(member, type).Select(argument => (argument, ValueReach.OutsideCode)));

      if (!ComparesNoValue(handedTo))
      {
         var reach = IsEqualityMember(handedTo) ? ValueReach.EqualsCall : ValueReach.OutsideCode;
         compared.AddRange(GetHandedOutTypes(operation).Select(handedOut => (handedOut, reach)));
      }

      if (callsEquality && instance is { Syntax: not BaseExpressionSyntax } && Unconverted(instance).Type is { } receiver)
         compared.Add((receiver, ValueReach.EqualsCall));

      if (IsStructuralEqualityMember(member) && instance is { Syntax: not BaseExpressionSyntax } && Unconverted(instance).Type is { } structural)
         compared.Add((structural, ValueReach.OutsideCode));

      if (operation is IDynamicInvocationOperation
         {
            Operation: IDynamicMemberReferenceOperation { MemberName: WellKnownMemberNames.ObjectEquals or WellKnownMemberNames.ObjectGetHashCode, Instance.Type: { } dynamicReceiver },
         })
      {
         compared.Add((dynamicReceiver, ValueReach.EqualsCall));
      }

      return compared;
   }

   /// <summary>
   /// Returns whether the member is the Equals or GetHashCode of IStructuralEquatable, which a tuple or an array
   /// implements by handing each value it holds to the comparer, see RuntimeEqualityTests.
   /// </summary>
   private static bool IsStructuralEqualityMember(ISymbol? member) =>
      member is IMethodSymbol { Name: WellKnownMemberNames.ObjectEquals or WellKnownMemberNames.ObjectGetHashCode, ContainingType: { } owner }
      && owner.GetDocumentationCommentId() == "T:System.Collections.IStructuralEquatable";

   /// <summary>
   /// The library methods, by the documentation ID of their type and by name, that run no Equals or GetHashCode on the
   /// values they take, as RuntimeEqualityTests pins: object.ReferenceEquals and methods that only format the values.
   /// </summary>
   private static readonly HashSet<(string Type, string Member)> NoValueComparers =
   [
      ("T:System.Object", "ReferenceEquals"),
      ("T:System.Console", "Write"),
      ("T:System.Console", "WriteLine"),
      ("T:System.String", "Format"),
      ("T:System.String", "Concat"),
      ("T:System.String", "Join"),
      ("T:System.Text.StringBuilder", "Append"),
      ("T:System.Text.StringBuilder", "AppendFormat"),
      ("T:System.Text.StringBuilder", "AppendJoin"),
      ("T:System.Text.StringBuilder.AppendInterpolatedStringHandler", "AppendFormatted"),
      ("T:System.Runtime.CompilerServices.DefaultInterpolatedStringHandler", "AppendFormatted"),
   ];

   /// <summary>
   /// Returns whether the symbol is a method of <see cref="NoValueComparers"/>.
   /// </summary>
   private static bool ComparesNoValue(ISymbol? symbol) =>
      symbol is IMethodSymbol method
      && (method.ReducedFrom ?? method).OriginalDefinition is { ContainingType: { DeclaringSyntaxReferences.IsEmpty: true } owner } definition
      && owner.GetDocumentationCommentId() is { } ownerId
      && NoValueComparers.Contains((ownerId, definition.Name));

   /// <summary>
   /// Returns the keys of <see cref="GetTypeKeysWithLibraryHolders"/> for every record and every struct of
   /// <see cref="IsComparedByFields"/> of the solution, so the scan indexes only the equality sites that can reach one.
   /// </summary>
   private async Task<HashSet<string>> GetEquatedKeysAsync(CancellationToken cancellationToken)
   {
      var keys = new HashSet<string>(StringComparer.Ordinal);
      foreach (var project in _solution.Projects)
      {
         if (!project.SupportsCompilation || await project.GetCompilationAsync(cancellationToken) is not { } compilation)
            continue;

         foreach (var type in compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type, cancellationToken).OfType<INamedTypeSymbol>())
         {
            if (type.IsRecord || IsComparedByFields(type))
               keys.UnionWith(GetTypeKeysWithLibraryHolders(type));
         }
      }

      return keys;
   }

   private static bool IsSpan(INamedTypeSymbol? type) =>
      type?.OriginalDefinition.ToDisplayString() is "System.ReadOnlySpan<T>" or "System.Span<T>";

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
