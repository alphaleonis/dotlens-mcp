using System.ComponentModel;
using DotLens.Infrastructure;
using DotLens.Tools.Shared;

namespace DotLens.Tools.Editing;

#region Response Types

public record EditDiagnosticsResult
{
   [Description("Number of error-level diagnostics.")]
   public required int ErrorCount { get; init; }

   [Description("Number of warning-level diagnostics.")]
   public required int WarningCount { get; init; }

   [Description("Diagnostics found in the file after editing.")]
   public required IReadOnlyList<DiagnosticEntry> Diagnostics { get; init; }
}

#endregion

internal static class EditingHelpers
{
   /// <summary>
   /// Returns the diagnostics of the document's file in every project that compiles it, merged by
   /// <see cref="DiagnosticMerge.Merge"/>, without hidden diagnostics.
   /// </summary>
   /// <remarks>
   /// The counts take in every merged diagnostic, and <paramref name="maxDiagnostics"/> caps only the list.
   /// </remarks>
   public static async Task<EditDiagnosticsResult> GetFileDiagnosticsAsync(
      Document document,
      IReadOnlyWorkspace workspace,
      int maxDiagnostics,
      CancellationToken cancellationToken)
   {
      var solution = document.Project.Solution;
      var copies = document.FilePath is { } filePath ? DiagnosticMerge.GetDocumentsWithFilePath(solution, filePath) : [document];
      var reported = new List<ReportedDiagnostic>();
      var projectsRead = new HashSet<ProjectId>();
      foreach (var copy in copies)
      {
         cancellationToken.ThrowIfCancellationRequested();
         projectsRead.Add(copy.Project.Id);

         var semanticModel = await copy.GetSemanticModelAsync(cancellationToken);
         if (semanticModel is null)
            continue;

         reported.AddRange(semanticModel.GetDiagnostics(cancellationToken: cancellationToken)
            .Where(d => d.Severity != DiagnosticSeverity.Hidden)
            .Select(d => new ReportedDiagnostic(d, copy.Project)));
      }

      int errorCount = 0;
      int warningCount = 0;
      var entries = new List<DiagnosticEntry>();

      foreach (var merged in DiagnosticMerge.Merge(solution, reported, projectsRead))
      {
         var d = merged.Diagnostic;
         if (d.Severity == DiagnosticSeverity.Error)
            errorCount++;
         else if (d.Severity == DiagnosticSeverity.Warning)
            warningCount++;

         if (entries.Count < maxDiagnostics)
         {
            entries.Add(new DiagnosticEntry
            {
               Id = d.Id,
               Severity = d.Severity.ToDtoSeverity(),
               Message = merged.Message,
               Location = d.Location.GetLineSpan().ToSourceSpan(workspace.FormatPath),
               Projects = DiagnosticMerge.ReportingProjectsUnlessAll(solution, merged, projectsRead)
            });
         }
      }

      return new EditDiagnosticsResult
      {
         ErrorCount = errorCount,
         WarningCount = warningCount,
         Diagnostics = entries
      };
   }
}
