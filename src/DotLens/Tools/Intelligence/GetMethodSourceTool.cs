using System.ComponentModel;
using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using ModelContextProtocol.Server;

namespace DotLens.Tools.Intelligence;

[McpServerToolType]
[DotLensWorkerTool]
public class GetMethodSourceTool
{
   private static readonly string[] SuggestedNextTools =
   [
      "analyze_method for call analysis",
      "find_callers to see usages"
   ];

   private readonly IReadOnlyWorkspace _workspace;
   private readonly SymbolLookupService _symbolLookup;

   public GetMethodSourceTool(IReadOnlyWorkspace workspace, SymbolLookupService symbolLookup)
   {
      _workspace = workspace;
      _symbolLookup = symbolLookup;
   }

   [McpServerTool(Name = "get_method_source", ReadOnly = true, OpenWorld = false)]
   [Description("""
      Get method source code. Use instead of reading entire files.
      For a primary constructor, returns the type's declaration up to its body and lists the initializers the constructor runs.
      """)]
   public async Task<ToolResult<MethodSourceResponse>> GetMethodSourceAsync(
      [Description("Target method.")] SymbolLookup target,
      [Description("Response detail level.")]
      ToolResultVerbosity verbosity = ToolResultVerbosity.Compact,
      CancellationToken cancellationToken = default)
   {
      _workspace.EnsureSolutionLoaded();

      var lookupResult = await _symbolLookup.FindSingleAsync<IMethodSymbol>(
         target,
         LookupFilters.CallableMethod,
         cancellationToken);

      var method = lookupResult.Symbol;

      var location = method.Locations.FirstOrDefault(l => l.IsInSource);
      if (location == null)
      {
         throw new ToolException(
            ErrorCodes.AnalysisFailed,
            "Method is defined in metadata, not source code",
            "This method comes from a compiled assembly. Only source methods can be retrieved.");
      }

      var syntaxRef = method.DeclaringSyntaxReferences.FirstOrDefault();
      if (syntaxRef == null)
      {
         throw new ToolException(
            ErrorCodes.AnalysisFailed,
            "Could not get method syntax");
      }

      var methodSyntax = await syntaxRef.GetSyntaxAsync(cancellationToken);
      var primaryDeclaration = method.GetPrimaryConstructorDeclaration(cancellationToken);
      var sourceCode = primaryDeclaration is null
         ? methodSyntax.ToFullString()
         : TextThrough(primaryDeclaration, HeaderEnd(primaryDeclaration));
      var initializers = primaryDeclaration is null
         ? null
         : (await GetInstanceInitializersAsync(method.ContainingType, cancellationToken))
            .Select(member => new InitializerSource
            {
               Location = member.GetLocation().GetLineSpan().ToSourceSpan(_workspace.FormatPath),
               Source = Compact(TextThrough(member, member.Span.End), verbosity)
            })
            .ToList();

      var lineSpan = location.GetLineSpan();

      return ToolResult.Create(
         new MethodSourceResponse
         {
            Location = lineSpan.ToSourceSpan(_workspace.FormatPath),
            Source = Compact(sourceCode, verbosity),
            Initializers = initializers
         },
         SuggestedNextTools);
   }

   private static string Compact(string source, ToolResultVerbosity verbosity) =>
      verbosity == ToolResultVerbosity.Full ? source : RoslynHelpers.CompactSourceOutput(source);

   /// <summary>
   /// Returns the text of <paramref name="node"/> with its leading trivia, up to <paramref name="end"/>.
   /// </summary>
   private static string TextThrough(SyntaxNode node, int end) =>
      node.SyntaxTree.GetText().ToString(TextSpan.FromBounds(node.FullSpan.Start, end));

   /// <summary>
   /// Returns the end of the part of a primary constructor's type declaration that precedes the type's body: the
   /// parameter list, the base list and the constraint clauses.
   /// </summary>
   private static int HeaderEnd(TypeDeclarationSyntax declaration) =>
      declaration.ConstraintClauses.LastOrDefault()?.Span.End
         ?? declaration.BaseList?.Span.End
         ?? declaration.ParameterList?.Span.End
         ?? declaration.Identifier.Span.End;

   /// <summary>
   /// Returns the members of <paramref name="type"/> that hold instance initializers, in the order of the type's
   /// declarations and then of the source.
   /// </summary>
   /// <remarks>
   /// A primary constructor runs all of them, because every other instance constructor of its type calls it.
   /// </remarks>
   private static async Task<List<MemberDeclarationSyntax>> GetInstanceInitializersAsync(INamedTypeSymbol type, CancellationToken cancellationToken)
   {
      var members = new List<MemberDeclarationSyntax>();
      foreach (var reference in type.DeclaringSyntaxReferences)
      {
         if (await reference.GetSyntaxAsync(cancellationToken) is not TypeDeclarationSyntax declaration)
            continue;

         members.AddRange(declaration.Members.Where(member =>
            !member.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.StaticKeyword) || modifier.IsKind(SyntaxKind.ConstKeyword))
            && member switch
            {
               BaseFieldDeclarationSyntax field => field.Declaration.Variables.Any(variable => variable.Initializer is not null),
               PropertyDeclarationSyntax property => property.Initializer is not null,
               _ => false,
            }));
      }

      return members;
   }
}

/// <summary>
/// Result containing method source code and location.
/// </summary>
public record MethodSourceResponse
{
   /// <summary>Source location for navigation and editing.</summary>
   [Description("File path and line/column range.")]
   public required SourceSpan Location { get; init; }

   /// <summary>Method source code.</summary>
   [Description("Complete method source code. For a primary constructor, the type's declaration up to its body.")]
   public required string Source { get; init; }

   /// <summary>The instance field, property and event initializers that a primary constructor runs, or null for other methods.</summary>
   [Description("For a primary constructor, the instance field, property and event initializers it runs.")]
   public IReadOnlyList<InitializerSource>? Initializers { get; init; }
}

/// <summary>
/// A member declaration whose initializer a primary constructor runs.
/// </summary>
public record InitializerSource
{
   [Description("File path and line/column range of the member declaration.")]
   public required SourceSpan Location { get; init; }

   [Description("Source code of the member declaration.")]
   public required string Source { get; init; }
}
