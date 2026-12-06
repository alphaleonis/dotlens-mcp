using System.ComponentModel;
using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using ModelContextProtocol.Server;
namespace DotLens.Tools.Intelligence;

[McpServerToolType]
[DotLensWorkerTool]
public class AnalyzeMethodTool
{
   private static readonly string[] SuggestedNextTools = ["get_method_source for full source code"];

   private readonly IReadOnlyWorkspace _workspaceManager;
   private readonly SymbolLookupService _symbolLookup;

   public AnalyzeMethodTool(IReadOnlyWorkspace workspaceManager, SymbolLookupService symbolLookup)
   {
      _workspaceManager = workspaceManager;
      _symbolLookup = symbolLookup;
   }

   [McpServerTool(Name = "analyze_method", ReadOnly = true, OpenWorld = false)]
   [Description("""
      Get comprehensive method analysis in ONE CALL: signature + callers + outgoing calls + location.
      Outgoing calls are those that get_outgoing_calls lists, one entry per call, with its kind.
      A method group, a method handed over as a delegate or function pointer, has an entry of kind methodGroup.
      A call, method group or call that the compiler inserts also has an entry of its own kind, with `through` naming the member it binds to, for each member in the solution that the bound member overrides or implements, each override or implementation of it, abstract ones included, and each other member that such an override or implementation in the solution overrides or implements, so the entries match where find_callers lists the call. A Dispose or DisposeAsync that the compiler calls on a class through an interface also has an entry, through the interface member, for each re-implementation of that member in a derived class. A call through base has only the entry of the member it names, and a call of a member that only hides another has none for that other.
      The entries under the overrides and implementations of bound members come after all others, so maxOutgoingCalls cuts them first.
      """)]
   public async Task<ToolResult<AnalyzeMethodResponse>> AnalyzeMethodAsync(
      [Description("Method to analyze.")] SymbolLookup target,
      [Description("Which call relationships to include in the analysis.")]
      IncludeCalls includeCalls = IncludeCalls.Incoming,
      [Description("Response detail level.")]
      ToolResultVerbosity verbosity = ToolResultVerbosity.Compact,
      [Description("Max incoming calls to return.")]
      [PositiveInteger]
      int maxIncomingCalls = 20,
      [Description("Max outgoing calls to return.")]
      [PositiveInteger]
      int maxOutgoingCalls = 50,
      CancellationToken cancellationToken = default)
   {
      var lookupResult = await _symbolLookup.FindSingleAsync<IMethodSymbol>(
         target,
         LookupFilters.CallableMethod,
         cancellationToken);

      var method = lookupResult.Symbol;
      var containingType = method.ContainingType;

      var location = method.Locations.FirstOrDefault(l => l.IsInSource);
      var lineSpan = location?.GetLineSpan();

      int? callerCount = null;
      List<CallerLocationInfo>? callers = null;
      if (includeCalls is IncludeCalls.Incoming or IncludeCalls.Both)
      {
         (callerCount, callers) = await GetCallersAsync(method, maxIncomingCalls, verbosity, cancellationToken);
      }

      int? outgoingCallCount = null;
      List<OutgoingCallInfo>? outgoingCalls = null;
      if (includeCalls is IncludeCalls.Outgoing or IncludeCalls.Both)
      {
         (outgoingCallCount, outgoingCalls) = await GetOutgoingCallsAsync(method, maxOutgoingCalls, verbosity, cancellationToken);
      }

      return ToolResult.Create(
         new AnalyzeMethodResponse
         {
            TypeName = containingType?.ToDisplayString() ?? "(global)",
            MethodName = method.Name,
            Signature = RoslynDisplayFormats.ToDeclarationString(method, RoslynDisplayFormats.MethodSignatureCompact),
            Location = lineSpan.ToSymbolLocation(_workspaceManager.FormatPath),
            CallerCount = callerCount,
            Callers = callers,
            OutgoingCallCount = outgoingCallCount,
            OutgoingCalls = outgoingCalls
         },
         SuggestedNextTools);
   }

   private async Task<(int count, List<CallerLocationInfo>? callers)> GetCallersAsync(
      IMethodSymbol method,
      int maxIncomingCalls,
      ToolResultVerbosity verbosity,
      CancellationToken cancellationToken)
   {
      var solution = _workspaceManager.EnsureSolutionLoaded();
      var allLocations = new List<SourceReference>();
      foreach (var reference in await ReferenceSearch.FindReferencesAsync(method, solution, cancellationToken))
      {
         if (await ReferenceSearch.CountsAsCallAsync(method, reference.Definition, reference.Location, cancellationToken)
            && !await ReferenceSearch.IsAtLoopByIndexAsync(reference.Document, reference.Location, reference.Definition, cancellationToken))
            allLocations.Add(reference);
      }

      var count = allLocations.Count;

      if (verbosity == ToolResultVerbosity.Summary)
      {
         return (count, null);
      }

      var callers = new List<CallerLocationInfo>();
      foreach (var loc in allLocations.Take(maxIncomingCalls))
      {
         if (loc.Location.SourceTree == null)
            continue;

         var lineSpan = loc.Location.GetLineSpan();
         var text = loc.Location.SourceTree.GetText(cancellationToken);
         var lineText = text.Lines[lineSpan.StartLinePosition.Line].ToString().Trim();

         callers.Add(new CallerLocationInfo
         {
            FilePath = _workspaceManager.FormatPath(lineSpan.Path),
            Line = lineSpan.StartLinePosition.Line + 1,
            Column = lineSpan.StartLinePosition.Character + 1,
            LineText = lineText,
            IsGenerated = loc.Document is SourceGeneratedDocument
         });
      }

      return (count, callers);
   }

   private async Task<(int count, List<OutgoingCallInfo>? calls)> GetOutgoingCallsAsync(
      IMethodSymbol method,
      int maxOutgoingCalls,
      ToolResultVerbosity verbosity,
      CancellationToken cancellationToken)
   {
      var solution = _workspaceManager.EnsureSolutionLoaded();
      var allCalls = await OutgoingCalls.FindAsync(method, solution, cancellationToken);

      if (verbosity == ToolResultVerbosity.Summary)
      {
         return (allCalls.Count, null);
      }

      var calls = new List<OutgoingCallInfo>();
      foreach (var call in allCalls.Take(maxOutgoingCalls))
      {
         calls.Add(new OutgoingCallInfo
         {
            Symbol = await RoslynHelpers.CreateSymbolResponseAsync(
               call.Callee, verbosity, solution, _workspaceManager.SolutionPath, _workspaceManager.UseAbsolutePaths, cancellationToken),
            CallSite = call.Location.GetLineSpan().ToSymbolLocation(_workspaceManager.FormatPath),
            Kind = call.Kind,
            Through = call.Through is { } through
               ? await RoslynHelpers.CreateSymbolResponseAsync(
                  through, verbosity, solution, _workspaceManager.SolutionPath, _workspaceManager.UseAbsolutePaths, cancellationToken)
               : null,
         });
      }

      return (allCalls.Count, calls);
   }
}

/// <summary>
/// Result for AnalyzeMethodTool.
/// </summary>
public record AnalyzeMethodResponse
{
   [Description("Fully qualified name of the containing type.")]
   public required string TypeName { get; init; }

   public required string MethodName { get; init; }

   [Description("Full method signature including modifiers, return type, and parameters.")]
   public required string Signature { get; init; }

   [Description("Source location of the method definition.")]
   public SymbolLocation? Location { get; init; }

   [Description("Total caller count (useful when Callers list is truncated or null in Summary mode).")]
   public int? CallerCount { get; init; }

   [Description("Call sites where this method is invoked. Null when verbosity is Summary.")]
   public IReadOnlyList<CallerLocationInfo>? Callers { get; init; }

   [Description("Total outgoing call count (useful when OutgoingCalls list is truncated or null in Summary mode).")]
   public int? OutgoingCallCount { get; init; }

   [Description("Each call that this method makes, with its site and kind: in source order, then the entries under overrides and implementations. Null when verbosity is Summary.")]
   public IReadOnlyList<OutgoingCallInfo>? OutgoingCalls { get; init; }
}

/// <summary>
/// Information about an outgoing call from a method, including the call site location.
/// </summary>
public record OutgoingCallInfo
{
   [Description("The symbol being called (method, property, constructor, etc.).")]
   public required SymbolResponse Symbol { get; init; }

   [Description("Location within the calling method where the call is made.")]
   public required SymbolLocation CallSite { get; init; }

   [Description("How the method makes the call.")]
   public required OutgoingCallKind Kind { get; init; }

   [Description("""
      The member that the call binds to when it is not this one: a member that this one overrides or implements, an
      override or implementation of this one, or a member that shares one of its overrides or implementations. Absent
      for a direct call.
      """)]
   public SymbolResponse? Through { get; init; }
}

/// <summary>
/// Specifies which call relationships to include in method analysis.
/// </summary>
public enum IncludeCalls
{
   /// <summary>No call analysis - only signature and location.</summary>
   None,
   /// <summary>Include incoming calls (who calls this method).</summary>
   Incoming,
   /// <summary>Include outgoing calls (what this method calls).</summary>
   Outgoing,
   /// <summary>Include both incoming and outgoing calls.</summary>
   Both
}
