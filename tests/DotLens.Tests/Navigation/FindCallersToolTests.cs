using DotLens.Infrastructure;
using DotLens.Infrastructure.Results;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Navigation;
using DotLens.Tools.Search;
using DotLens.Tools.Shared;
using Xunit;

namespace DotLens.Tests.Navigation;

[Collection("TestFixtures")]
public class FindCallersToolTests : TestFixtureTestBase
{
   public FindCallersToolTests(TestFixturesCollectionFixture fixture) : base(fixture) { }

   private FindCallersTool _tool = null!;
   private FindSymbolsTool _findSymbols = null!;
   private SymbolLookupService _symbolLookup = null!;

   public override async ValueTask InitializeAsync()
   {
      _symbolLookup = new SymbolLookupService(Workspace);
      _tool = new FindCallersTool(Workspace, _symbolLookup);
      _findSymbols = new FindSymbolsTool(Workspace);
   }

   private LookupByPosition CreateLookup(string filePath, int line, int column) =>
      new() { FilePath = filePath, Line = line, Column = column };

   private async Task<ToolResult<FindCallersResponse>> FindCallersAsync(
      string relativePath, int line, int column, int maxResults = 50)
   {
      var filePath = GetAbsolutePath(relativePath);
      return await _tool.FindCallersAsync(
         CreateLookup(filePath, line, column),
         maxResults,
         cancellationToken: CT);
   }

   #region Success Cases

   [Fact]
   public async Task FindCallers_FindsUsages()
   {
      // Search for VirtualMethod which is called from derived classes
      var searchResult = await _findSymbols.FindSymbolsAsync(name: "VirtualMethod", kinds: [SymbolKindFilter.Method], maxResults: 10, cancellationToken: CT);
      var results = GetData(searchResult)["items"]?.AsArray();
      Assert.NotNull(results);
      Assert.True(results.Count > 0, "Should find VirtualMethod");

      // Get the AbstractBase version
      var symbol = results.FirstOrDefault(s =>
         s?.GetStringOrNull("containingType")?.Contains("AbstractBase") == true) ?? results[0];

      var location = symbol?["location"];
      var relativePath = location?.GetStringOrNull("filePath");
      Assert.NotNull(relativePath);
      var line = location?.GetIntOrNull("line") ?? 0;
      var col = location?.GetIntOrNull("column") ?? 0;

      var result = await FindCallersAsync(relativePath, line, col);
      AssertSuccess(result);

      var data = GetData(result);
      // symbol should be the method we searched for
      var symbolNode = data.GetObject("symbol");
      Assert.Equal("VirtualMethod", symbolNode.GetString("name"));
      // callers is an array - GetArray throws if missing, so no need for NotNull
      var callers = data.GetArray("callers");
      // VirtualMethod is called by ConcreteClass.VirtualMethod via base.VirtualMethod()
      Assert.Single(callers);
   }

   [Fact]
   public async Task FindCallers_OnProperty_FindsUsages()
   {
      // Search for Id property which may be used in the project
      var searchResult = await _findSymbols.FindSymbolsAsync(name: "Id", kinds: [SymbolKindFilter.Property], maxResults: 10, cancellationToken: CT);
      var results = GetData(searchResult)["items"]?.AsArray();
      Assert.NotNull(results);
      Assert.True(results.Count > 0, "Should find Id property");

      var symbol = results[0];
      var location = symbol?["location"];
      var relativePath = location?.GetStringOrNull("filePath");
      Assert.NotNull(relativePath);
      var line = location?.GetIntOrNull("line") ?? 0;
      var col = location?.GetIntOrNull("column") ?? 0;

      var result = await FindCallersAsync(relativePath, line, col);
      AssertSuccess(result);

      var data = GetData(result);
      // symbol should be the property we searched for
      var symbolNode = data.GetObject("symbol");
      Assert.Equal("Id", symbolNode.GetString("name"));
      // callers is an array - GetArray throws if missing
      var callers = data.GetArray("callers");
      // Id property may have callers depending on test fixtures
      Assert.NotNull(callers); // Keep for documentation that array exists
   }

   [Fact]
   public async Task FindCallers_ByName_ReturnsCallers()
   {
      // Use name-based lookup
      var result = await _tool.FindCallersAsync(
         new LookupByName { Name = "AbstractBase.VirtualMethod" },
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      // symbol should match what we searched for
      var symbolNode = data.GetObject("symbol");
      Assert.Equal("VirtualMethod", symbolNode.GetString("name"));
      // VirtualMethod is called by ConcreteClass.VirtualMethod via base.VirtualMethod()
      Assert.Equal(1, data.GetInt("totalCallers"));
   }

   [Fact]
   public async Task FindCallers_WithSummaryVerbosity_ReturnsCountOnly()
   {
      var result = await _tool.FindCallersAsync(
         new LookupByName { Name = "AbstractBase.VirtualMethod" },
         verbosity: ToolResultVerbosity.Summary,
         cancellationToken: CT);

      AssertSuccess(result);
      var data = GetData(result);
      // symbol should match what we searched for
      var symbolNode = data.GetObject("symbol");
      Assert.Equal("VirtualMethod", symbolNode.GetString("name"));
      // VirtualMethod is called by ConcreteClass.VirtualMethod via base.VirtualMethod()
      Assert.Equal(1, data.GetInt("totalCallers"));
      // Summary verbosity should not include the callers list
      Assert.Null(data["callers"]);
   }

   #endregion

   #region Calls Through Another Member

   private const string CallerThroughFixture = "Types/CallerThrough.cs";

   private async Task<List<(string Caller, int Line, int Column, string? Through)>> FindCallerSitesAsync(string member)
   {
      var result = await _tool.FindCallersAsync(new LookupByName { Name = member, Project = "CoreTestProject" }, cancellationToken: CT);
      var callers = result.Data.Callers ?? throw new InvalidOperationException("Compact verbosity lists callers");
      Assert.Equal(callers.Count, result.Data.TotalCallers);
      Assert.All(callers, caller => Assert.Equal(GetCoreTestProjectPath(CallerThroughFixture), GetAbsolutePath(caller.Location.FilePath)));
      return
      [
         .. callers.Select(caller => (
            Describe(caller.CallingSymbol),
            caller.Location.Line,
            caller.Location.Column,
            caller.Through is { } through ? Describe(through) : null)),
      ];

      // Names a member by its type and name, with the fixture's namespace left out.
      static string Describe(SymbolResponse? symbol)
      {
         const string Namespace = "CoreTestProject.Types.";
         var type = symbol?.ContainingType ?? "";
         return $"{(type.StartsWith(Namespace, StringComparison.Ordinal) ? type[Namespace.Length..] : type)}.{symbol?.Name}";
      }
   }

   /// <summary>
   /// Only a ref struct implements IThroughRefGreeter, so no value of the interface type can be a ThroughRefGreeter.
   /// </summary>
   [Fact]
   public async Task FindCallers_CallThroughAnInterfaceThatOnlyARefStructImplements_ListsTheCallThroughTheInterfaceMember()
   {
      var sites = await FindCallerSitesAsync("ThroughRefGreeter.RefGreet");

      Assert.Equivalent(
         new (string, int, int, string?)[]
         {
            ("ThroughRefGreeterCalls.RefGreetDirectly", 17, 71, null),
            ("ThroughRefGreeterCalls.RefGreetThroughInterface", 19, 89, "IThroughRefGreeter.RefGreet"),
         },
         sites,
         strict: true);
   }

   [Fact]
   public async Task FindCallers_VirtualMemberCalledThroughBaseByItsOverride_ListsTheBaseCallAndTheCallThroughTheOverride()
   {
      var sites = await FindCallerSitesAsync("ThroughShape.ShapeOutline");

      Assert.Equivalent(
         new (string, int, int, string?)[]
         {
            ("ThroughCircle.ShapeOutline", 29, 50, null),
            ("ThroughShapeCalls.OutlineOfShape", 34, 69, null),
            ("ThroughShapeCalls.OutlineOfCircle", 36, 73, "ThroughCircle.ShapeOutline"),
         },
         sites,
         strict: true);
   }

   /// <summary>
   /// The override's base.ShapeOutline() binds to ThroughShape.ShapeOutline, so it runs only that member.
   /// </summary>
   [Fact]
   public async Task FindCallers_OverrideThatCallsItsBaseMember_DoesNotListTheBaseCall()
   {
      var sites = await FindCallerSitesAsync("ThroughCircle.ShapeOutline");

      Assert.Equivalent(
         new (string, int, int, string?)[]
         {
            ("ThroughShapeCalls.OutlineOfCircle", 36, 73, null),
            ("ThroughShapeCalls.OutlineOfShape", 34, 69, "ThroughShape.ShapeOutline"),
         },
         sites,
         strict: true);
   }

   /// <summary>
   /// Roslyn's own caller search lists the call of the hiding ThroughCaptionDerived.HiddenCaption for
   /// ThroughCaptionBase.HiddenCaption, which no class overrides.
   /// </summary>
   [Fact]
   public async Task FindCallers_MemberHiddenWithNew_DoesNotListTheCallOfTheHidingMember()
   {
      var solution = Workspace.EnsureSolutionLoaded();
      var project = solution.Projects.Single(candidate => candidate.Name == "CoreTestProject");
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      var hidden = Assert.Single(compilation.GetTypeByMetadataName("CoreTestProject.Types.ThroughCaptionBase")?.GetMembers("HiddenCaption") ?? []);
      var roslynCallers = await Microsoft.CodeAnalysis.FindSymbols.SymbolFinder.FindCallersAsync(hidden, solution, CT);

      var sites = await FindCallerSitesAsync("ThroughCaptionBase.HiddenCaption");
      var hidingSites = await FindCallerSitesAsync("ThroughCaptionDerived.HiddenCaption");

      Assert.Equivalent(
         new[] { "CaptionOfBase", "CaptionOfDerived" },
         roslynCallers.Select(caller => caller.CallingSymbol.Name),
         strict: true);
      Assert.Equal(new (string, int, int, string?)[] { ("ThroughCaptionCalls.CaptionOfBase", 53, 78, null) }, sites);
      Assert.Equal(new (string, int, int, string?)[] { ("ThroughCaptionCalls.CaptionOfDerived", 55, 84, null) }, hidingSites);
   }

   #endregion

   #region Error Cases

   [Fact]
   public async Task FindCallers_FileNotFound_ThrowsToolException()
   {
      await AssertThrowsToolExceptionAsync(
         () => _tool.FindCallersAsync(
            CreateLookup("nonexistent.cs", 1, 1),
            cancellationToken: CT),
         "FILE_NOT_IN_SOLUTION");
   }

   [Fact]
   public async Task FindCallers_OnNonCallableSymbol_ThrowsToolException()
   {
      // Search for a class instead of a method/property
      var searchResult = await _findSymbols.FindSymbolsAsync(name: "AbstractBase", kinds: [SymbolKindFilter.Class], maxResults: 5, cancellationToken: CT);
      var results = GetData(searchResult)["items"]?.AsArray();
      Assert.NotNull(results);
      Assert.True(results.Count > 0, "Should find AbstractBase class");

      var symbol = results[0];
      var location = symbol?["location"];
      var relativePath = location?.GetStringOrNull("filePath");
      Assert.NotNull(relativePath);
      var line = location?.GetIntOrNull("line") ?? 0;
      var col = location?.GetIntOrNull("column") ?? 0;

      await AssertThrowsToolExceptionAsync(
         () => FindCallersAsync(relativePath, line, col),
         ErrorCodes.WrongSymbolKind);
   }

   #endregion
}
