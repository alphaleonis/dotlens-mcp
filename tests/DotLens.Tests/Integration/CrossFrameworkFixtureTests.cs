using DotLens.Infrastructure;
using DotLens.Tools.Analysis;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers the dispatch entries of get_outgoing_calls, and find_unused_code, for a net10.0 project and a netstandard2.0
/// library whose calls reach each other's overrides and implementations, as each declares object through another
/// reference assembly.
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
         ("CrossFrameworkLibrary.ReflectedNote.ToString()", 14, 57, OutgoingCallKind.Dispatch),
         ("CrossFrameworkLibrary.SharedNote.ToString()", 14, 57, OutgoingCallKind.Dispatch),
      ],
      ["Compare"] =
      [
         ("object.Equals(object?)", 16, 69, OutgoingCallKind.Explicit),
         ("CrossFrameworkLibrary.ReflectedNote.Equals(object?)", 16, 69, OutgoingCallKind.Dispatch),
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
      Assert.Equal(9, callees.Count);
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

   /// <summary>
   /// Nothing in source creates ReflectedNote or LocalNote. So only calls through object from the project of the other
   /// target framework run the private helpers of their overrides. The public members that nothing calls are reported.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_OverridesCalledThroughObjectAcrossTargetFrameworks_CountsTheirHelpersAsUsed()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var result = await tool.FindUnusedCodeAsync(verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

      Assert.Equivalent(
         new[]
         {
            (typeof(ClassSymbolResponse), "LibraryCalls", "LibraryCalls.cs", 3),
            (typeof(MethodSymbolResponse), "HashAny", "LibraryCalls.cs", 5),
            (typeof(ClassSymbolResponse), "SharedNote", "SharedTypes.cs", 3),
            (typeof(ClassSymbolResponse), "LibraryTask", "SharedTypes.cs", 17),
            (typeof(ClassSymbolResponse), "LocalTask", "CrossUses.cs", 5),
            (typeof(ClassSymbolResponse), "CrossUses", "CrossUses.cs", 12),
            (typeof(MethodSymbolResponse), "Describe", "CrossUses.cs", 14),
            (typeof(MethodSymbolResponse), "Compare", "CrossUses.cs", 16),
            (typeof(MethodSymbolResponse), "Start", "CrossUses.cs", 18),
         },
         result.Data.UnusedSymbols.Select(s => (s.GetType(), s.Name, Path.GetFileName(s.Location?.FilePath), s.Location?.Line ?? 0)),
         strict: true);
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
