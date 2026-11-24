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
   /// <summary>The distinct callees, those the method calls first and then those reached only by dispatch, each in the order of their first call. Null when verbosity is Summary.</summary>
   public IReadOnlyList<OutgoingCalleeInfo>? OutgoingCalls { get; init; }
}

/// <summary>
/// A member that a method calls, with the kinds of its calls.
/// </summary>
public record OutgoingCalleeInfo
{
   [Description("The member being called (method, property, constructor, etc.).")]
   public required SymbolResponse Symbol { get; init; }

   [Description("The distinct ways the method calls the member.")]
   public required IReadOnlyList<OutgoingCallKind> CallKinds { get; init; }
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
      Get the members that a method calls, its lambdas and local functions included, each with the kinds of its calls.
      A call that names its callee (invocation, object creation, member or element access, constructor initializer) is listed whatever declares the callee, as the member it binds to. Unless the call is made through base, it is also listed with the same kind under each member declared in the solution that the bound member overrides or implements, directly or through other members, where find_callers lists it. When the bound member is virtual, abstract or an interface member and the call is not made through base, the call is also listed with the kind dispatch under each override or implementation declared in the solution that find_callers lists it under, abstract ones included. Callees reached only by dispatch come after the method's own callees, so maxResults cuts them first.
      A method group, a method that code hands over as a delegate or function pointer without calling it (list.Select(Parse), Func<int> f = Compute, button.Click += OnClick, &M), is listed under the same members as a call that names that method, with the kind methodGroup in place of explicit.
      A call made without naming the callee (operator, conversion, delegate invocation without Invoke, foreach, using, await, deconstruction, pattern, collection expression or initializer, spread, query, interpolated string handler, async method builder and the like) is listed under each member declared in the solution that it can run: the implementation or override to which each type that its receiver's value can have dispatches it. Through generic types or type parameters with complex constraints, this can include members that no construction reaches.
      Not listed: nameof operands, attributes, and for a constructor, field initializers and the implicit base constructor call.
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

      var callees = (await OutgoingCalls.FindAsync(methodSymbol, solution, cancellationToken))
         .GroupBy(call => call.Callee, ReferenceSearch.DeclarationComparer.Instance)
         .ToList();

      var totalCount = callees.Count;

      var distinctCalls = new List<OutgoingCalleeInfo>();
      foreach (var callee in callees.Take(maxResults))
      {
         distinctCalls.Add(new OutgoingCalleeInfo
         {
            Symbol = await RoslynHelpers.CreateSymbolResponseAsync(callee.Key, verbosity, solution, _workspace.SolutionPath, _workspace.UseAbsolutePaths, cancellationToken),
            CallKinds = [.. callee.Select(call => call.Kind).Distinct().Order()],
         });
      }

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
