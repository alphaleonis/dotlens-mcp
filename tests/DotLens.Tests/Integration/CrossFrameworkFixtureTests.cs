using DotLens.Tools.Intelligence;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers the dispatch entries of get_outgoing_calls for a net10.0 project whose calls reach overrides and
/// implementations in a netstandard2.0 library, which declares object through another reference assembly.
/// </summary>
public class CrossFrameworkFixtureTests : IClassFixture<CrossFrameworkFixtureWorkspace>
{
   private readonly CrossFrameworkFixtureWorkspace _fixture;

   public CrossFrameworkFixtureTests(CrossFrameworkFixtureWorkspace fixture)
   {
      _fixture = fixture;
   }

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   private static readonly Dictionary<string, (string Callee, int Line, int Column, OutgoingCallKind Kind)[]> ExpectedCalls = new()
   {
      ["Describe"] =
      [
         ("object.ToString()", 14, 57, OutgoingCallKind.Explicit),
         ("CrossFrameworkLibrary.SharedNote.ToString()", 14, 57, OutgoingCallKind.Dispatch),
      ],
      ["Compare"] =
      [
         ("object.Equals(object?)", 16, 69, OutgoingCallKind.Explicit),
         ("CrossFrameworkLibrary.SharedNote.Equals(object?)", 16, 69, OutgoingCallKind.Dispatch),
      ],
      ["Start"] =
      [
         ("CrossFrameworkLibrary.ISharedTask.Run()", 18, 55, OutgoingCallKind.Explicit),
         ("CrossFrameworkLibrary.LibraryTask.Run()", 18, 55, OutgoingCallKind.Dispatch),
         ("CrossFrameworkTestProject.LocalTask.Run()", 18, 55, OutgoingCallKind.Dispatch),
      ],
   };

   public static TheoryData<string> Methods => [.. ExpectedCalls.Keys];

   [Theory]
   [MemberData(nameof(Methods))]
   public async Task OutgoingCalls_CallOnAFrameworkOrLibraryMember_ListsTheOverridesAndImplementationsOfTheLibrary(string method)
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var uses = await GetUsesAsync(solution);

      var calls = await OutgoingCalls.FindAsync(Assert.Single(uses.GetMembers(method).OfType<IMethodSymbol>()), solution, CT);

      Assert.Equal(ExpectedCalls[method], calls.Select(call => (call.Callee.ToDisplayString(), Line(call.Location), Column(call.Location), call.Kind)));
   }

   /// <summary>
   /// Each member of both projects that the calls reach, by binding or by dispatch, lists exactly the sites under
   /// find_callers that get_outgoing_calls lists it at.
   /// </summary>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_CallsAcrossTargetFrameworks_ListEachOtherInBothDirections()
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var uses = await GetUsesAsync(solution);
      var methods = uses.GetMembers().OfType<IMethodSymbol>().Where(method => method.MethodKind == MethodKind.Ordinary).ToList();
      var calls = new List<(IMethodSymbol Method, OutgoingCall Call)>();
      foreach (var method in methods)
         calls.AddRange((await OutgoingCalls.FindAsync(method, solution, CT)).Select(call => (method, call)));

      var callees = calls.Select(entry => entry.Call.Callee).Distinct(ReferenceSearch.DeclarationComparer.Instance).ToList();
      Assert.Equal(7, callees.Count);
      foreach (var callee in callees)
      {
         var listed = calls
            .Where(entry => ReferenceSearch.DeclarationComparer.Instance.Equals(entry.Call.Callee, callee))
            .Select(entry => (entry.Method.Name, Line(entry.Call.Location), Column(entry.Call.Location)))
            .Order()
            .ToList();
         var reported = (await ReferenceSearch.FindCallersAsync(callee, solution, CT))
            .Where(caller => methods.Any(method => ReferenceSearch.DeclarationComparer.Instance.Equals(caller.CallingSymbol, method)))
            .SelectMany(caller => caller.Locations.Select(location => (caller.CallingSymbol?.Name ?? "", Line(location), Column(location))))
            .Order()
            .ToList();

         Assert.True(listed.SequenceEqual(reported), $"{callee.ToDisplayString()}: get_outgoing_calls lists [{string.Join(", ", listed)}], find_callers lists [{string.Join(", ", reported)}]");
      }
   }

   private static async Task<INamedTypeSymbol> GetUsesAsync(Solution solution)
   {
      var project = solution.Projects.Single(project => project.Name == "CrossFrameworkTestProject");
      var compilation = await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles");
      return compilation.GetTypeByMetadataName("CrossFrameworkTestProject.CrossUses") ?? throw new InvalidOperationException("The fixture declares CrossUses");
   }

   private static int Line(Location location) => location.GetLineSpan().StartLinePosition.Line + 1;

   private static int Column(Location location) => location.GetLineSpan().StartLinePosition.Character + 1;
}
