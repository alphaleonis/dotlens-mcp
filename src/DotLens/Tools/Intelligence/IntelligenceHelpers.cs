using System.ComponentModel;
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

   public static (bool IsSafe, string? BreakingChangeReason, List<string> Suggestions) AnalyzeImpact(
      ISymbol symbol, ChangeType changeType, string? newValue, int referenceCount)
   {
      var suggestions = new List<string>();

      switch (changeType)
      {
         case ChangeType.Rename:
            if (symbol is INamedTypeSymbol { IsExtension: true })
            {
               suggestions.Add("Rename the block's receiver parameter or its members instead");
               return (false, "An extension block has no name to rename", suggestions);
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
