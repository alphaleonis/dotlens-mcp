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
   /// <summary>The distinct pairs of callee and through, those under overrides and implementations last, each in the order of its first call. Null when verbosity is Summary.</summary>
   public IReadOnlyList<OutgoingCalleeInfo>? OutgoingCalls { get; init; }
}

/// <summary>
/// A member that a method calls, with the kinds of its calls and the member they bind to.
/// </summary>
public record OutgoingCalleeInfo
{
   [Description("The member being called (method, property, constructor, etc.).")]
   public required SymbolResponse Symbol { get; init; }

   [Description("The distinct ways the method calls the member.")]
   public required IReadOnlyList<OutgoingCallKind> CallKinds { get; init; }

   [Description("""
      The member that the calls bind to when it is not this one: a member that this one overrides or implements, an
      override or implementation of this one, or a member that shares one of its overrides or implementations. Absent
      for a direct call.
      """)]
   public SymbolResponse? Through { get; init; }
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
      A call that names its callee (invocation, object creation, member or element access, constructor initializer) is listed whatever declares the callee, as the member it binds to. It is also listed, with the same kind and with `through` naming the bound member, under each member declared in the solution that the bound member overrides or implements, each override or implementation of it, abstract ones included, and each other member that such an override or implementation in the solution overrides or implements, so a method lists X exactly where find_callers on X lists the call. A call through base is listed only under the member it names, and a call of a member that only hides another is not listed under that other.
      An entry is one callee with one `through`, so a callee that the method calls both directly and through another member has an entry for each. Entries come in the order of their first call, those under the overrides and implementations of bound members last, so maxResults cuts those first.
      A method group, a method that code hands over as a delegate or function pointer without calling it (list.Select(Parse), Func<int> f = Compute, button.Click += OnClick, &M), is listed under the same members as a call that names that method, with the kind methodGroup in place of explicit.
      A call made without naming the callee (operator, conversion, delegate invocation without Invoke, foreach, using, await, deconstruction, pattern, collection expression or initializer, spread, query, interpolated string handler, async method builder and the like) is listed by the same rule as a call that names the member the compiler binds it to, with the kind of its construct. A Dispose or DisposeAsync that the compiler calls on a class through an interface is also listed under each re-implementation of that interface member in a derived class, with `through` naming the interface member.
      A constructor without base(...), this(...) or base arguments, an implicitly declared one included, lists the base constructor that it calls with the kind baseConstructor, unless that is object's constructor.
      Not listed: nameof operands, attributes, and for a constructor, field initializers.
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
         .GroupBy(call => (call.Callee, call.Through), CalleeAndThroughComparer.Instance)
         .ToList();

      var totalCount = callees.Count;

      var distinctCalls = new List<OutgoingCalleeInfo>();
      foreach (var callee in callees.Take(maxResults))
      {
         distinctCalls.Add(new OutgoingCalleeInfo
         {
            Symbol = await RoslynHelpers.CreateSymbolResponseAsync(callee.Key.Callee, verbosity, solution, _workspace.SolutionPath, _workspace.UseAbsolutePaths, cancellationToken),
            CallKinds = [.. callee.Select(call => call.Kind).Distinct().Order()],
            Through = callee.Key.Through is { } through
               ? await RoslynHelpers.CreateSymbolResponseAsync(through, verbosity, solution, _workspace.SolutionPath, _workspace.UseAbsolutePaths, cancellationToken)
               : null,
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

   /// <summary>
   /// Compares pairs of callee and through by declaration, see <see cref="ReferenceSearch.DeclarationComparer"/>.
   /// </summary>
   private sealed class CalleeAndThroughComparer : IEqualityComparer<(ISymbol Callee, ISymbol? Through)>
   {
      public static readonly CalleeAndThroughComparer Instance = new();

      public bool Equals((ISymbol Callee, ISymbol? Through) first, (ISymbol Callee, ISymbol? Through) second) =>
         ReferenceSearch.DeclarationComparer.Instance.Equals(first.Callee, second.Callee)
         && ReferenceSearch.DeclarationComparer.Instance.Equals(first.Through, second.Through);

      public int GetHashCode((ISymbol Callee, ISymbol? Through) key) => HashCode.Combine(
         ReferenceSearch.DeclarationComparer.Instance.GetHashCode(key.Callee),
         key.Through is null ? 0 : ReferenceSearch.DeclarationComparer.Instance.GetHashCode(key.Through));
   }
}
