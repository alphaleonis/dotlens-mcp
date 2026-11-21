using System.ComponentModel;
using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using ModelContextProtocol.Server;
namespace DotLens.Tools.Intelligence;

#region Response Types

/// <summary>
/// Response for GetOutgoingCallsTool.
/// </summary>
public record OutgoingCallsResponse
{
   public required string MethodName { get; init; }
   public string? ContainingType { get; init; }
   public required int OutgoingCallCount { get; init; }
   /// <summary>List of outgoing calls as SymbolResponse. Null when verbosity is Summary.</summary>
   public IReadOnlyList<SymbolResponse>? OutgoingCalls { get; init; }
}

#endregion

[McpServerToolType]
[DotLensWorkerTool]
public class GetOutgoingCallsTool
{
   private readonly IReadOnlyWorkspace _workspace;
   private readonly SymbolLookupService _symbolLookup;

   public GetOutgoingCallsTool(IReadOnlyWorkspace workspace, SymbolLookupService symbolLookup)
   {
      _workspace = workspace;
      _symbolLookup = symbolLookup;
   }

   [McpServerTool(Name = "get_outgoing_calls", ReadOnly = true, Idempotent = true, OpenWorld = false)]
   [Description("""
      Get the methods, constructors, properties, events and indexers that a method calls explicitly: invocations, object creations, and qualified member and element accesses.
      Not listed: property reads without a qualifier or through ?., constructor initializers, and calls the compiler inserts, such as foreach, using, await, deconstruction, operators, conversions and spreads.
      """)]
   public async Task<ToolResult<OutgoingCallsResponse>> GetOutgoingCallsAsync(
      [Description("Method to analyze.")] SymbolLookup target,
      [Description("Response detail level.")]
      ToolResultVerbosity verbosity = ToolResultVerbosity.Compact,
      [Description("Maximum number of outgoing calls to return.")]
      [PositiveInteger]
      int maxResults = 100,
      CancellationToken cancellationToken = default)
   {
      // Find the method using SymbolLookupService
      SourceSymbolResult<IMethodSymbol> lookupResult;

      if (target is LookupByPosition positionLookup)
      {
         // For position-based lookup, find the enclosing method (position may be inside method body)
         lookupResult = await _symbolLookup.FindEnclosingSymbolAsync<IMethodSymbol>(positionLookup, cancellationToken);
      }
      else
      {
         // For name-based lookup, find the method directly
         lookupResult = await _symbolLookup.FindSingleSourceSymbolAsync<IMethodSymbol>(target, cancellationToken);
      }

      var methodSymbol = lookupResult.Symbol;
      var solution = _workspace.EnsureSolutionLoaded();

      // Delegate to shared helper for outgoing call collection
      // Pass int.MaxValue to get all calls, we'll apply maxResults after
      var distinctSymbols = await IntelligenceHelpers.GetOutgoingCallsForMethodAsync(
         methodSymbol, solution, int.MaxValue, cancellationToken);

      var totalCount = distinctSymbols.Count;

      // Apply maxResults limit and convert to SymbolResponse
      var distinctCalls = new List<SymbolResponse>();
      foreach (var s in distinctSymbols.Take(maxResults))
         distinctCalls.Add(await RoslynHelpers.CreateSymbolResponseAsync(s, verbosity, solution, _workspace.SolutionPath, _workspace.UseAbsolutePaths, cancellationToken));

      // Build context-aware suggestions
      var suggestions = new List<string>
      {
         $"find_callers to see who calls {methodSymbol.Name}",
         $"get_method_source to see the full implementation"
      };
      var containingType = methodSymbol.ContainingType is { } type ? RoslynHelpers.GetName(type) : null;
      if (containingType != null)
         suggestions.Add($"get_type_members for {containingType}");

      return ToolResult.Create(
         new OutgoingCallsResponse
         {
            MethodName = methodSymbol.Name,
            ContainingType = containingType,
            OutgoingCallCount = totalCount,
            OutgoingCalls = verbosity == ToolResultVerbosity.Summary ? null : distinctCalls
         },
         suggestedNextTools: suggestions.ToArray(),
         totalCount: totalCount,
         returnedCount: verbosity == ToolResultVerbosity.Summary ? 0 : distinctCalls.Count);
   }
}
