using DotLens.Infrastructure;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DotLens.Tests.Infrastructure;

/// <summary>
/// Covers how <see cref="EvaluatedCompileItems"/> reads the output of MSBuild.
/// </summary>
public sealed class EvaluatedCompileItemsTests : IDisposable
{
   // MSBuild warns MSB4011 about the second import.
   private const string ImportsTwice = """
        <Import Project="Extra.props" />
        <Import Project="Extra.props" />
      """;

   private readonly TempDirectory _directory = new();

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   public void Dispose() => _directory.Dispose();

   /// <summary>
   /// MSBuild writes a warning of the evaluation to standard error, and the items to standard output.
   /// </summary>
   [Fact]
   public void Get_EvaluationWarns_ReturnsTheCompileItems()
   {
      var project = Project(ProjectText(ImportsTwice));
      var sourcePath = _directory.Write("App/Two.cs", "class Two;\n");

      var items = Items().Get(project, reuse: false);

      var item = Assert.Single(items);
      Assert.Equal((sourcePath, true), (item.FullPath, item.IsFromSdkDefaultGlob));
   }

   /// <summary>
   /// MSBuild writes the warning to standard error, and the error to standard output.
   /// </summary>
   [Fact]
   public void Get_EvaluationFailsAndWarns_ReportsBothStreams()
   {
      var project = Project(ProjectText(ImportsTwice + """<Import Project="Missing.props" />"""));

      var ex = Assert.Throws<ProjectEvaluationException>(() => Items().Get(project, reuse: false));

      Assert.Contains("warning MSB4011", ex.Message);
      Assert.Contains("error MSB4019", ex.Message);
   }

   private static EvaluatedCompileItems Items() => new(TimeSpan.FromMinutes(1), CT);

   private static string ProjectText(string imports) =>
      $"<Project Sdk=\"Microsoft.NET.Sdk\">\n{imports}\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n";

   private Project Project(string projectText)
   {
      _directory.Write("App/Extra.props", "<Project />\n");
      var projectPath = _directory.Write("App/App.csproj", projectText);
      using var workspace = new AdhocWorkspace();
      return workspace.AddProject(ProjectInfo.Create(
         ProjectId.CreateNewId(), VersionStamp.Default, "App", "App", LanguageNames.CSharp, filePath: projectPath));
   }
}
