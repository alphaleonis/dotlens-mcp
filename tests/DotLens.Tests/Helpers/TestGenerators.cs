using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DotLens.Tests.Helpers;

/// <summary>
/// Provides the source generators of the tests, which run in a project that references the test assembly as an analyzer.
/// </summary>
/// <remarks>
/// The reference runs every generator of the test assembly, so each generator emits only for its own shapes.
/// </remarks>
public static class TestGenerators
{
   /// <summary>
   /// Returns the solution with every generator of the test assembly in <paramref name="projectId"/>.
   /// </summary>
   public static Solution AddTo(Solution solution, ProjectId projectId) =>
      solution.AddAnalyzerReference(projectId, new AnalyzerFileReference(typeof(TestGenerators).Assembly.Location, new LoadedAssemblyLoader()));

   /// <summary>
   /// Returns the solution with every generator of the test assembly in <paramref name="projectId"/>, and the files for
   /// <see cref="TemplateGenerator"/> to write there.
   /// </summary>
   public static Solution AddTo(Solution solution, ProjectId projectId, params (string HintName, string Template)[] files)
   {
      foreach (var (hintName, template) in files)
         solution = solution.AddAdditionalDocument(DocumentId.CreateNewId(projectId), hintName, SourceText.From(template), filePath: hintName + TemplateGenerator.Extension);

      return AddTo(solution, projectId);
   }

   private sealed class LoadedAssemblyLoader : IAnalyzerAssemblyLoader
   {
      public void AddDependencyLocation(string fullPath)
      {
      }

      public Assembly LoadFromPath(string fullPath) => typeof(TestGenerators).Assembly;
   }
}

// Only the tests' own process loads these generators, so the rules for a generator that a compiler loads do not apply.
#pragma warning disable RS1036, RS1038, RS1041
/// <summary>
/// Writes, under fixed names, Generated.g.cs, which declares the class Generated with the method Run, Gen.g.cs, which
/// declares the method Extra in the partial class Gen, Hooks.g.cs, which declares the definitions of the partial
/// method OnChanged, property Size and event Changed in the partial class Hooks, Fixed.g.cs, which declares the
/// implementations of the partial method Fx and property Prop in the partial class Fixed, and Zone.g.cs, which declares
/// the class ZoneHelper in the namespace Zone.
/// </summary>
/// <remarks>
/// It writes them only in a compilation that declares the class GeneratedUses.
/// </remarks>
[Generator]
internal sealed class FixedNameGenerator : IIncrementalGenerator
#pragma warning restore RS1036, RS1038, RS1041
{
   public void Initialize(IncrementalGeneratorInitializationContext context) =>
      context.RegisterSourceOutput(
         context.CompilationProvider.Select((compilation, _) => compilation.GetTypeByMetadataName("GeneratedUses") is not null),
         (output, hasUses) =>
         {
            if (!hasUses)
               return;

            output.AddSource("Generated.g.cs", "public static class Generated { public static void Run() { } }");
            output.AddSource("Gen.g.cs", "public partial class Gen { public void Extra() { } }");
            output.AddSource("Hooks.g.cs", "public partial class Hooks { partial void OnChanged(); public partial int Size { get; } public partial event System.Action Changed; }");
            output.AddSource("Fixed.g.cs", "public partial class Fixed { public partial void Fx() { } public partial int Prop => 2; }");
            output.AddSource("Zone.g.cs", "namespace Zone { internal static class ZoneHelper { } }");
         });
}

#pragma warning disable RS1036, RS1038, RS1041
/// <summary>
/// Writes a partial class with the property Count for each class with the attribute Obs, under the name of that class.
/// </summary>
[Generator]
internal sealed class FollowsNameGenerator : IIncrementalGenerator
#pragma warning restore RS1036, RS1038, RS1041
{
   public void Initialize(IncrementalGeneratorInitializationContext context) =>
      context.RegisterSourceOutput(
         context.SyntaxProvider.CreateSyntaxProvider(
            (node, _) => node is ClassDeclarationSyntax type
               && type.AttributeLists.SelectMany(list => list.Attributes).Any(attribute => attribute.Name.ToString() == "Obs"),
            (syntax, _) => ((ClassDeclarationSyntax)syntax.Node).Identifier.ValueText),
         (output, name) => output.AddSource($"{name}.g.cs", $"partial class {name} {{ public int Count => 0; }}"));
}

#pragma warning disable RS1036, RS1038, RS1041
/// <summary>
/// Writes an implementation for each partial method that has no body, no parameters and the return type int, under the
/// names of its definition.
/// </summary>
[Generator]
internal sealed class PartialImplementationGenerator : IIncrementalGenerator
#pragma warning restore RS1036, RS1038, RS1041
{
   public void Initialize(IncrementalGeneratorInitializationContext context) =>
      context.RegisterSourceOutput(
         context.SyntaxProvider.CreateSyntaxProvider(
            (node, _) => node is MethodDeclarationSyntax
            {
               Body: null,
               ExpressionBody: null,
               ParameterList.Parameters.Count: 0,
               ReturnType: PredefinedTypeSyntax { Keyword.ValueText: "int" },
               Parent: ClassDeclarationSyntax,
            } method && method.Modifiers.Any(modifier => modifier.ValueText == "partial"),
            (syntax, _) =>
            {
               var method = (MethodDeclarationSyntax)syntax.Node;
               var type = (ClassDeclarationSyntax)(method.Parent ?? throw new InvalidOperationException("The predicate accepts only a method of a class"));
               return (Type: type.Identifier.ValueText, Modifiers: method.Modifiers.ToString(), Name: method.Identifier.ValueText);
            }),
         (output, method) => output.AddSource(
            $"{method.Type}.{method.Name}.g.cs",
            $"partial class {method.Type} {{ {method.Modifiers} int {method.Name}() => 42; }}"));
}

#pragma warning disable RS1036, RS1038, RS1041
/// <summary>
/// Writes each additional file X.template as the generated file X, with <c>{T:namespace}</c> replaced by the namespace of
/// the type T in source, <c>{T:parameter}</c> by the name of its first type parameter, and <c>{T:method}</c> by the name
/// of its first method.
/// </summary>
[Generator]
internal sealed class TemplateGenerator : IIncrementalGenerator
#pragma warning restore RS1036, RS1038, RS1041
{
   public const string Extension = ".template";

   public void Initialize(IncrementalGeneratorInitializationContext context) =>
      context.RegisterSourceOutput(
         context.AdditionalTextsProvider.Where(text => text.Path.EndsWith(Extension, StringComparison.Ordinal)).Combine(context.CompilationProvider),
         (output, input) =>
         {
            var (template, compilation) = input;
            var source = template.GetText(output.CancellationToken)?.ToString() ?? throw new InvalidOperationException("The template has text");
            foreach (var type in compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type, output.CancellationToken).OfType<INamedTypeSymbol>())
            {
               source = source
                  .Replace($"{{{type.Name}:namespace}}", type.ContainingNamespace.ToDisplayString(), StringComparison.Ordinal)
                  .Replace($"{{{type.Name}:parameter}}", type.TypeParameters.FirstOrDefault()?.Name, StringComparison.Ordinal)
                  .Replace($"{{{type.Name}:method}}", type.GetMembers().FirstOrDefault(member => member is IMethodSymbol { MethodKind: MethodKind.Ordinary })?.Name, StringComparison.Ordinal);
            }

            output.AddSource(template.Path[..^Extension.Length], source);
         });
}
