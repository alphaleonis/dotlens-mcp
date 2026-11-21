using Microsoft.CodeAnalysis.Operations;

namespace DotLens.Tools.Analysis;

internal sealed partial class UsageAnalysis
{
   private readonly Dictionary<INamedTypeSymbol, IReadOnlyList<ISymbol>> _printedByPrintMembers = new(SymbolEqualityComparer.Default);

   /// <summary>
   /// Returns the symbols whose code formats a record whose generated printing reads the symbol, with null for code that
   /// belongs to no symbol.
   /// </summary>
   /// <remarks>
   /// A record's generated ToString calls PrintMembers. A generated PrintMembers reads the printed members that its
   /// record declares, see <see cref="IsPrintedMember"/>, and then calls the base record's PrintMembers. A hand-written
   /// ToString ends that chain, and so does a hand-written PrintMembers, which the chain then reaches as a symbol.
   /// Code starts the printing at the sites that <see cref="GetPrintSites"/> and <see cref="GetEscapes"/> find, and a site
   /// counts for the records that <see cref="StartingTypes"/> names. Code also starts it where it formats a value that can
   /// hold an instance of the record, by the rule that a hand-written ToString follows, see
   /// <see cref="GetFormatterReferrersAsync"/>. A printed member whose type mentions a record formats that record whenever
   /// the record that declares the member prints it.
   /// </remarks>
   private async Task<IReadOnlyList<ISymbol?>> GetFormattingReferrersAsync(ISymbol symbol, CancellationToken cancellationToken)
   {
      if (!IsPrintedMember(symbol) && !IsHandWrittenPrintMembers(symbol))
         return [];

      var index = await GetSiteIndexAsync(cancellationToken);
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
               if (index.Sites.TryGetValue((RecordEntry.PrintMembers, key), out var sites))
                  referrers.AddRange(sites);
            }

            if (!HasGeneratedToString(runtime))
               continue;

            foreach (var key in GetTypeKeysWithLibraryHolders(runtime))
            {
               if (index.Formats.TryGetValue(key, out var formats))
                  referrers.AddRange(formats);

               if (index.ToStringCalls.TryGetValue(key, out var calls))
                  referrers.AddRange(calls);
            }

            foreach (var key in StartingTypes(runtime).Select(SymbolKey).OfType<string>())
            {
               if (index.Sites.TryGetValue((RecordEntry.Format, key), out var sites))
                  referrers.AddRange(sites);

               if (index.Holders.TryGetValue((RecordEntry.Format, key), out var holders))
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
   /// Returns the sites of the operation that start a record's printing, apart from its escapes.
   /// </summary>
   /// <remarks>
   /// Code formats a value where it calls ToString on it or interpolates it. A type argument of a generic method counts.
   /// </remarks>
   private static IEnumerable<RecordSite> GetPrintSites(IOperation operation) =>
      operation switch
      {
         IInterpolationOperation interpolation => Starts(RecordEntry.Format, TargetsIn(interpolation.Expression.Type)),
         IInvocationOperation invocation =>
            [.. Calls(invocation.TargetMethod, invocation.Instance), .. ThroughGenericTypes(invocation.TargetMethod.ContainingType, RecordEntry.Format)],
         IMethodReferenceOperation reference =>
            [.. Calls(reference.Method, reference.Instance), .. ThroughGenericTypes(reference.Method.ContainingType, RecordEntry.Format)],
         IMemberReferenceOperation reference => ThroughGenericTypes(reference.Member.ContainingType, RecordEntry.Format),
         IObjectCreationOperation { Type: INamedTypeSymbol created } => ThroughGenericTypes(created, RecordEntry.Format),
         _ => [],
      };

   private static List<RecordSite> Calls(IMethodSymbol method, IOperation? instance)
   {
      var sites = Starts(RecordEntry.Format, method.TypeArguments.SelectMany(TargetsIn)).ToList();
      if (instance is null)
         return sites;

      var isBase = instance.Syntax is BaseExpressionSyntax;
      if (method is { Name: WellKnownMemberNames.ObjectToString, IsStatic: false, Parameters.IsEmpty: true })
      {
         if (!isBase)
            sites.AddRange(Starts(RecordEntry.Format, TargetsIn(instance.Type)));
         // A base record's generated ToString prints this through the virtual PrintMembers.
         else if (method.IsImplicitlyDeclared)
            sites.AddRange(Prints(instance.Type));
      }
      else if (IsPrintMembers(method) && method.ContainingType is { IsRecord: true })
      {
         sites.AddRange(Prints(instance.Type));
      }

      return sites;

      static IEnumerable<RecordSite> Prints(ITypeSymbol? type) =>
         Starts(RecordEntry.PrintMembers, TargetsIn(type).OfType<INamedTypeSymbol>().Where(record => record.IsRecord));
   }
}
