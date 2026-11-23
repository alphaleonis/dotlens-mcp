using DotLens.Infrastructure;
using DotLens.Tools.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Runs <see cref="UsageAnalysis"/> on one source file, compiled as a library with nullable checks, dynamic support and
/// System.Collections.Immutable.
/// </summary>
internal static class UsageAnalysisSource
{
   private static CancellationToken CT => TestContext.Current.CancellationToken;

   /// <summary>
   /// Returns whether the analysis counts the only member of the type that has the name as used.
   /// </summary>
   public static async Task<bool> IsUsedAsync(string source, string typeName, string memberName)
   {
      var (solution, compilation) = await CompileAsync(source);
      var type = compilation.GetTypeByMetadataName(typeName) ?? throw new InvalidOperationException($"{typeName} resolves");

      var usage = new UsageAnalysis(solution, new FrameworkEntryPoints(null));
      return await usage.IsUsedAsync(type.GetMembers(memberName).Single(), CT);
   }

   /// <summary>
   /// Returns the referrers that formats give the only member of the type that has the name, see
   /// UsageAnalysis.GetFormatterReferrersAsync, each as its display string.
   /// </summary>
   public static async Task<List<string>> GetFormatterReferrersAsync(string source, string typeName, string memberName)
   {
      var (solution, compilation) = await CompileAsync(source);
      var type = compilation.GetTypeByMetadataName(typeName) ?? throw new InvalidOperationException($"{typeName} resolves");

      var usage = new UsageAnalysis(solution, new FrameworkEntryPoints(null));
      var referrers = await usage.GetFormatterReferrersAsync(type.GetMembers(memberName).Single(), CT);
      return [.. referrers.Select(referrer => referrer?.ToDisplayString() ?? "(no symbol)")];
   }

   /// <summary>
   /// Returns the referrers that comparisons and hashes give the only member of the type that has the name, see
   /// UsageAnalysis.GetEqualityReferrersAsync, each as its display string.
   /// </summary>
   public static async Task<List<string>> GetEqualityReferrersAsync(string source, string typeName, string memberName)
   {
      var (solution, compilation) = await CompileAsync(source);
      var type = compilation.GetTypeByMetadataName(typeName) ?? throw new InvalidOperationException($"{typeName} resolves");

      var usage = new UsageAnalysis(solution, new FrameworkEntryPoints(null));
      var referrers = await usage.GetEqualityReferrersAsync(type.GetMembers(memberName).Single(), CT);
      return [.. referrers.Select(referrer => referrer?.ToDisplayString() ?? "(no symbol)")];
   }

   /// <summary>
   /// Returns the named types and those of their members that the analysis counts as unused, each type as its name and
   /// each member as its type's name and its own name joined by a dot.
   /// </summary>
   /// <remarks>
   /// The members are those that find_unused_code can report: explicitly declared fields, properties, events, ordinary
   /// methods and explicit interface implementations, without overrides and virtual members.
   /// </remarks>
   public static async Task<List<string>> FindUnusedAsync(string source, params string[] typeNames)
   {
      var (solution, compilation) = await CompileAsync(source);
      var usage = new UsageAnalysis(solution, new FrameworkEntryPoints(null));
      var unused = new List<string>();
      foreach (var typeName in typeNames)
      {
         var type = compilation.GetTypeByMetadataName(typeName) ?? throw new InvalidOperationException($"{typeName} resolves");
         if (!await usage.IsUsedAsync(type, CT))
            unused.Add(type.Name);

         foreach (var member in type.GetMembers().Where(IsReportable))
         {
            if (!await usage.IsUsedAsync(member, CT))
               unused.Add($"{type.Name}.{member.Name}");
         }
      }

      return unused;
   }

   private static bool IsReportable(ISymbol member) =>
      RoslynHelpers.IsExplicitSourceSymbol(member)
      && member switch
      {
         IMethodSymbol method => method is { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation, IsOverride: false, IsVirtual: false },
         IPropertySymbol or IFieldSymbol or IEventSymbol => true,
         _ => false,
      };

   private static async Task<(Solution Solution, Compilation Compilation)> CompileAsync(string source)
   {
      var workspace = new AdhocWorkspace();
      var projectId = ProjectId.CreateNewId();
      var solution = workspace.CurrentSolution
         .AddProject(ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            "Usage",
            "Usage",
            LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
               .WithNullableContextOptions(NullableContextOptions.Enable),
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
            metadataReferences:
            [
               .. TestHelpers.CoreReferences,
               MetadataReference.CreateFromFile(typeof(Microsoft.CSharp.RuntimeBinder.Binder).Assembly.Location),
               MetadataReference.CreateFromFile(typeof(System.Runtime.CompilerServices.DynamicAttribute).Assembly.Location),
               MetadataReference.CreateFromFile(typeof(System.Collections.Immutable.ImmutableArray).Assembly.Location),
            ]))
         .AddDocument(DocumentId.CreateNewId(projectId), "Usage.cs", SourceText.From(source));
      var compilation = await solution.Projects.Single().GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The source compiles");
      Assert.Empty(compilation.GetDiagnostics(CT).Where(d => d.Severity == DiagnosticSeverity.Error));
      return (solution, compilation);
   }
}
