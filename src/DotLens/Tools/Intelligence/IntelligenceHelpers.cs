using System.ComponentModel;
using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Refactoring;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotLens.Tools.Intelligence;

/// <summary>
/// Shared helper methods for intelligence tools.
/// </summary>
internal static class IntelligenceHelpers
{
   public static bool IsBaseType(ITypeSymbol derived, ITypeSymbol potentialBase)
   {
      var current = derived.BaseType;
      while (current != null)
      {
         if (SymbolEqualityComparer.Default.Equals(current, potentialBase))
            return true;
         current = current.BaseType;
      }
      return false;
   }

   public static string GetConversionKind(Conversion conversion)
   {
      if (conversion.IsIdentity)
         return "Identity";
      if (conversion.IsImplicit && conversion.IsReference)
         return "ImplicitReference";
      if (conversion.IsImplicit && conversion.IsBoxing)
         return "Boxing";
      if (conversion.IsImplicit && conversion.IsNumeric)
         return "ImplicitNumeric";
      if (conversion.IsExplicit && conversion.IsUnboxing)
         return "Unboxing";
      if (conversion.IsExplicit && conversion.IsNumeric)
         return "ExplicitNumeric";
      if (conversion.IsExplicit)
         return "Explicit";
      if (conversion.IsImplicit)
         return "Implicit";
      return "None";
   }

   public static async Task<(bool IsSafe, string? BreakingChangeReason, List<string> Suggestions)> AnalyzeImpactAsync(
      SymbolLookupResult<ISymbol> target, ChangeType changeType, string? newValue, int referenceCount, Solution solution, CancellationToken cancellationToken)
   {
      var symbol = target.Symbol;
      var suggestions = new List<string>();

      switch (changeType)
      {
         case ChangeType.Rename:
            // A rename that rename_symbol refuses is unsafe, with rename_symbol's message as the reason.
            var members = new RenameMembers(symbol, solution);
            if (await RenameRefusal.FindAsync(target, members, solution, cancellationToken) is { } refusal)
               return (false, refusal, suggestions);

            // Without a valid new name, any other name shows whether a generator keeps the old one.
            var newName = newValue is not null && SyntaxFacts.IsValidIdentifier(newValue) ? newValue : $"{symbol.Name}_{Guid.NewGuid():N}";
            try
            {
               if (await RenameRefusal.FindKeptByGeneratorAsync(symbol, newName, members, solution, () => RenameSymbolTool.RenameAsync(solution, symbol, newName, cancellationToken), cancellationToken) is { } kept)
                  return (false, kept, suggestions);
            }
            catch (ToolException exception)
            {
               // Only the rename throws a ToolException here, and rename_symbol fails with it.
               return (false, exception.Message, suggestions);
            }

            suggestions.Add("Use rename_symbol for safe cross-solution rename");
            return (true, null, suggestions);

         case ChangeType.ChangeType:
            if (referenceCount > 0)
            {
               suggestions.Add("Review all call sites for type compatibility");
               return (false, "Changing type may break existing callers", suggestions);
            }
            return (true, null, suggestions);

         case ChangeType.AddParameter:
            if (referenceCount > 0)
            {
               suggestions.Add("Add default value to maintain backward compatibility");
               suggestions.Add("Or update all call sites");
               return (false, "Adding required parameter breaks existing callers", suggestions);
            }
            return (true, null, suggestions);

         case ChangeType.RemoveParameter:
            if (referenceCount > 0)
            {
               suggestions.Add("Update all call sites to remove the argument");
               return (false, "Removing parameter breaks existing callers", suggestions);
            }
            return (true, null, suggestions);

         case ChangeType.ChangeAccessibility:
            if (referenceCount > 0 && symbol.DeclaredAccessibility == Accessibility.Public)
            {
               suggestions.Add("Review all call sites for accessibility compatibility");
               return (false, "Reducing accessibility may break external callers", suggestions);
            }
            return (true, null, suggestions);

         case ChangeType.Delete:
            if (referenceCount > 0)
            {
               suggestions.Add("Remove or update all references first");
               return (false, $"Symbol has {referenceCount} references", suggestions);
            }
            return (true, null, suggestions);

         default:
            suggestions.Add("Review impact manually");
            return (true, null, suggestions);
      }
   }
}
