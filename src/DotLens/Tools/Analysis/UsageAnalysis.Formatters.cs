using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Operations;

namespace DotLens.Tools.Analysis;

internal sealed partial class UsageAnalysis
{
   private const string ObjectKey = "T:System.Object";

   private const string ValueTypeKey = "T:System.ValueType";

   private const string TypeParameterKeyPrefix = "TP:";

   /// <summary>
   /// The prefix of the keys through which a type parameter that allows ref structs holds a ref struct, see
   /// <see cref="GetRefStructKeys"/>.
   /// </summary>
   private const string RefStructKeyPrefix = "ref:";

   /// <summary>
   /// The key of a value of a type parameter that must be unmanaged, which every struct has. A class has no such key,
   /// because an unmanaged value holds no reference.
   /// </summary>
   private const string UnmanagedKey = "unmanaged";

   /// <summary>
   /// The keys of the types other than object through which code can see a library holder of any value, such as a tuple,
   /// whose ToString, Equals and GetHashCode reach that value, as RuntimeFormattingTests and RuntimeEqualityTests pin.
   /// </summary>
   internal static readonly string[] LibraryHolderKeys =
   [
      ValueTypeKey,
      "T:System.IComparable",
      "T:System.Collections.IStructuralEquatable",
      "T:System.Collections.IStructuralComparable",
      "T:System.Runtime.CompilerServices.ITuple",
   ];

   /// <summary>
   /// The documentation IDs of the generic interfaces that a library holder of <see cref="LibraryHolderKeys"/>
   /// implements over itself, such as IEquatable of a ValueTuple, as RuntimeFormattingTests pins. Each such holder is a
   /// ValueTuple or ValueTask.
   /// </summary>
   internal static readonly string[] SelfConstrainedHolderInterfaces = ["T:System.IEquatable`1", "T:System.IComparable`1"];

   private readonly Dictionary<ISymbol, HashSet<string>> _formatterKeys = new(SymbolEqualityComparer.Default);

   /// <summary>
   /// The records of the solution, by <see cref="SymbolKey"/> of each record they derive from, for
   /// <see cref="FormatKeys"/>. <see cref="GetSiteIndexAsync"/> fills it before its scan.
   /// </summary>
   private readonly Dictionary<string, List<INamedTypeSymbol>> _derivedRecords = new(StringComparer.Ordinal);

   /// <summary>
   /// The interfaces whose members code outside the solution calls to format a value, with the names of those members.
   /// </summary>
   private static readonly (string Interface, string Member)[] FormattingInterfaceMembers =
   [
      ("System.IFormattable", WellKnownMemberNames.ObjectToString),
      ("System.ISpanFormattable", "TryFormat"),
      ("System.IUtf8SpanFormattable", "TryFormat"),
   ];

   /// <summary>
   /// Returns the symbols whose code formats a value that can be an instance of the hand-written formatter's type, with
   /// null for code that belongs to no symbol.
   /// </summary>
   /// <remarks>
   /// A format of a value runs the formatter of the value's runtime type, which can run this formatter when the value's
   /// type can hold the formatter's type or a type that inherits the formatter, see
   /// <see cref="GetFormatterKeysAsync(IMethodSymbol, CancellationToken)"/>. Reflection or a deserializer can create
   /// the type without a conversion in source, so every such site counts. A value of type object can hold any instance
   /// but a ref struct, so a format of an object counts for every hand-written formatter of another type. The sites are
   /// those of <see cref="GetFormattedTypes"/>, and for a ToString override also the ToString calls of
   /// <see cref="RunsToStringOfSourceType"/>. A site on a type parameter counts for the types that code supplies for it,
   /// see <see cref="FormatKeys"/>.
   /// </remarks>
   internal async Task<IReadOnlyList<ISymbol?>> GetFormatterReferrersAsync(ISymbol symbol, CancellationToken cancellationToken)
   {
      if (!IsHandWrittenFormatter(symbol) || symbol is not IMethodSymbol formatter)
         return [];

      var index = await GetSiteIndexAsync(cancellationToken);
      var referrers = new List<ISymbol?>();
      var isToString = IsObjectToString(formatter);
      foreach (var key in await GetFormatterKeysAsync(formatter, cancellationToken))
      {
         if (index.Formats.TryGetValue(key, out var sites))
            referrers.AddRange(sites);

         if (isToString && index.ToStringCalls.TryGetValue(key, out var calls))
            referrers.AddRange(calls);
      }

      return referrers;
   }

   /// <summary>
   /// Returns whether the symbol is a method in source that formats an instance of its type when code outside the
   /// solution formats the instance, see <see cref="GetFormatters"/>.
   /// </summary>
   private static bool IsHandWrittenFormatter(ISymbol symbol) =>
      symbol is IMethodSymbol { IsImplicitlyDeclared: false, IsStatic: false, ContainingType: { } type } method
      && GetFormatters(type).Any(formatter => IsSameDefinition(formatter.OriginalDefinition, method.OriginalDefinition));

   /// <summary>
   /// Returns the methods that a format of an instance of the type runs: the override of object.ToString nearest to the
   /// type, and the implementation of each member of <see cref="FormattingInterfaceMembers"/> that the type implements.
   /// </summary>
   /// <remarks>
   /// A virtual or abstract implementation runs as its override nearest to the type. A ToString that overrides a
   /// <c>new virtual</c> ToString does not override object.ToString, so a format does not run it.
   /// </remarks>
   private static IEnumerable<IMethodSymbol> GetFormatters(INamedTypeSymbol type)
   {
      for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
      {
         if (current.GetMembers(WellKnownMemberNames.ObjectToString).OfType<IMethodSymbol>()
            .FirstOrDefault(method => method.IsOverride && IsObjectToString(method))
            is { } toString)
         {
            yield return toString;
            break;
         }
      }

      foreach (var (interfaceName, memberName) in FormattingInterfaceMembers)
      {
         foreach (var implemented in type.AllInterfaces.Where(candidate => candidate.ToDisplayString() == interfaceName))
         {
            foreach (var member in implemented.GetMembers(memberName))
            {
               if (type.FindImplementationForInterfaceMember(member) is IMethodSymbol implementation)
                  yield return FindNearestOverride(type, implementation);
            }
         }
      }
   }

   /// <summary>
   /// Returns whether the method is object.ToString or an override of it.
   /// </summary>
   private static bool IsObjectToString(IMethodSymbol method)
   {
      if (method is not { Name: WellKnownMemberNames.ObjectToString, IsStatic: false, Parameters.IsEmpty: true })
         return false;

      var overridden = method;
      while (overridden.OverriddenMethod is { } next)
         overridden = next;

      return overridden.ContainingType.SpecialType == SpecialType.System_Object;
   }

   /// <summary>
   /// Returns the override of the method nearest to the type, or the method itself when the type does not override it.
   /// </summary>
   private static IMethodSymbol FindNearestOverride(INamedTypeSymbol type, IMethodSymbol method)
   {
      if (method is { IsVirtual: false, IsAbstract: false, IsOverride: false })
         return method;

      for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
      {
         if (IsSameDefinition(current.OriginalDefinition, method.ContainingType.OriginalDefinition))
            return method;

         foreach (var candidate in current.GetMembers(method.Name).OfType<IMethodSymbol>().Where(candidate => candidate.IsOverride))
         {
            for (var overridden = candidate.OverriddenMethod; overridden is not null; overridden = overridden.OverriddenMethod)
            {
               if (IsSameDefinition(overridden.OriginalDefinition, method.OriginalDefinition))
                  return candidate;
            }
         }
      }

      return method;
   }

   /// <summary>
   /// Returns the keys of the types whose formatted values can be an instance of the type: the type, the types it
   /// derives from and the interfaces it implements.
   /// </summary>
   /// <remarks>
   /// A constructed generic type from metadata also gives the key of its definition, and
   /// <see cref="AnyConstructionKey"/> when its type arguments mention a type parameter, see <see cref="FormatKey"/>. A
   /// struct also gives <see cref="UnmanagedKey"/>.
   /// </remarks>
   private static IEnumerable<string> GetFormatterTypeKeys(INamedTypeSymbol type)
   {
      if (type.IsValueType)
         yield return UnmanagedKey;

      IEnumerable<INamedTypeSymbol> holders = type.AllInterfaces;
      for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
         holders = holders.Prepend(current);

      foreach (var key in holders.SelectMany(GetHolderKeys))
         yield return key;
   }

   /// <summary>
   /// Returns the keys of <see cref="GetFormatterTypeKeys"/> that one of the type's holders gives.
   /// </summary>
   private static IEnumerable<string> GetHolderKeys(INamedTypeSymbol holder)
   {
      var key = FormatKey(holder);
      if (key is not null)
         yield return key;

      if (!holder.OriginalDefinition.Locations.Any(location => location.IsInSource)
         && holder.OriginalDefinition.GetDocumentationCommentId() is { } definition
         && definition != key)
      {
         yield return definition;
      }

      if (!IsClosed(holder) && AnyConstructionKey(holder) is { } anyConstruction)
         yield return anyConstruction;
   }

   /// <summary>
   /// Returns the keys of the types whose formatted values can be an instance of the ref struct: the keys of the ref
   /// struct itself, and its other keys of <see cref="GetFormatterTypeKeys"/> with <see cref="RefStructKeyPrefix"/>.
   /// </summary>
   /// <remarks>
   /// A ref struct converts to no other type, so only a value of its own type or of a type parameter that allows ref
   /// structs holds one. Such a type parameter has the prefixed keys, see <see cref="GetRefStructHolderKeys"/>.
   /// </remarks>
   private static IEnumerable<string> GetRefStructKeys(INamedTypeSymbol type)
   {
      var own = GetHolderKeys(type).ToHashSet(StringComparer.Ordinal);
      return own.Concat(GetFormatterTypeKeys(type).Where(key => !own.Contains(key)).Select(key => RefStructKeyPrefix + key));
   }

   /// <summary>
   /// Returns the keys of the types whose values can be an instance of the type or a library holder of one: the keys of
   /// <see cref="GetFormatterTypeKeys"/> and <see cref="LibraryHolderKeys"/>.
   /// </summary>
   /// <remarks>
   /// Reflection, a deserializer or library code can create such a holder of any type but a ref struct, so every other
   /// type has these keys. A holder can hold another holder, so a KeyValuePair, which runs IFormattable.ToString and
   /// TryFormat, can sit inside a holder of each of these types, see RuntimeFormattingTests.
   /// </remarks>
   private static IEnumerable<string> GetTypeKeysWithLibraryHolders(INamedTypeSymbol type)
   {
      var keys = GetFormatterTypeKeys(type);
      if (type.IsRefLikeType)
         return keys;

      return keys.Concat(LibraryHolderKeys).Distinct();
   }

   /// <summary>
   /// Returns the keys of the types whose values can run the hand-written formatter: the keys of
   /// <see cref="GetTypeKeysWithLibraryHolders"/> for the formatter's type and for each type derived from it that inherits
   /// the formatter, see <see cref="RunsFormatter"/>, or the keys of <see cref="GetRefStructKeys"/> for a ref struct.
   /// </summary>
   private async Task<HashSet<string>> GetFormatterKeysAsync(IMethodSymbol formatter, CancellationToken cancellationToken)
   {
      if (_formatterKeys.TryGetValue(formatter, out var known))
         return known;

      var keys = new HashSet<string>(StringComparer.Ordinal);
      if (formatter.ContainingType is { } type)
      {
         IEnumerable<INamedTypeSymbol> runtimes = type is { TypeKind: TypeKind.Class, IsSealed: false }
            ? [type, .. await SymbolFinder.FindDerivedClassesAsync(type.OriginalDefinition, _solution, transitive: true, cancellationToken: cancellationToken)]
            : [type];
         foreach (var runtime in runtimes.Where(runtime => RunsFormatter(runtime, formatter)))
            keys.UnionWith(runtime.IsRefLikeType ? GetRefStructKeys(runtime) : GetTypeKeysWithLibraryHolders(runtime));
      }

      _formatterKeys[formatter] = keys;
      return keys;
   }

   /// <summary>
   /// Returns whether a format of an instance of the type runs the formatter, see <see cref="GetFormatters"/>.
   /// </summary>
   private static bool RunsFormatter(INamedTypeSymbol runtime, IMethodSymbol formatter) =>
      GetFormatters(runtime).Any(runs => IsSameDefinition(runs.OriginalDefinition, formatter.OriginalDefinition));

   /// <summary>
   /// Fills <see cref="_derivedRecords"/> with every record of the solution under each record it derives from.
   /// </summary>
   private async Task FillDerivedRecordsAsync(CancellationToken cancellationToken)
   {
      foreach (var project in _solution.Projects)
      {
         if (!project.SupportsCompilation || await project.GetCompilationAsync(cancellationToken) is not { } compilation)
            continue;

         foreach (var record in compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type, cancellationToken).OfType<INamedTypeSymbol>().Where(type => type.IsRecord))
         {
            foreach (var key in BaseRecords(record).Skip(1).Select(SymbolKey).OfType<string>())
            {
               if (!_derivedRecords.TryGetValue(key, out var derived))
                  _derivedRecords[key] = derived = [];
               derived.Add(record);
            }
         }
      }
   }

   /// <summary>
   /// Returns the keys of <see cref="GetFormatterKeysAsync(IMethodSymbol, CancellationToken)"/> for every hand-written
   /// formatter of the solution, and the keys of <see cref="GetTypeKeysWithLibraryHolders"/> for every record whose
   /// ToString the compiler generates, so the scan indexes only the format sites that can reach one.
   /// </summary>
   private async Task<HashSet<string>> GetFormatterKeysAsync(CancellationToken cancellationToken)
   {
      var keys = new HashSet<string>(StringComparer.Ordinal);
      foreach (var project in _solution.Projects)
      {
         if (!project.SupportsCompilation || await project.GetCompilationAsync(cancellationToken) is not { } compilation)
            continue;

         foreach (var type in compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type, cancellationToken).OfType<INamedTypeSymbol>())
         {
            foreach (var formatter in type.GetMembers().Where(IsHandWrittenFormatter).OfType<IMethodSymbol>())
               keys.UnionWith(await GetFormatterKeysAsync(formatter, cancellationToken));

            if (type.IsRecord && HasGeneratedToString(type))
               keys.UnionWith(GetTypeKeysWithLibraryHolders(type));
         }
      }

      return keys;
   }

   /// <summary>
   /// Returns a key that matches a type in every compilation that sees it: <see cref="SymbolKey"/> for a type in
   /// source, and the documentation ID for a type from metadata, or null when it has no documentation ID.
   /// </summary>
   /// <remarks>
   /// A type from metadata, such as object, lives in another assembly for each target framework. A construction of a
   /// type of <see cref="IsKeyedByArguments"/> adds the keys of its type arguments, so a format of IEquatable of int
   /// does not count for every record. A construction whose type arguments are not all closed named types keeps the key
   /// of its definition, and so does a type that is not keyed by its type arguments.
   /// <para>
   /// The keys of a format and of a formatter's holder then meet as follows. A format of a closed construction also
   /// has <see cref="AnyConstructionKey"/>, which a holder whose type arguments mention a type parameter has too, see
   /// <see cref="GetFormatterTypeKeys"/>. Every other format has the key of the definition, which every holder of
   /// that definition has.
   /// </para>
   /// </remarks>
   private static string? FormatKey(INamedTypeSymbol type)
   {
      var definition = type.OriginalDefinition;
      if (definition.Locations.Any(location => location.IsInSource))
         return SymbolKey(type);

      if (definition.GetDocumentationCommentId() is not { } id)
         return null;

      if (!IsKeyedByArguments(type))
         return id;

      var arguments = new List<string>();
      foreach (var argument in type.TypeArguments)
      {
         if (argument is not INamedTypeSymbol named || !IsClosed(named) || FormatKey(named) is not { } key)
            return id;

         arguments.Add(key);
      }

      return $"{id}<{string.Join(",", arguments)}>";
   }

   /// <summary>
   /// Returns whether <see cref="FormatKey"/> keys a construction of the type by its type arguments: a generic type from
   /// metadata whose type parameters are invariant and that no generic type contains.
   /// </summary>
   /// <remarks>
   /// A value of a variant generic type can hold a value of another construction, which converts to it.
   /// </remarks>
   private static bool IsKeyedByArguments(INamedTypeSymbol type) =>
      !type.TypeArguments.IsEmpty
      && type.ContainingType is not { IsGenericType: true }
      && !type.OriginalDefinition.Locations.Any(location => location.IsInSource)
      && type.OriginalDefinition.TypeParameters.All(parameter => parameter.Variance == VarianceKind.None);

   /// <summary>
   /// Returns the key that every construction of a type of <see cref="IsKeyedByArguments"/> shares, or null for another
   /// type or one without a documentation ID.
   /// </summary>
   private static string? AnyConstructionKey(INamedTypeSymbol type) =>
      IsKeyedByArguments(type) && type.OriginalDefinition.GetDocumentationCommentId() is { } id ? $"{id}<*>" : null;

   /// <summary>
   /// Returns whether the type mentions no type parameter, in its type arguments and those of its containing types
   /// included.
   /// </summary>
   private static bool IsClosed(ITypeSymbol type) => type switch
   {
      ITypeParameterSymbol => false,
      IArrayTypeSymbol array => IsClosed(array.ElementType),
      IPointerTypeSymbol pointer => IsClosed(pointer.PointedAtType),
      INamedTypeSymbol named => (named.ContainingType is null || IsClosed(named.ContainingType)) && named.TypeArguments.All(IsClosed),
      _ => true,
   };

   /// <summary>
   /// Returns the static types of the values that the operation formats, or hands to code outside the solution that can
   /// format them, see <see cref="GetHandedOutTypes"/>.
   /// </summary>
   /// <remarks>
   /// An interpolation formats its value, and a string concatenation each operand. An addition with a dynamic operand
   /// counts as a concatenation, because the runtime picks the operator. Code outside the solution can format a value
   /// that it takes, which covers Console.WriteLine, string.Format and the AppendFormatted of an interpolated string
   /// handler. A value counts as the type it has before the conversions that the operation applies.
   /// </remarks>
   private static IEnumerable<ITypeSymbol> GetFormattedTypes(IOperation operation)
   {
      IEnumerable<IOperation> values = operation switch
      {
         IInterpolationOperation interpolation => [interpolation.Expression],
         IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: null } binary
            when MayConcatenate(binary.LeftOperand) || MayConcatenate(binary.RightOperand) => [binary.LeftOperand, binary.RightOperand],
         ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: null } concatenation
            when MayConcatenate(concatenation.Target) || MayConcatenate(concatenation.Value) => [concatenation.Value],
         _ => [],
      };

      return values.Select(value => Unconverted(value).Type).OfType<ITypeSymbol>().Concat(GetHandedOutTypes(operation));

      static bool MayConcatenate(IOperation operand) =>
         operand.Type is { SpecialType: SpecialType.System_String } or { TypeKind: TypeKind.Dynamic };
   }

   /// <summary>
   /// Returns the static types of the values that the operation hands to code outside the solution that takes a value
   /// of any type, which can then format, compare or hash it.
   /// </summary>
   /// <remarks>
   /// Such code takes the value as object or dynamic, as a type parameter of a generic method, or in a sequence of those,
   /// see <see cref="TakesAnyValue"/>. It takes it as a parameter, as a property or field that holds such a value, or
   /// as a parameter of a delegate for such a method, see <see cref="HandedToMethodGroup"/>. A dynamic call hands its
   /// arguments, and a dynamic member or indexer the value assigned to it, to code that only the runtime picks. A value
   /// counts as the type it has before the conversions that the operation applies.
   /// </remarks>
   private static IEnumerable<ITypeSymbol> GetHandedOutTypes(IOperation operation)
   {
      if (operation is IDelegateCreationOperation { Target: IMethodReferenceOperation group, Type: INamedTypeSymbol { DelegateInvokeMethod: { } invoke } }
         && IsOutsideSolution(group.Method))
      {
         return HandedToMethodGroup(group, invoke);
      }

      IEnumerable<IOperation> values = operation switch
      {
         IArgumentOperation { Parameter: { } parameter } argument
            when IsOutsideSolution(parameter.ContainingSymbol) && TakesAnyValue(parameter.OriginalDefinition.Type) =>
            argument.ArgumentKind is ArgumentKind.ParamArray or ArgumentKind.ParamCollection ? Elements(argument.Value) : [argument.Value],
         ISimpleAssignmentOperation { Target: IMemberReferenceOperation { Member: IPropertySymbol or IFieldSymbol } target } assignment
            when IsOutsideSolution(target.Member) && TakesAnyValue(MemberType(target.Member.OriginalDefinition)) => [assignment.Value],
         ISimpleAssignmentOperation { Target: IDynamicMemberReferenceOperation or IDynamicIndexerAccessOperation } assignment => [assignment.Value],
         IDynamicInvocationOperation invocation => invocation.Arguments,
         IDynamicObjectCreationOperation creation => creation.Arguments,
         IDynamicIndexerAccessOperation indexer => indexer.Arguments,
         _ => [],
      };

      return values.Select(value => Unconverted(value).Type).OfType<ITypeSymbol>();

      static IEnumerable<IOperation> Elements(IOperation value) => value switch
      {
         IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
         ICollectionExpressionOperation collection => collection.Elements,
         _ => [value],
      };

      static ITypeSymbol? MemberType(ISymbol member) => member switch
      {
         IPropertySymbol property => property.Type,
         IFieldSymbol field => field.Type,
         _ => null,
      };
   }

   /// <summary>
   /// Returns the static type of the value that the operation calls object.ToString on, or an override of it, or
   /// references that method on, before the conversions that the operation applies.
   /// </summary>
   /// <remarks>
   /// Such a call runs the ToString of the value's runtime type, which can format the values it holds. A call through
   /// <c>base</c> does not count, because it runs exactly the method it names. The index keeps a call apart from the
   /// formats only when <see cref="RunsToStringOfSourceType"/> holds for its receiver.
   /// </remarks>
   private static IEnumerable<ITypeSymbol> GetToStringReceiverTypes(IOperation operation)
   {
      var (method, instance) = operation switch
      {
         IInvocationOperation invocation => (invocation.TargetMethod, invocation.Instance),
         IMethodReferenceOperation reference => (reference.Method, reference.Instance),
         _ => (null, null),
      };

      return method is not null && IsObjectToString(method) && instance is { Syntax: not BaseExpressionSyntax } && Unconverted(instance).Type is { } type
         ? [type]
         : [];
   }

   /// <summary>
   /// Returns whether a ToString call on a value of the type counts only for ToString overrides and the printing of
   /// records: the type is in source, an array, or a type parameter with such a constraint type.
   /// </summary>
   /// <remarks>
   /// A value of another type, object included, can be a type outside the solution whose ToString formats the values
   /// it holds as an interpolation does, through IFormattable.ToString and TryFormat. The ToString of KeyValuePair does
   /// that and the ToString of an array formats no element, see RuntimeFormattingTests, so such a call counts as a
   /// format.
   /// </remarks>
   private static bool RunsToStringOfSourceType(ITypeSymbol type) => type switch
   {
      IArrayTypeSymbol => true,
      ITypeParameterSymbol parameter => parameter.ConstraintTypes.Any(RunsToStringOfSourceType),
      INamedTypeSymbol named => named.OriginalDefinition.Locations.Any(location => location.IsInSource),
      _ => false,
   };

   /// <summary>
   /// Returns the types of the values that a delegate hands to the parameters of a method group outside the solution
   /// that take any value, see <see cref="TakesAnyValue"/>, and the type of an extension method's receiver when its
   /// parameter takes any value.
   /// </summary>
   /// <remarks>
   /// The parameters match as in <see cref="MethodGroupEscapes"/>.
   /// </remarks>
   private static IEnumerable<ITypeSymbol> HandedToMethodGroup(IMethodReferenceOperation group, IMethodSymbol invoke)
   {
      var method = group.Method;
      var offset = 0;
      if (method.IsExtensionMethod && group.Instance is { } receiver)
      {
         var receiverParameter = (method.ReducedFrom ?? method).Parameters.FirstOrDefault();
         if (TakesAnyValue(receiverParameter?.OriginalDefinition.Type) && Unconverted(receiver).Type is { } receiverType)
            yield return receiverType;

         offset = method.ReducedFrom is null ? 1 : 0;
      }

      for (var i = 0; i < invoke.Parameters.Length && i + offset < method.Parameters.Length; i++)
      {
         if (TakesAnyValue(method.Parameters[i + offset].OriginalDefinition.Type))
            yield return invoke.Parameters[i].Type;
      }
   }

   /// <summary>
   /// Returns the operation that a chain of conversions that are not user-defined starts from.
   /// </summary>
   private static IOperation Unconverted(IOperation value)
   {
      while (value is IConversionOperation { Conversion.IsUserDefined: false } conversion)
         value = conversion.Operand;

      return value;
   }

   private static bool IsOutsideSolution(ISymbol symbol)
   {
      var definition = symbol is IMethodSymbol { ReducedFrom: { } reduced } ? reduced : symbol.OriginalDefinition;
      return !definition.Locations.Any(location => location.IsInSource);
   }

   /// <summary>
   /// Returns whether a parameter or member of the type takes a value of any type: object, dynamic or a type parameter
   /// of a generic method, or an array, span or sequence of such values.
   /// </summary>
   private static bool TakesAnyValue(ITypeSymbol? type) => type switch
   {
      { SpecialType: SpecialType.System_Object } or { TypeKind: TypeKind.Dynamic } => true,
      ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } => true,
      IArrayTypeSymbol array => TakesAnyValue(array.ElementType),
      INamedTypeSymbol { TypeArguments: [var element] } named => IsSequence(named) && TakesAnyValue(element),
      _ => false,
   };

   private static bool IsSequence(INamedTypeSymbol type) =>
      type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T
      || type.OriginalDefinition.ToDisplayString() is "System.ReadOnlySpan<T>" or "System.Span<T>";

   /// <summary>
   /// The code whose reach <see cref="HeldValueKeys"/> follows from a value to the values that it holds.
   /// </summary>
   private enum ValueReach
   {
      /// <summary>A format of the value, which can format every value that it holds.</summary>
      Format,

      /// <summary>
      /// An Equals or GetHashCode call on the value, which reaches only the values that the equality of its type
      /// compares, see <see cref="FindHeldValueComparer"/>.
      /// </summary>
      EqualsCall,

      /// <summary>Code outside the solution that takes the value, which can compare every value that it holds.</summary>
      OutsideCode,
   }

   /// <summary>
   /// Returns the keys, see <see cref="FormatKey"/>, of the types whose values a format of a value of the type can
   /// format, see <see cref="HeldValueKeys"/>.
   /// </summary>
   private IEnumerable<string> FormatKeys(ITypeSymbol type) => HeldValueKeys(type, ValueReach.Format);

   /// <summary>
   /// Returns the keys of the types whose values the code can reach from a value of the type.
   /// </summary>
   /// <remarks>
   /// A value of the type holds values of its type arguments, array elements and the properties of an anonymous type.
   /// A format or code outside the solution can reach all of them, and a format also reaches the members that a
   /// generated record ToString prints. An Equals or GetHashCode call reaches them only through a type of
   /// <see cref="FindHeldValueComparer"/>, and the properties of an anonymous type. Dynamic counts as object.
   /// <para>
   /// A type parameter has a key of its own, see <see cref="FormatTypeParameterKey"/>, that stands for the type
   /// arguments that code supplies for it, see <see cref="ResolveTypeParameterKeys"/>. When code outside the analysis
   /// can supply any type for it, it also counts as its constraint types, or as object without them. It counts as
   /// <see cref="UnmanagedKey"/> instead of object when the type must be unmanaged, and so instead of a constraint type of
   /// <see cref="LibraryHolderKeys"/>, because an unmanaged holder holds only structs. A type parameter of
   /// <see cref="CanBeSelfConstrainedHolder"/> also counts as ValueType, or as <see cref="UnmanagedKey"/> when it must be
   /// unmanaged. A format counts a type parameter with constraint types only as those types. A holder can satisfy a
   /// constraint of <see cref="LibraryHolderKeys"/> or <see cref="CanBeSelfConstrainedHolder"/> only where code outside
   /// the analysis supplies the type, so elsewhere such a constraint counts by the types that code supplies. A type
   /// parameter that allows ref structs also has the keys of <see cref="GetRefStructHolderKeys"/>.
   /// </para>
   /// </remarks>
   private IEnumerable<string> HeldValueKeys(ITypeSymbol type, ValueReach reach)
   {
      var keysConstrainedBySupplies = reach switch
      {
         ValueReach.Format => false,
         ValueReach.EqualsCall or ValueReach.OutsideCode => true,
         _ => throw new ArgumentOutOfRangeException(nameof(reach), reach, "Unexpected reach"),
      };

      var visited = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
      var pending = new Stack<ITypeSymbol>([type]);
      while (pending.TryPop(out var current))
      {
         if (!visited.Add(current))
            continue;

         switch (current)
         {
            case { TypeKind: TypeKind.Dynamic }:
               yield return ObjectKey;
               break;
            case ITypeParameterSymbol parameter:
               var parameterKey = FormatTypeParameterKey(parameter);
               var definition = (parameter.ReducedFrom ?? parameter).OriginalDefinition;
               var takesAnyType = parameterKey is null || IsOpen(definition.DeclaringMethod ?? (ISymbol?)definition.DeclaringType ?? definition);
               var keyedBySupplies = keysConstrainedBySupplies || parameter.ConstraintTypes.IsEmpty;
               if (keyedBySupplies && parameterKey is not null)
                  yield return parameterKey;

               if (keyedBySupplies && !takesAnyType)
                  break;

               if (parameter.AllowsRefLikeType)
               {
                  foreach (var key in GetRefStructHolderKeys(parameter))
                     yield return key;
               }

               if (parameter.ConstraintTypes.IsEmpty)
                  yield return parameter.HasUnmanagedTypeConstraint ? UnmanagedKey : ObjectKey;
               else if (CanBeSelfConstrainedHolder(parameter))
                  yield return takesAnyType || parameterKey is null ? HolderKey(parameter) : parameterKey;

               foreach (var constraint in parameter.ConstraintTypes)
               {
                  if (constraint is not INamedTypeSymbol named || !LibraryHolderKeys.Contains(FormatKey(named)))
                     pending.Push(constraint);
                  else if (!takesAnyType && parameterKey is not null)
                     yield return parameterKey;
                  else if (parameter.HasUnmanagedTypeConstraint)
                     yield return UnmanagedKey;
                  else
                     pending.Push(constraint);
               }

               break;
            case IArrayTypeSymbol array:
               if (reach != ValueReach.EqualsCall)
                  pending.Push(array.ElementType);
               break;
            case INamedTypeSymbol named:
               foreach (var key in GetNamedTypeKeys(named))
                  yield return key;

               var comparer = reach == ValueReach.EqualsCall ? FindHeldValueComparer(named) : named;
               for (var holder = comparer; holder is not null; holder = holder.ContainingType)
               {
                  foreach (var argument in holder.TypeArguments)
                     pending.Push(argument);
               }

               if (named.IsAnonymousType)
               {
                  foreach (var property in named.GetMembers().OfType<IPropertySymbol>())
                     pending.Push(property.Type);
               }

               if (reach == ValueReach.Format)
               {
                  foreach (var printed in GetGeneratedPrintedTypes(named))
                     pending.Push(printed);
               }

               break;
         }
      }
   }

   /// <summary>
   /// Returns the keys that a value of the named type gives itself, without the values it holds, see
   /// <see cref="HeldValueKeys"/>.
   /// </summary>
   private static IEnumerable<string> GetNamedTypeKeys(INamedTypeSymbol type)
   {
      if (FormatKey(type) is not { } key)
         yield break;

      yield return key;
      if (AnyConstructionKey(type) is { } anyConstruction && key != type.OriginalDefinition.GetDocumentationCommentId())
         yield return anyConstruction;
   }

   /// <summary>
   /// Returns the keys of <see cref="GetRefStructKeys"/> through which a value of the type parameter, which allows ref
   /// structs, can hold a ref struct: those of its constraint types, or of object or <see cref="UnmanagedKey"/> without
   /// them.
   /// </summary>
   private static IEnumerable<string> GetRefStructHolderKeys(ITypeParameterSymbol parameter)
   {
      IEnumerable<string> keys = parameter.ConstraintTypes.IsEmpty
         ? [parameter.HasUnmanagedTypeConstraint ? UnmanagedKey : ObjectKey]
         : parameter.ConstraintTypes.OfType<INamedTypeSymbol>().SelectMany(GetNamedTypeKeys);
      return keys.Select(key => RefStructKeyPrefix + key);
   }

   /// <summary>
   /// Returns whether the type parameter can be a ValueTuple that holds a value of any type, because one of its
   /// constraints is an interface of <see cref="SelfConstrainedHolderInterfaces"/> over the type parameter itself.
   /// </summary>
   /// <remarks>
   /// A ValueTuple implements every interface of <see cref="LibraryHolderKeys"/> and
   /// <see cref="SelfConstrainedHolderInterfaces"/>, see RuntimeFormattingTests, so the type parameter can be one when
   /// each other constraint is such an interface and it does not have to be a class.
   /// </remarks>
   private static bool CanBeSelfConstrainedHolder(ITypeParameterSymbol parameter) =>
      !parameter.HasReferenceTypeConstraint
      && parameter.ConstraintTypes.Any(constraint => IsSelfConstrainedHolderInterface(constraint, parameter))
      && parameter.ConstraintTypes.All(constraint =>
         IsSelfConstrainedHolderInterface(constraint, parameter) || (constraint is INamedTypeSymbol named && LibraryHolderKeys.Contains(FormatKey(named))));

   private static string HolderKey(ITypeParameterSymbol parameter) => parameter.HasUnmanagedTypeConstraint ? UnmanagedKey : ValueTypeKey;

   private static bool IsSelfConstrainedHolderInterface(ITypeSymbol constraint, ITypeParameterSymbol parameter) =>
      constraint is INamedTypeSymbol { TypeArguments: [var argument] } named
      && SymbolEqualityComparer.Default.Equals(argument, parameter)
      && SelfConstrainedHolderInterfaces.Contains(named.OriginalDefinition.GetDocumentationCommentId());

   /// <summary>
   /// Returns the type whose type arguments, with those of its containing types, an Equals or GetHashCode call on a value
   /// of the type can compare or hash, or null when the call compares none of them.
   /// </summary>
   /// <remarks>
   /// A value of an interface can be a tuple or a record, so it reaches the interface's type arguments. Otherwise the
   /// Equals that runs is the nearest override of object.Equals in the type and its base types, and it reaches the type
   /// arguments of the type that declares it, as the type constructs that base. An enum compares its value. A delegate,
   /// a class without such an override and a type of <see cref="ReferenceEqualTypes"/> compare references, see
   /// RuntimeEqualityTests. ValueType.Equals compares every field of a struct. An override in source compares nothing
   /// that the scan does not see in its code. Any other override from outside the solution, such as that of a tuple,
   /// Nullable or ValueTask, can compare what the value holds.
   /// </remarks>
   private static INamedTypeSymbol? FindHeldValueComparer(INamedTypeSymbol type)
   {
      if (type.TypeKind == TypeKind.Interface || type.IsRecord)
         return type;

      if (type.TypeKind is TypeKind.Delegate or TypeKind.Enum)
         return null;

      for (var current = type; current is not null; current = current.BaseType)
      {
         if (current.SpecialType == SpecialType.System_ValueType)
            return type;

         if (current.SpecialType == SpecialType.System_Object)
            return null;

         if (OverridesObjectEquals(current))
         {
            return current.DeclaringSyntaxReferences.IsEmpty && !ReferenceEqualTypes.Contains(current.OriginalDefinition.GetDocumentationCommentId() ?? "")
               ? current
               : null;
         }
      }

      return null;
   }

   /// <summary>
   /// The documentation IDs of the generic types from outside the solution whose Equals override compares references, not
   /// the values they hold.
   /// </summary>
   private static readonly HashSet<string> ReferenceEqualTypes =
   [
      "T:System.ArraySegment`1",
      "T:System.Memory`1",
      "T:System.ReadOnlyMemory`1",
      "T:System.Collections.Immutable.ImmutableArray`1",
   ];

   /// <summary>
   /// Returns the types of the members that the generated ToString of the record, or of a record derived from it, prints,
   /// or nothing for a type that is not a record.
   /// </summary>
   private IEnumerable<ITypeSymbol> GetGeneratedPrintedTypes(INamedTypeSymbol type)
   {
      if (!type.IsRecord)
         yield break;

      var derived = SymbolKey(type.OriginalDefinition) is { } recordKey ? _derivedRecords.GetValueOrDefault(recordKey) ?? [] : [];
      foreach (var record in derived.Prepend(type).Where(HasGeneratedToString))
      {
         foreach (var printed in GetPrintedByPrintMembers(record))
         {
            if (printed is IPropertySymbol { Type: var propertyType })
               yield return propertyType;
            else if (printed is IFieldSymbol { Type: var fieldType })
               yield return fieldType;
         }
      }
   }

   /// <summary>
   /// Returns the types of the values that a ToString call on a value of the type calls ToString on: the type, and the
   /// printed members of each record whose generated ToString the call runs, at any depth.
   /// </summary>
   /// <remarks>
   /// A record's generated ToString calls ToString on each value that it prints, see RuntimeFormattingTests, so each
   /// such call counts by the type of its own value, see <see cref="RunsToStringOfSourceType"/>. The search stops at a
   /// type that is not of <see cref="RunsToStringOfSourceType"/>, because a call on it counts as a format, which covers
   /// the values it holds.
   /// </remarks>
   private IEnumerable<ITypeSymbol> GetToStringCallTypes(ITypeSymbol receiver)
   {
      var visited = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
      var pending = new Stack<ITypeSymbol>([receiver]);
      while (pending.TryPop(out var current))
      {
         if (!visited.Add(current))
            continue;

         yield return current;
         if (!RunsToStringOfSourceType(current))
            continue;

         IEnumerable<ITypeSymbol> next = current switch
         {
            ITypeParameterSymbol parameter => parameter.ConstraintTypes,
            INamedTypeSymbol named => GetGeneratedPrintedTypes(named),
            _ => [],
         };
         foreach (var type in next)
            pending.Push(type);
      }
   }

   /// <summary>
   /// Returns the key that the formats of a value of the type parameter have before
   /// <see cref="ResolveTypeParameterKeys"/>, or null when its method or type has no documentation ID.
   /// </summary>
   private static string? FormatTypeParameterKey(ITypeParameterSymbol parameter)
   {
      var definition = (parameter.ReducedFrom ?? parameter).OriginalDefinition;
      var owner = definition.DeclaringMethod ?? (ISymbol?)definition.DeclaringType;
      return owner is not null && SymbolKey(owner) is { } key ? $"{TypeParameterKeyPrefix}{key}`{definition.Ordinal}" : null;
   }

   /// <summary>
   /// Returns the type arguments that the operation supplies for the type parameters of generic methods and types in
   /// source: those of a called or referenced method, and those of the type, and its containing types, of a called,
   /// referenced or created member.
   /// </summary>
   private static IEnumerable<(ITypeParameterSymbol Parameter, ITypeSymbol Argument)> GetTypeArgumentSupplies(IOperation operation)
   {
      var (method, type) = operation switch
      {
         IInvocationOperation invocation => (invocation.TargetMethod, invocation.TargetMethod.ContainingType),
         IMethodReferenceOperation reference => (reference.Method, reference.Method.ContainingType),
         IMemberReferenceOperation reference => ((IMethodSymbol?)null, reference.Member.ContainingType),
         IObjectCreationOperation { Type: INamedTypeSymbol created } => (null, created),
         _ => (null, null),
      };

      IEnumerable<(ITypeParameterSymbol Parameter, ITypeSymbol Argument)> supplies = method is null ? [] : method.TypeParameters.Zip(method.TypeArguments);
      for (var current = type; current is not null; current = current.ContainingType)
         supplies = supplies.Concat(current.TypeParameters.Zip(current.TypeArguments));

      return supplies.Where(supply =>
         !SymbolEqualityComparer.Default.Equals(supply.Parameter, supply.Argument)
         && supply.Parameter.OriginalDefinition.Locations.Any(location => location.IsInSource));
   }

   /// <summary>
   /// Returns the pairs of type parameters in source through which the type's code and the code of its base types,
   /// interfaces and the generic methods it overrides or implements hand values to each other, and the type arguments
   /// that the type supplies to its base types and interfaces.
   /// </summary>
   /// <remarks>
   /// Code that calls a member of a base type or interface reaches the type's code when the type derives from it or
   /// implements it, as a decorator registered as an open generic type does. The base type's code runs on the values of
   /// the type too.
   /// </remarks>
   private static IEnumerable<(ITypeParameterSymbol Parameter, ITypeSymbol Argument)> GetInheritedTypeArgumentSupplies(INamedTypeSymbol type)
   {
      var supertypes = new List<INamedTypeSymbol>(type.AllInterfaces);
      for (var current = type.BaseType; current is not null; current = current.BaseType)
         supertypes.Add(current);

      foreach (var supertype in supertypes.Where(supertype => supertype.OriginalDefinition.Locations.Any(location => location.IsInSource)))
      {
         foreach (var (parameter, argument) in supertype.OriginalDefinition.TypeParameters.Zip(supertype.TypeArguments))
         {
            yield return (parameter, argument);
            if (argument is ITypeParameterSymbol handedOn)
               yield return (handedOn, parameter);
         }
      }

      foreach (var method in type.GetMembers().OfType<IMethodSymbol>().Where(method => method.TypeParameters.Length > 0))
      {
         IEnumerable<IMethodSymbol> dispatched = [.. method.ExplicitInterfaceImplementations];
         if (method.OverriddenMethod is { } overridden)
            dispatched = dispatched.Append(overridden);

         dispatched = dispatched.Concat(type.AllInterfaces
            .SelectMany(implemented => implemented.GetMembers(method.Name).OfType<IMethodSymbol>())
            .Where(member => SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(member), method)));

         foreach (var baseMethod in dispatched.Select(baseMethod => baseMethod.OriginalDefinition).Where(baseMethod => baseMethod.TypeParameters.Length == method.TypeParameters.Length))
         {
            foreach (var (parameter, baseParameter) in method.TypeParameters.Zip(baseMethod.TypeParameters))
            {
               yield return (parameter, baseParameter);
               yield return (baseParameter, parameter);
            }
         }
      }
   }

   /// <summary>
   /// Adds the values that each type parameter key of the index holds to the keys of the types that code supplies for
   /// the type parameter, and removes the type parameter keys.
   /// </summary>
   /// <param name="index">The values by key, as <see cref="SiteIndex.Formats"/> holds them.</param>
   /// <param name="supplied">The keys of the type arguments that code supplies for each type parameter, by the type
   /// parameter's key, found as the index's keys are.</param>
   /// <param name="kept">The keys that the index keeps, such as those of <see cref="GetFormatterKeysAsync"/>.</param>
   private static void ResolveTypeParameterKeys<TValue>(
      Dictionary<string, List<TValue>> index, Dictionary<string, HashSet<string>> supplied, HashSet<string> kept)
   {
      foreach (var (parameterKey, values) in index.Where(entry => entry.Key.StartsWith(TypeParameterKeyPrefix, StringComparison.Ordinal)).ToList())
      {
         index.Remove(parameterKey);
         var visited = new HashSet<string>(StringComparer.Ordinal) { parameterKey };
         var pending = new Queue<string>([parameterKey]);
         while (pending.TryDequeue(out var current))
         {
            foreach (var key in supplied.GetValueOrDefault(current) ?? [])
            {
               if (!visited.Add(key))
                  continue;

               if (key.StartsWith(TypeParameterKeyPrefix, StringComparison.Ordinal))
                  pending.Enqueue(key);
               else if (kept.Contains(key))
               {
                  if (!index.TryGetValue(key, out var held))
                     index[key] = held = [];
                  held.AddRange(values);
               }
            }
         }
      }
   }
}
