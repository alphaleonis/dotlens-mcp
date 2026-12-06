using System.ComponentModel;
using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using ModelContextProtocol.Server;
namespace DotLens.Tools.Navigation;

#region Response Types

/// <summary>
/// Result from FindCallers.
/// </summary>
public record FindCallersResponse
{
   /// <summary>The method, property or event being queried.</summary>
   public required SymbolResponse Symbol { get; init; }

   /// <summary>Total number of call sites found.</summary>
   public required int TotalCallers { get; init; }

   /// <summary>List of call sites (null at summary verbosity).</summary>
   public IReadOnlyList<CallerInfo>? Callers { get; init; }
}

/// <summary>
/// Info about a call site.
/// </summary>
public record CallerInfo
{
   [Description("The method, property, field or event that holds the call. Absent for a call in top-level statements.")]
   public SymbolResponse? CallingSymbol { get; init; }

   /// <summary>Location of the call within the calling symbol.</summary>
   public required CallerLocationInfo Location { get; init; }

   [Description("""
      The member that the call binds to when it is not the queried symbol: a member that the symbol overrides or
      implements, an override or implementation of the symbol, or a member that one of those also overrides or
      implements. Absent for a direct call.
      """)]
   public SymbolResponse? Through { get; init; }
}

#endregion

[McpServerToolType]
[DotLensWorkerTool]
public class FindCallersTool
{
   private readonly IReadOnlyWorkspace _workspace;
   private readonly SymbolLookupService _symbolLookup;

   public FindCallersTool(IReadOnlyWorkspace workspace, SymbolLookupService symbolLookup)
   {
      _workspace = workspace;
      _symbolLookup = symbolLookup;
   }

   [McpServerTool(Name = "find_callers", ReadOnly = true, Idempotent = true, OpenWorld = false)]
   [Description("""
      Find all methods/properties that call or reference a specific method, property or event.
      To see only the subscriptions or only the unsubscriptions of an event, ask about its `add` or `remove` accessor.
      Also lists calls through the members that the symbol overrides or implements, calls of its overrides and
      implementations, and calls of the other members that an override or implementation in the solution also overrides
      or implements, each with `through` naming the member it calls. A call through `base` counts only for the member
      it names, and a call of a member that only hides the symbol, or that the symbol only hides, does not count.
      Not found: the Add calls of a collection expression or params collection whose type is built on an anonymous type,
      when a generic method infers that type from the collection's own elements, or when its method wins overload
      resolution only on how those elements convert.
      A call that the compiler inserts, such as a foreach, using, await, pattern or collection expression, is listed like a
      written call to the member it binds to. A Dispose or DisposeAsync that it calls on a class through an interface is
      also listed under each re-implementation of that interface member in a derived class, through the interface member.
      Lists the sites without `through` first, then those with one, each group sorted by file path and then by position.
      """)]
   public async Task<ToolResult<FindCallersResponse>> FindCallersAsync(
      [Description("Method, property or event to find callers for.")] SymbolLookup target,
      [Description("Maximum number of call sites to return.")]
      [PositiveInteger]
      int maxResults = 50,
      [Description("Response detail level.")]
      ToolResultVerbosity verbosity = ToolResultVerbosity.Compact,
      CancellationToken cancellationToken = default)
   {
      var solution = _workspace.EnsureSolutionLoaded();

      var lookupResult = await _symbolLookup.FindSingleAsync<ISymbol>(
         target,
         new LookupFilter<ISymbol>(s => s is IMethodSymbol or IPropertySymbol or IEventSymbol, "a method, property or event"),
         cancellationToken);

      var symbol = lookupResult.Symbol;

      var callers = await ReferenceSearch.FindCallersAsync(symbol, solution, cancellationToken);
      var totalCallers = callers.Sum(caller => caller.Sites.Count);

      var callerList = new List<CallerInfo>();
      if (verbosity != ToolResultVerbosity.Summary)
      {
         foreach (var (callingSymbol, location, through) in OrderSites(callers))
         {
            if (callerList.Count >= maxResults)
               break;

            if (location.SourceTree == null)
               continue;

            var callerDocument = solution.GetDocument(location.SourceTree);
            if (callerDocument?.FilePath == null)
               continue;

            var lineSpan = location.GetLineSpan();
            var text = location.SourceTree.GetText(cancellationToken);
            var lineText = text.Lines[lineSpan.StartLinePosition.Line].ToString().Trim();

            callerList.Add(new CallerInfo
            {
               CallingSymbol = callingSymbol is null ? null : await CreateSymbolResponseAsync(callingSymbol, solution, verbosity, cancellationToken),
               Through = through is null ? null : await CreateSymbolResponseAsync(through, solution, verbosity, cancellationToken),
               Location = new CallerLocationInfo
               {
                  FilePath = _workspace.FormatPath(callerDocument.FilePath),
                  Line = lineSpan.StartLinePosition.Line + 1,
                  Column = lineSpan.StartLinePosition.Character + 1,
                  LineText = lineText,
                  IsGenerated = callerDocument is SourceGeneratedDocument
               }
            });
         }
      }

      // Build context-aware suggestions
      var suggestions = new List<string>
      {
         $"get_symbol_info for details about {RoslynHelpers.GetName(symbol)}",
         "find_references for all usages (not just calls)",
         "analyze_change_impact to see what would break"
      };

      if (totalCallers > maxResults)
         suggestions.Add($"find_callers with higher maxResults to see all {totalCallers} call sites");

      return ToolResult.Create(
         new FindCallersResponse
         {
            Symbol = await CreateSymbolResponseAsync(symbol, solution, verbosity, cancellationToken),
            TotalCallers = totalCallers,
            Callers = verbosity == ToolResultVerbosity.Summary ? null : callerList
         },
         suggestedNextTools: suggestions.ToArray(),
         totalCount: totalCallers,
         returnedCount: callerList.Count);
   }

   /// <summary>
   /// Returns the sites of all callers, the direct sites first and then the sites with a through member. Each group is
   /// sorted by file path and then by position in the file.
   /// </summary>
   private static IEnumerable<(ISymbol? CallingSymbol, Location Location, ISymbol? Through)> OrderSites(IEnumerable<SymbolCallers> callers) =>
      callers
         .SelectMany(caller => caller.Sites.Select(site => (caller.CallingSymbol, site.Location, site.Through)))
         .OrderBy(site => site.Through is not null)
         .ThenBy(site => site.Location.SourceTree?.FilePath, StringComparer.Ordinal)
         .ThenBy(site => site.Location.SourceSpan.Start);

   private Task<SymbolResponse> CreateSymbolResponseAsync(
      ISymbol symbol, Solution solution, ToolResultVerbosity verbosity, CancellationToken cancellationToken)
   {
      return RoslynHelpers.CreateSymbolResponseAsync(
         symbol, verbosity, solution, _workspace.SolutionPath, _workspace.UseAbsolutePaths, cancellationToken);
   }
}
