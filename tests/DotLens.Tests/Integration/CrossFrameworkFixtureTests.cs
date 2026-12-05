using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Analysis;
using DotLens.Tools.Intelligence;
using DotLens.Tools.Navigation;
using DotLens.Tools.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace DotLens.Tests.Integration;

/// <summary>
/// Covers get_outgoing_calls, find_callers and find_unused_code for a net10.0 project and a netstandard2.0 library whose
/// calls reach each other's overrides and implementations, as each sees object and the framework interfaces through
/// other reference assemblies.
/// </summary>
public class CrossFrameworkFixtureTests : IClassFixture<CrossFrameworkFixtureWorkspace>
{
   private readonly CrossFrameworkFixtureWorkspace _fixture;

   public CrossFrameworkFixtureTests(CrossFrameworkFixtureWorkspace fixture)
   {
      _fixture = fixture;
   }

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   private static readonly Dictionary<string, (string Callee, int Line, int Column, OutgoingCallKind Kind, string? Through)[]> ExpectedCalls = new()
   {
      ["Describe"] =
      [
         ("object.ToString()", 14, 57, OutgoingCallKind.Explicit, null),
         ("CrossFrameworkLibrary.ReflectedNote.ToString()", 14, 57, OutgoingCallKind.Explicit, "object.ToString()"),
         ("CrossFrameworkLibrary.SharedNote.ToString()", 14, 57, OutgoingCallKind.Explicit, "object.ToString()"),
      ],
      ["Compare"] =
      [
         ("object.Equals(object?)", 16, 69, OutgoingCallKind.Explicit, null),
         ("CrossFrameworkLibrary.ReflectedNote.Equals(object?)", 16, 69, OutgoingCallKind.Explicit, "object.Equals(object?)"),
         ("CrossFrameworkLibrary.SharedNote.Equals(object?)", 16, 69, OutgoingCallKind.Explicit, "object.Equals(object?)"),
      ],
      ["Start"] =
      [
         ("CrossFrameworkLibrary.ISharedTask.Run()", 18, 55, OutgoingCallKind.Explicit, null),
         ("CrossFrameworkLibrary.LibraryTask.Run()", 18, 55, OutgoingCallKind.Explicit, "CrossFrameworkLibrary.ISharedTask.Run()"),
         ("CrossFrameworkTestProject.LocalTask.Run()", 18, 55, OutgoingCallKind.Explicit, "CrossFrameworkLibrary.ISharedTask.Run()"),
      ],
   };

   /// <summary>
   /// The calls of each method of CrossInterfaceUses, and of LibraryInterfaceCalls.Read, under the framework interface
   /// members they bind to and the implementations of those members in the project of either target framework.
   /// </summary>
   private static readonly Dictionary<string, (string Callee, int Line, int Column, OutgoingCallKind Kind, string? Through)[]> ExpectedInterfaceCalls = new()
   {
      ["Use"] =
      [
         ("System.IDisposable.Dispose()", 7, 7, OutgoingCallKind.Using, null),
         ("CrossFrameworkLibrary.ReflectedCursor.Dispose()", 7, 7, OutgoingCallKind.Using, "System.IDisposable.Dispose()"),
         ("CrossFrameworkLibrary.ReflectedExplicitResource.System.IDisposable.Dispose()", 7, 7, OutgoingCallKind.Using, "System.IDisposable.Dispose()"),
         ("CrossFrameworkLibrary.ReflectedResource.Dispose()", 7, 7, OutgoingCallKind.Using, "System.IDisposable.Dispose()"),
      ],
      ["UseAsync"] =
      [
         ("System.IAsyncDisposable.DisposeAsync()", 14, 7, OutgoingCallKind.Using, null),
         ("System.Runtime.CompilerServices.ICriticalNotifyCompletion.UnsafeOnCompleted(System.Action)", 14, 7, OutgoingCallKind.Await, null),
         ("System.Runtime.CompilerServices.ValueTaskAwaiter.GetResult()", 14, 7, OutgoingCallKind.Await, null),
         ("System.Runtime.CompilerServices.ValueTaskAwaiter.IsCompleted", 14, 7, OutgoingCallKind.Await, null),
         ("System.Threading.Tasks.ValueTask.GetAwaiter()", 14, 7, OutgoingCallKind.Await, null),
         ("CrossFrameworkLibrary.ReflectedAsyncResource.DisposeAsync()", 14, 7, OutgoingCallKind.Using, "System.IAsyncDisposable.DisposeAsync()"),
      ],
      ["Loop"] =
      [
         ("System.Collections.Generic.IEnumerable<T>.GetEnumerator()", 21, 7, OutgoingCallKind.ForEach, null),
         ("System.Collections.Generic.IEnumerator<T>.Current", 21, 7, OutgoingCallKind.ForEach, null),
         ("System.Collections.IEnumerator.MoveNext()", 21, 7, OutgoingCallKind.ForEach, null),
         ("System.IDisposable.Dispose()", 21, 7, OutgoingCallKind.ForEach, null),
         ("CrossFrameworkLibrary.ReflectedCursor.Current", 21, 7, OutgoingCallKind.ForEach, "System.Collections.Generic.IEnumerator<T>.Current"),
         ("CrossFrameworkLibrary.ReflectedCursor.Dispose()", 21, 7, OutgoingCallKind.ForEach, "System.IDisposable.Dispose()"),
         ("CrossFrameworkLibrary.ReflectedCursor.MoveNext()", 21, 7, OutgoingCallKind.ForEach, "System.Collections.IEnumerator.MoveNext()"),
         ("CrossFrameworkLibrary.ReflectedExplicitResource.System.IDisposable.Dispose()", 21, 7, OutgoingCallKind.ForEach, "System.IDisposable.Dispose()"),
         ("CrossFrameworkLibrary.ReflectedResource.Dispose()", 21, 7, OutgoingCallKind.ForEach, "System.IDisposable.Dispose()"),
         ("CrossFrameworkLibrary.ReflectedSequence.GetEnumerator()", 21, 7, OutgoingCallKind.ForEach, "System.Collections.Generic.IEnumerable<T>.GetEnumerator()"),
         ("CrossFrameworkTestProject.LocalWords.GetEnumerator()", 21, 7, OutgoingCallKind.ForEach, "System.Collections.Generic.IEnumerable<T>.GetEnumerator()"),
      ],
      ["Find"] =
      [
         ("System.IServiceProvider.GetService(System.Type)", 26, 70, OutgoingCallKind.Explicit, null),
         ("CrossFrameworkLibrary.ReflectedExplicitProvider.System.IServiceProvider.GetService(System.Type)", 26, 70, OutgoingCallKind.Explicit, "System.IServiceProvider.GetService(System.Type)"),
         ("CrossFrameworkLibrary.ReflectedProvider.GetService(System.Type)", 26, 70, OutgoingCallKind.Explicit, "System.IServiceProvider.GetService(System.Type)"),
      ],
      ["Same"] =
      [
         ("System.IEquatable<T>.Equals(T?)", 28, 83, OutgoingCallKind.Explicit, null),
         ("CrossFrameworkLibrary.ReflectedOrderKey.Equals(CrossFrameworkLibrary.ReflectedOrderKey?)", 28, 83, OutgoingCallKind.Explicit, "System.IEquatable<T>.Equals(T?)"),
      ],
      ["Order"] =
      [
         ("System.IComparable<T>.CompareTo(T?)", 30, 84, OutgoingCallKind.Explicit, null),
         ("CrossFrameworkLibrary.ReflectedOrderKey.CompareTo(CrossFrameworkLibrary.ReflectedOrderKey?)", 30, 84, OutgoingCallKind.Explicit, "System.IComparable<T>.CompareTo(T?)"),
      ],
      ["Read"] =
      [
         ("System.Collections.Generic.IEnumerable<T>.GetEnumerator()", 9, 7, OutgoingCallKind.ForEach, null),
         ("System.Collections.Generic.IEnumerator<T>.Current", 9, 7, OutgoingCallKind.ForEach, null),
         ("System.Collections.IEnumerator.MoveNext()", 9, 7, OutgoingCallKind.ForEach, null),
         ("System.IDisposable.Dispose()", 9, 7, OutgoingCallKind.ForEach, null),
         ("CrossFrameworkLibrary.ReflectedCursor.Current", 9, 7, OutgoingCallKind.ForEach, "System.Collections.Generic.IEnumerator<T>.Current"),
         ("CrossFrameworkLibrary.ReflectedCursor.Dispose()", 9, 7, OutgoingCallKind.ForEach, "System.IDisposable.Dispose()"),
         ("CrossFrameworkLibrary.ReflectedCursor.MoveNext()", 9, 7, OutgoingCallKind.ForEach, "System.Collections.IEnumerator.MoveNext()"),
         ("CrossFrameworkLibrary.ReflectedExplicitResource.System.IDisposable.Dispose()", 9, 7, OutgoingCallKind.ForEach, "System.IDisposable.Dispose()"),
         ("CrossFrameworkLibrary.ReflectedResource.Dispose()", 9, 7, OutgoingCallKind.ForEach, "System.IDisposable.Dispose()"),
         ("CrossFrameworkLibrary.ReflectedSequence.GetEnumerator()", 9, 7, OutgoingCallKind.ForEach, "System.Collections.Generic.IEnumerable<T>.GetEnumerator()"),
         ("CrossFrameworkTestProject.LocalWords.GetEnumerator()", 9, 7, OutgoingCallKind.ForEach, "System.Collections.Generic.IEnumerable<T>.GetEnumerator()"),
      ],
   };

   public static TheoryData<string> Methods => [.. ExpectedCalls.Keys];

   public static TheoryData<string> InterfaceMethods => [.. ExpectedInterfaceCalls.Keys];

   [Theory]
   [MemberData(nameof(Methods))]
   public async Task OutgoingCalls_CallOnAFrameworkOrLibraryMember_ListsTheOverridesAndImplementationsOfTheLibrary(string method)
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var uses = await GetUsesAsync(solution);

      var calls = await OutgoingCalls.FindAsync(Assert.Single(uses.GetMembers(method).OfType<IMethodSymbol>()), solution, CT);

      Assert.Equal(ExpectedCalls[method], calls.Select(call => (call.Callee.ToDisplayString(), Line(call.Location), Column(call.Location), call.Kind, call.Through?.ToDisplayString())));
   }

   /// <summary>
   /// The using, await using and foreach calls bind to the net10.0 interface members, which the netstandard2.0 library
   /// implements through its own reference assemblies, and the other way round for LibraryInterfaceCalls.Read.
   /// </summary>
   [Theory]
   [MemberData(nameof(InterfaceMethods))]
   public async Task OutgoingCalls_CallOnAFrameworkInterfaceMember_ListsTheImplementationsOfTheOtherProject(string method)
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var uses = await GetInterfaceUsesAsync(solution);

      var calls = await OutgoingCalls.FindAsync(Assert.Single(uses.SelectMany(type => type.GetMembers(method)).OfType<IMethodSymbol>()), solution, CT);

      Assert.Equal(ExpectedInterfaceCalls[method], calls.Select(call => (call.Callee.ToDisplayString(), Line(call.Location), Column(call.Location), call.Kind, call.Through?.ToDisplayString())));
   }

   [Fact]
   public async Task AnalyzeMethod_ForEachOnAFrameworkInterface_ListsTheImplementationsOfTheOtherProject()
   {
      var tool = new AnalyzeMethodTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace));

      var result = await tool.AnalyzeMethodAsync(new LookupByName { Name = "CrossInterfaceUses.Loop" }, IncludeCalls.Outgoing, cancellationToken: CT);

      var calls = result.Data.OutgoingCalls ?? throw new InvalidOperationException("Compact verbosity lists outgoing calls");
      Assert.Equal(
         [
            ("System.Collections.Generic.IEnumerable<T>", "GetEnumerator", 21, 7, OutgoingCallKind.ForEach, null),
            ("System.Collections.Generic.IEnumerator<T>", "Current", 21, 7, OutgoingCallKind.ForEach, null),
            ("System.Collections.IEnumerator", "MoveNext", 21, 7, OutgoingCallKind.ForEach, null),
            ("System.IDisposable", "Dispose", 21, 7, OutgoingCallKind.ForEach, null),
            ("CrossFrameworkLibrary.ReflectedCursor", "Current", 21, 7, OutgoingCallKind.ForEach, "Current"),
            ("CrossFrameworkLibrary.ReflectedCursor", "Dispose", 21, 7, OutgoingCallKind.ForEach, "Dispose"),
            ("CrossFrameworkLibrary.ReflectedCursor", "MoveNext", 21, 7, OutgoingCallKind.ForEach, "MoveNext"),
            ("CrossFrameworkLibrary.ReflectedExplicitResource", "System.IDisposable.Dispose", 21, 7, OutgoingCallKind.ForEach, "Dispose"),
            ("CrossFrameworkLibrary.ReflectedResource", "Dispose", 21, 7, OutgoingCallKind.ForEach, "Dispose"),
            ("CrossFrameworkLibrary.ReflectedSequence", "GetEnumerator", 21, 7, OutgoingCallKind.ForEach, "GetEnumerator"),
            ("CrossFrameworkTestProject.LocalWords", "GetEnumerator", 21, 7, OutgoingCallKind.ForEach, "GetEnumerator"),
         ],
         calls.Select(call => (call.Symbol.ContainingType, call.Symbol.Name, call.CallSite.Line, call.CallSite.Column, call.Kind, call.Through?.Name)));
      Assert.Equal(11, result.Data.OutgoingCallCount);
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

      await AssertOutgoingCallsMatchFindCallersAsync(solution, [uses], expectedCallees: 9);
   }

   /// <summary>
   /// See <see cref="OutgoingCallsAndFindCallers_CallsAcrossTargetFrameworks_ListEachOtherInBothDirections"/>, for the calls
   /// that reach implementations of framework interfaces.
   /// </summary>
   /// <remarks>
   /// The foreach of Read over an IEnumerable&lt;string&gt; and the foreach of Loop over an IEnumerable&lt;int&gt; bind to
   /// IEnumerable&lt;T&gt;.GetEnumerator, IEnumerator&lt;T&gt;.Current and IEnumerator.MoveNext, and both loops dispose through
   /// IDisposable.Dispose. Both tools list each under every implementation of those members, as Roslyn's caller search
   /// does.
   /// </remarks>
   [Fact]
   public async Task OutgoingCallsAndFindCallers_InterfaceCallsAcrossTargetFrameworks_ListEachOtherInBothDirections()
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();

      await AssertOutgoingCallsMatchFindCallersAsync(solution, await GetInterfaceUsesAsync(solution), expectedCallees: 28);
   }

   /// <summary>
   /// Each use reaches the member across target frameworks: a using, foreach or call through object in the project of
   /// the other framework, or the member's own explicit interface implementation. HashAny also binds to object's
   /// GetHashCode through netstandard, and is listed once. A loop over IEnumerable&lt;string&gt; and one over
   /// IEnumerable&lt;int&gt; bind to the same IEnumerable&lt;T&gt; and IEnumerator&lt;T&gt; members, so each counts for an
   /// implementation of either construction. Both loops dispose through IDisposable.Dispose, so each counts for every
   /// Dispose that implements it, as the using does.
   /// </summary>
   [Theory]
   [InlineData("CrossFrameworkLibrary", "CrossFrameworkLibrary.ReflectedResource", "Dispose", new[] { "CrossInterfaceUses.cs:21:7", "CrossInterfaceUses.cs:7:7", "LibraryInterfaceCalls.cs:9:7" })]
   [InlineData("CrossFrameworkLibrary", "CrossFrameworkLibrary.ReflectedExplicitResource", "System.IDisposable.Dispose", new[] { "CrossInterfaceUses.cs:21:7", "CrossInterfaceUses.cs:7:7", "LibraryInterfaceCalls.cs:9:7" })]
   [InlineData("CrossFrameworkLibrary", "CrossFrameworkLibrary.ReflectedAsyncResource", "DisposeAsync", new[] { "CrossInterfaceUses.cs:14:7" })]
   [InlineData("CrossFrameworkLibrary", "CrossFrameworkLibrary.ReflectedCursor", "Dispose", new[] { "CrossInterfaceUses.cs:21:7", "CrossInterfaceUses.cs:7:7", "LibraryInterfaceCalls.cs:9:7" })]
   [InlineData("CrossFrameworkLibrary", "CrossFrameworkLibrary.ReflectedCursor", "MoveNext", new[] { "CrossInterfaceUses.cs:21:7", "LibraryInterfaceCalls.cs:9:7" })]
   [InlineData("CrossFrameworkLibrary", "CrossFrameworkLibrary.ReflectedCursor", "Current", new[] { "CrossInterfaceUses.cs:21:7", "LibraryInterfaceCalls.cs:9:7", "ReflectedInterfaces.cs:47:34" })]
   [InlineData("CrossFrameworkLibrary", "CrossFrameworkLibrary.ReflectedSequence", "GetEnumerator", new[] { "CrossInterfaceUses.cs:21:7", "LibraryInterfaceCalls.cs:9:7", "ReflectedInterfaces.cs:38:47" })]
   [InlineData("CrossFrameworkTestProject", "CrossFrameworkTestProject.LocalWords", "GetEnumerator", new[] { "CrossInterfaceUses.cs:21:7", "LibraryInterfaceCalls.cs:9:7", "LocalWords.cs:10:47" })]
   [InlineData("CrossFrameworkTestProject", "CrossFrameworkTestProject.LocalNote", "GetHashCode", new[] { "LibraryCalls.cs:5:53" })]
   public async Task FindReferences_ImplementationUsedAcrossTargetFrameworks_ListsEachUseOnce(string projectName, string typeName, string memberName, string[] expected)
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var compilation = await solution.Projects.Single(project => project.Name == projectName).GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("The fixture project compiles");
      var type = compilation.GetTypeByMetadataName(typeName) ?? throw new InvalidOperationException($"The fixture declares {typeName}");

      var references = await ReferenceSearch.FindReferencesAsync(Assert.Single(type.GetMembers(memberName)), solution, CT);

      Assert.Equal(expected, references.Select(reference => $"{Path.GetFileName(reference.Location.SourceTree?.FilePath)}:{Line(reference.Location)}:{Column(reference.Location)}").Order(StringComparer.Ordinal));
   }

   /// <summary>
   /// The callers of each library member that the using of Use and the loops of Loop and Read reach: the site, the
   /// calling member and the member each goes through. The net10.0 project's using and loop bind to the System.Runtime
   /// copies of the framework members, which the library implements through netstandard.
   /// </summary>
   private static readonly Dictionary<string, (string Caller, string File, int Line, int Column, string? Through)[]> LibraryImplementationCallers = new()
   {
      ["ReflectedCursor.MoveNext"] =
      [
         ("Loop", "CrossInterfaceUses.cs", 21, 7, "System.Collections.IEnumerator.MoveNext()"),
         ("Read", "LibraryInterfaceCalls.cs", 9, 7, "System.Collections.IEnumerator.MoveNext()"),
      ],
      ["ReflectedResource.Dispose"] =
      [
         ("Use", "CrossInterfaceUses.cs", 7, 7, "System.IDisposable.Dispose()"),
         ("Loop", "CrossInterfaceUses.cs", 21, 7, "System.IDisposable.Dispose()"),
         ("Read", "LibraryInterfaceCalls.cs", 9, 7, "System.IDisposable.Dispose()"),
      ],
      ["ReflectedCursor.get_Current"] =
      [
         ("Loop", "CrossInterfaceUses.cs", 21, 7, "System.Collections.Generic.IEnumerator<T>.Current.get"),
         ("Read", "LibraryInterfaceCalls.cs", 9, 7, "System.Collections.Generic.IEnumerator<T>.Current.get"),
         ("System.Collections.IEnumerator.Current", "ReflectedInterfaces.cs", 47, 34, null),
      ],
   };

   public static TheoryData<string> LibraryImplementations => [.. LibraryImplementationCallers.Keys];

   [Theory]
   [MemberData(nameof(LibraryImplementations))]
   public async Task FindCallers_LibraryImplementationOfAFrameworkInterface_ListsTheUsingsAndLoopsOfBothTargetFrameworks(string member)
   {
      var tool = new FindCallersTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace));

      var result = await tool.FindCallersAsync(new LookupByName { Name = member }, verbosity: ToolResultVerbosity.Full, cancellationToken: CT);

      var callers = result.Data.Callers ?? throw new InvalidOperationException("Full verbosity lists callers");
      Assert.Equivalent(
         LibraryImplementationCallers[member],
         callers.Select(call => (call.CallingSymbol?.Name, Path.GetFileName(call.Location.FilePath), call.Location.Line, call.Location.Column, call.Through?.FullyQualifiedName)),
         strict: true);
      Assert.Equal(LibraryImplementationCallers[member].Length, result.Data.TotalCallers);
   }

   /// <summary>
   /// The library sees each framework interface member through netstandard and the net10.0 project through
   /// System.Runtime. Each copy's search lists the using and the loops of both projects, each as a direct call.
   /// </summary>
   [Theory]
   [InlineData("M:System.Collections.IEnumerator.MoveNext", new[] { "Loop:CrossInterfaceUses.cs:21:7", "Read:LibraryInterfaceCalls.cs:9:7" })]
   [InlineData("M:System.IDisposable.Dispose", new[] { "Loop:CrossInterfaceUses.cs:21:7", "Read:LibraryInterfaceCalls.cs:9:7", "Use:CrossInterfaceUses.cs:7:7" })]
   public async Task FindCallers_EachTargetFrameworkCopyOfAFrameworkInterfaceMember_ListsTheInsertedCallsOfBoth(string id, string[] expected)
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var copies = new List<ISymbol>();
      foreach (var projectName in new[] { "CrossFrameworkLibrary", "CrossFrameworkTestProject" })
      {
         var compilation = await solution.Projects.Single(project => project.Name == projectName).GetCompilationAsync(CT)
            ?? throw new InvalidOperationException("The fixture project compiles");
         copies.Add(DocumentationCommentId.GetFirstSymbolForDeclarationId(id, compilation) ?? throw new InvalidOperationException($"{projectName} sees {id}"));
      }

      Assert.Equal(["netstandard", "System.Runtime"], copies.Select(copy => copy.ContainingAssembly.Name));
      foreach (var copy in copies)
      {
         var callers = await ReferenceSearch.FindCallersAsync(copy, solution, CT);

         Assert.Equal(
            expected,
            callers
               .SelectMany(caller => caller.Sites.Select(site => (caller.CallingSymbol?.Name, site)))
               .Select(entry => $"{entry.Name}:{Path.GetFileName(entry.site.Location.SourceTree?.FilePath)}:{Line(entry.site.Location)}:{Column(entry.site.Location)}")
               .Order(StringComparer.Ordinal));
         Assert.All(callers.SelectMany(caller => caller.Sites), site => Assert.Null(site.Through));
      }
   }

   /// <summary>
   /// LocalCollection.CollectionChanged overrides the net10.0 ObservableCollection&lt;T&gt;.CollectionChanged. The
   /// library subscribes through the netstandard2.0 copy of that event, and CollectionUses through the net10.0 one.
   /// </summary>
   [Fact]
   public async Task FindReferences_OverrideOfAPlatformVirtualEvent_ListsTheUsesOfTheBaseEventInBothTargetFrameworks()
   {
      var tool = new FindReferencesTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace));

      var result = await tool.FindReferencesAsync(new LookupByName { Name = "LocalCollection.CollectionChanged" }, cancellationToken: CT);

      var references = result.Data.References ?? throw new InvalidOperationException("Compact verbosity lists references");
      Assert.Equivalent(
         new[]
         {
            ("LibraryCollectionUses.cs", 8, 116, ReferenceKind.Write),
            ("LibraryCollectionUses.cs", 10, 118, ReferenceKind.Write),
            ("LocalCollection.cs", 20, 116, ReferenceKind.Write),
            ("LocalCollection.cs", 22, 118, ReferenceKind.Write),
         },
         references.Select(reference => (Path.GetFileName(reference.FilePath), reference.Line, reference.Column, reference.Kind)),
         strict: true);
      Assert.Equal(4, result.Data.TotalReferences);
   }

   /// <summary>
   /// The uses of <see cref="FindReferences_OverrideOfAPlatformVirtualEvent_ListsTheUsesOfTheBaseEventInBothTargetFrameworks"/>.
   /// The find_callers tool takes no event, so this searches the event with the search that the tool runs.
   /// </summary>
   [Fact]
   public async Task FindCallers_OverrideOfAPlatformVirtualEvent_ListsTheUsesOfTheBaseEventInBothTargetFrameworks()
   {
      var solution = _fixture.Workspace.EnsureSolutionLoaded();
      var lookup = await new SymbolLookupService(_fixture.Workspace).FindSingleAsync<IEventSymbol>(new LookupByName { Name = "LocalCollection.CollectionChanged" }, cancellationToken: CT);

      var callers = await ReferenceSearch.FindCallersAsync(lookup.Symbol, solution, CT);

      Assert.Equivalent(
         new[]
         {
            ("Watch", "LibraryCollectionUses.cs", 8, 116),
            ("Unwatch", "LibraryCollectionUses.cs", 10, 118),
            ("Watch", "LocalCollection.cs", 20, 116),
            ("Unwatch", "LocalCollection.cs", 22, 118),
         },
         callers.SelectMany(caller => caller.Locations.Select(location => (caller.CallingSymbol?.Name, Path.GetFileName(location.SourceTree?.FilePath), Line(location), Column(location)))),
         strict: true);
   }

   /// <summary>
   /// The uses of <see cref="FindReferences_OverrideOfAPlatformVirtualEvent_ListsTheUsesOfTheBaseEventInBothTargetFrameworks"/>
   /// that run each accessor. Each binds to the accessor of ObservableCollection&lt;T&gt;.CollectionChanged in its own
   /// target framework.
   /// </summary>
   [Theory]
   [InlineData("LocalCollection.add_CollectionChanged", "Watch", 8, 20, 116, "System.Collections.ObjectModel.ObservableCollection<T>.CollectionChanged.add")]
   [InlineData("LocalCollection.remove_CollectionChanged", "Unwatch", 10, 22, 118, "System.Collections.ObjectModel.ObservableCollection<T>.CollectionChanged.remove")]
   public async Task FindCallers_AccessorOfAnOverrideOfAPlatformVirtualEvent_ListsTheUsesOfTheBaseEventThatRunIt(
      string accessor, string caller, int libraryLine, int projectLine, int column, string through)
   {
      var tool = new FindCallersTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace));

      var result = await tool.FindCallersAsync(new LookupByName { Name = accessor }, verbosity: ToolResultVerbosity.Full, cancellationToken: CT);

      var callers = result.Data.Callers ?? throw new InvalidOperationException("Full verbosity lists callers");
      Assert.Equivalent(
         new[]
         {
            (caller, "LibraryCollectionUses.cs", libraryLine, column, through),
            (caller, "LocalCollection.cs", projectLine, column, through),
         },
         callers.Select(call => (call.CallingSymbol?.Name, Path.GetFileName(call.Location.FilePath), call.Location.Line, call.Location.Column, call.Through?.FullyQualifiedName)),
         strict: true);
      Assert.Equal(2, result.Data.TotalCallers);
   }

   /// <summary>
   /// The uses of <see cref="FindReferences_OverrideOfAPlatformVirtualEvent_ListsTheUsesOfTheBaseEventInBothTargetFrameworks"/>
   /// that run each accessor, through find_references and analyze_change_impact.
   /// </summary>
   [Theory]
   [InlineData("LocalCollection.add_CollectionChanged", 8, 20, 116)]
   [InlineData("LocalCollection.remove_CollectionChanged", 10, 22, 118)]
   public async Task ReferenceTools_AccessorOfAnOverrideOfAPlatformVirtualEvent_ListTheUsesOfTheBaseEventThatRunIt(
      string accessor, int libraryLine, int projectLine, int column)
   {
      var lookup = new LookupByName { Name = accessor };
      var references = await new FindReferencesTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace)).FindReferencesAsync(lookup, cancellationToken: CT);
      var impact = await new AnalyzeChangeImpactTool(_fixture.Workspace, new SymbolLookupService(_fixture.Workspace))
         .AnalyzeChangeImpactAsync(lookup, ChangeType.Rename, "Renamed", cancellationToken: CT);

      var expected = new[] { ("LibraryCollectionUses.cs", libraryLine, column), ("LocalCollection.cs", projectLine, column) };
      Assert.Equivalent(
         expected,
         (references.Data.References ?? throw new InvalidOperationException("Compact verbosity lists references")).Select(r => (Path.GetFileName(r.FilePath), r.Line, r.Column)),
         strict: true);
      Assert.Equal(2, references.Data.TotalReferences);
      Assert.Equivalent(
         expected,
         (impact.Data.ImpactedLocations ?? throw new InvalidOperationException("Compact verbosity lists locations")).Select(l => (Path.GetFileName(l.FilePath), l.Line, l.Column)),
         strict: true);
      Assert.Equal(2, impact.Data.ReferenceCount);
   }

   /// <summary>
   /// Two unsigned assemblies with different names each declare SideBySide.IThing, one for the library and one for the
   /// net10.0 project, so the interfaces share a documentation ID but are different types at run time.
   /// </summary>
   [Fact]
   public async Task CallersAndUses_SameTypeNameInTwoUnrelatedAssemblies_StayApart()
   {
      var (solution, library, app) = await AddSideBySideContractsAsync(_fixture.Workspace.EnsureSolutionLoaded());
      var libraryThing = GetMember(library, "CrossFrameworkLibrary.LibraryThing", "Run");
      var appThing = GetMember(app, "CrossFrameworkTestProject.AppThing", "Run");
      var call = (IMethodSymbol)GetMember(app, "CrossFrameworkTestProject.ThingCalls", "Call");

      var libraryCallers = await ReferenceSearch.FindCallersAsync(libraryThing, solution, CT);
      var appCallers = await ReferenceSearch.FindCallersAsync(appThing, solution, CT);
      var libraryReferences = await ReferenceSearch.FindReferencesAsync(libraryThing, solution, CT);
      var calls = await OutgoingCalls.FindAsync(call, solution, CT);
      var usage = new UsageAnalysis(solution, new FrameworkEntryPoints(null));

      Assert.Empty(libraryCallers);
      Assert.Equal(["Call"], appCallers.Select(caller => caller.CallingSymbol?.Name));
      Assert.Empty(libraryReferences);
      Assert.Equal(
         [("SideBySide.IThing.Run()", OutgoingCallKind.Explicit), ("CrossFrameworkTestProject.AppThing.Run()", OutgoingCallKind.Explicit)],
         calls.Select(outgoing => (outgoing.Callee.ToDisplayString(), outgoing.Kind)));
      Assert.False(await usage.IsUsedAsync(GetMember(library, "CrossFrameworkLibrary.LibraryThing", "RunLibrary"), CT));
      Assert.True(await usage.IsUsedAsync(GetMember(app, "CrossFrameworkTestProject.AppThing", "RunApp"), CT));
   }

   /// <summary>
   /// Two unsigned assemblies with different names each declare SideBySide.IRows, IRowCursor and IPair, one for the
   /// library and one for the net10.0 project. The project's loop and deconstruction bind to its own copies, so they
   /// reach the project's implementations only.
   /// </summary>
   [Fact]
   public async Task InsertedCalls_SameTypeNameInTwoUnrelatedAssemblies_StayApart()
   {
      var (solution, library, app) = await AddSideBySideRowsAsync(_fixture.Workspace.EnsureSolutionLoaded());
      var split = (IMethodSymbol)GetMember(app, "CrossFrameworkTestProject.RowCalls", "Split");
      var usage = new UsageAnalysis(solution, new FrameworkEntryPoints(null));

      foreach (var (type, member) in new[] { ("LibraryCursor", "MoveNext"), ("LibraryCursor", "get_Current"), ("LibraryPair", "Deconstruct") })
      {
         var symbol = GetMember(library, $"CrossFrameworkLibrary.{type}", member);
         Assert.Empty(await ReferenceSearch.FindCallersAsync(symbol, solution, CT));
         Assert.Empty(await ReferenceSearch.FindReferencesAsync(symbol, solution, CT));
      }

      Assert.Equal(["Loop"], (await ReferenceSearch.FindCallersAsync(GetMember(app, "CrossFrameworkTestProject.AppCursor", "MoveNext"), solution, CT)).Select(caller => caller.CallingSymbol?.Name));
      Assert.Equal(["Loop"], (await ReferenceSearch.FindCallersAsync(GetMember(app, "CrossFrameworkTestProject.AppCursor", "get_Current"), solution, CT)).Select(caller => caller.CallingSymbol?.Name));
      Assert.Equal(["Split"], (await ReferenceSearch.FindCallersAsync(GetMember(app, "CrossFrameworkTestProject.AppPair", "Deconstruct"), solution, CT)).Select(caller => caller.CallingSymbol?.Name));
      Assert.Equal(
         [
            ("SideBySide.IPair.Deconstruct(out int, out int)", OutgoingCallKind.Deconstruction, (string?)null),
            ("CrossFrameworkTestProject.AppPair.Deconstruct(out int, out int)", OutgoingCallKind.Deconstruction, "SideBySide.IPair.Deconstruct(out int, out int)"),
         ],
         (await OutgoingCalls.FindAsync(split, solution, CT)).Select(call => (call.Callee.ToDisplayString(), call.Kind, call.Through?.ToDisplayString())));
      Assert.False(await usage.IsUsedAsync(GetMember(library, "CrossFrameworkLibrary.LibraryCursor", "StepLibrary"), CT));
      Assert.False(await usage.IsUsedAsync(GetMember(library, "CrossFrameworkLibrary.LibraryPair", "SplitLibrary"), CT));
      Assert.True(await usage.IsUsedAsync(GetMember(app, "CrossFrameworkTestProject.AppCursor", "StepApp"), CT));
      Assert.True(await usage.IsUsedAsync(GetMember(app, "CrossFrameworkTestProject.AppPair", "SplitApp"), CT));
   }

   /// <summary>
   /// Returns the fixture solution with SideBySide.IRows, IRowCursor and IPair from an assembly of their own in each
   /// project, and classes that implement IRowCursor and IPair in each, nothing in source creating them.
   /// </summary>
   private static Task<(Solution Solution, Compilation Library, Compilation App)> AddSideBySideRowsAsync(Solution solution) =>
      AddSideBySideAsync(
         solution,
         "Rows",
         """
         namespace SideBySide
         {
            public interface IRowCursor { int Current { get; } bool MoveNext(); }
            public interface IRows { IRowCursor GetEnumerator(); }
            public interface IPair { void Deconstruct(out int first, out int second); }
         }
         """,
         """
         namespace CrossFrameworkLibrary;

         internal sealed class LibraryCursor : SideBySide.IRowCursor
         {
            public int Current => 0;

            public bool MoveNext() => StepLibrary();

            private static bool StepLibrary() => false;
         }

         internal sealed class LibraryPair : SideBySide.IPair
         {
            public void Deconstruct(out int first, out int second) => (first, second) = SplitLibrary();

            private static (int, int) SplitLibrary() => (1, 2);
         }
         """,
         """
         namespace CrossFrameworkTestProject;

         internal sealed class AppCursor : SideBySide.IRowCursor
         {
            public int Current => 0;

            public bool MoveNext() => StepApp();

            private static bool StepApp() => false;
         }

         internal sealed class AppPair : SideBySide.IPair
         {
            public void Deconstruct(out int first, out int second) => (first, second) = SplitApp();

            private static (int, int) SplitApp() => (1, 2);
         }

         public static class RowCalls
         {
            public static int Loop(SideBySide.IRows rows)
            {
               var total = 0;
               foreach (var row in rows)
               {
                  total += row;
               }

               return total;
            }

            public static int Split(SideBySide.IPair pair)
            {
               var (first, second) = pair;
               return first + second;
            }
         }
         """);

   /// <summary>
   /// Returns the fixture solution with SideBySide.IThing from an assembly of its own in each project, and a class that
   /// implements it in each, nothing in source creating either class.
   /// </summary>
   private static Task<(Solution Solution, Compilation Library, Compilation App)> AddSideBySideContractsAsync(Solution solution) =>
      AddSideBySideAsync(
         solution,
         "Contracts",
         "namespace SideBySide { public interface IThing { void Run(); } }",
         """
         namespace CrossFrameworkLibrary;

         internal sealed class LibraryThing : SideBySide.IThing
         {
            public void Run() => RunLibrary();

            private static void RunLibrary()
            {
            }
         }
         """,
         """
         namespace CrossFrameworkTestProject;

         internal sealed class AppThing : SideBySide.IThing
         {
            public void Run() => RunApp();

            private static void RunApp()
            {
            }
         }

         public static class ThingCalls
         {
            public static void Call(SideBySide.IThing thing) => thing.Run();
         }
         """);

   /// <summary>
   /// Returns the fixture solution with the contract compiled into an assembly of its own for each project, named
   /// SideBySideLibrary{name} and SideBySideApp{name}, and the code added to each project.
   /// </summary>
   private static async Task<(Solution Solution, Compilation Library, Compilation App)> AddSideBySideAsync(
      Solution solution, string name, string contract, string libraryCode, string appCode)
   {
      var libraryProject = solution.Projects.Single(project => project.Name == "CrossFrameworkLibrary");
      var appProject = solution.Projects.Single(project => project.Name == "CrossFrameworkTestProject");
      solution = solution
         .AddMetadataReference(libraryProject.Id, await EmitAsync($"SideBySideLibrary{name}", contract, libraryProject))
         .AddMetadataReference(appProject.Id, await EmitAsync($"SideBySideApp{name}", contract, appProject))
         .AddDocument(DocumentId.CreateNewId(libraryProject.Id), $"Library{name}.cs", libraryCode, filePath: Path.Combine(Path.GetTempPath(), "SideBySide", $"Library{name}.cs"))
         .AddDocument(DocumentId.CreateNewId(appProject.Id), $"App{name}.cs", appCode, filePath: Path.Combine(Path.GetTempPath(), "SideBySide", $"App{name}.cs"));

      var library = await (solution.GetProject(libraryProject.Id)?.GetCompilationAsync(CT) ?? Task.FromResult<Compilation?>(null))
         ?? throw new InvalidOperationException("The library compiles");
      var app = await (solution.GetProject(appProject.Id)?.GetCompilationAsync(CT) ?? Task.FromResult<Compilation?>(null))
         ?? throw new InvalidOperationException("The project compiles");
      Assert.Empty(library.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
      Assert.Empty(app.GetDiagnostics(CT).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
      return (solution, library, app);

      static async Task<MetadataReference> EmitAsync(string assemblyName, string code, Project project)
      {
         var references = (await project.GetCompilationAsync(CT) ?? throw new InvalidOperationException("The fixture project compiles")).References;
         var compilation = CSharpCompilation.Create(assemblyName, [CSharpSyntaxTree.ParseText(code, cancellationToken: CT)], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
         using var stream = new MemoryStream();
         var result = compilation.Emit(stream, cancellationToken: CT);
         Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
         return MetadataReference.CreateFromImage(stream.ToArray());
      }
   }

   private static ISymbol GetMember(Compilation compilation, string typeName, string memberName) =>
      Assert.Single((compilation.GetTypeByMetadataName(typeName) ?? throw new InvalidOperationException($"The solution declares {typeName}")).GetMembers(memberName));

   /// <remarks>
   /// The two tools can name a framework member's copies of different target frameworks as through, such as
   /// object.Equals(object?) and object.Equals(object), so through compares by documentation ID. find_callers on each
   /// callee, each target framework's copy of a framework member alone, lists the calls that get_outgoing_calls lists
   /// under any copy of it.
   /// </remarks>
   private static async Task AssertOutgoingCallsMatchFindCallersAsync(
      Solution solution,
      IReadOnlyList<INamedTypeSymbol> types,
      int expectedCallees)
   {
      var methods = types.SelectMany(type => type.GetMembers()).OfType<IMethodSymbol>().Where(method => method.MethodKind == MethodKind.Ordinary).ToList();
      var calls = new List<(IMethodSymbol Method, OutgoingCall Call)>();
      foreach (var method in methods)
         calls.AddRange((await OutgoingCalls.FindAsync(method, solution, CT)).Select(call => (method, call)));

      var callees = calls.Select(entry => entry.Call.Callee).Distinct(ReferenceSearch.DeclarationComparer.Instance).ToList();
      Assert.Equal(expectedCallees, callees.Count);
      var differences = new List<string>();
      foreach (var callee in callees)
      {
         var listed = calls
            .Where(entry => IsSameCallee(entry.Call.Callee, callee))
            .Select(entry => (entry.Method.Name, Line(entry.Call.Location), Column(entry.Call.Location), entry.Call.Through?.GetDocumentationCommentId()))
            .Distinct()
            .Order()
            .ToList();
         var reported = (await ReferenceSearch.FindCallersAsync(callee, solution, CT))
            .Where(caller => methods.Any(method => ReferenceSearch.DeclarationComparer.Instance.Equals(caller.CallingSymbol, method)))
            .SelectMany(caller => caller.Sites.Select(site => (caller.CallingSymbol?.Name ?? "", Line(site.Location), Column(site.Location), site.Through?.GetDocumentationCommentId())))
            .Distinct()
            .Order()
            .ToList();
         if (!listed.SequenceEqual(reported))
            differences.Add($"{callee.ToDisplayString()} of {callee.ContainingAssembly?.Name}: get_outgoing_calls lists [{string.Join(", ", listed)}], find_callers lists [{string.Join(", ", reported)}]");
      }

      Assert.True(differences.Count == 0, string.Join("\n", differences));
   }

   /// <summary>
   /// Returns whether two callees are one member: one declaration in source, or members from metadata with one
   /// documentation ID, which the fixture takes only from the framework.
   /// </summary>
   private static bool IsSameCallee(ISymbol first, ISymbol second) =>
      ReferenceSearch.DeclarationComparer.Instance.Equals(first, second)
      || (!first.Locations.Any(location => location.IsInSource)
         && !second.Locations.Any(location => location.IsInSource)
         && first.GetDocumentationCommentId() == second.GetDocumentationCommentId());

   /// <summary>
   /// Nothing in source creates the internal types of ReflectedNote.cs, LocalNote.cs, ReflectedInterfaces.cs and
   /// LocalWords.cs. So only calls through object or a framework interface from the project of the other target framework
   /// run the private helpers of their overrides and implementations. The public members that nothing calls are reported,
   /// such as the implementations of the non-generic IEnumerable and IEnumerator. Nothing creates LocalCollection either,
   /// so only the subscriptions through ObservableCollection&lt;int&gt; in both projects use its event.
   /// </summary>
   [Fact]
   public async Task FindUnusedCode_CallsAcrossTargetFrameworks_CountTheHelpersOfTheOverridesAndImplementationsTheyReachAsUsed()
   {
      var tool = new FindUnusedCodeTool(_fixture.Workspace);

      var result = await tool.FindUnusedCodeAsync(verbosity: ToolResultVerbosity.Full, maxResults: 500, cancellationToken: CT);

      Assert.Equivalent(
         new[]
         {
            (typeof(ClassSymbolResponse), "LibraryCalls", "LibraryCalls.cs", 3),
            (typeof(MethodSymbolResponse), "HashAny", "LibraryCalls.cs", 5),
            (typeof(ClassSymbolResponse), "LibraryInterfaceCalls", "LibraryInterfaceCalls.cs", 5),
            (typeof(MethodSymbolResponse), "Read", "LibraryInterfaceCalls.cs", 7),
            (typeof(ClassSymbolResponse), "LibraryCollectionUses", "LibraryCollectionUses.cs", 6),
            (typeof(MethodSymbolResponse), "Watch", "LibraryCollectionUses.cs", 8),
            (typeof(MethodSymbolResponse), "Unwatch", "LibraryCollectionUses.cs", 10),
            (typeof(MethodSymbolResponse), "System.Collections.IEnumerable.GetEnumerator", "ReflectedInterfaces.cs", 38),
            (typeof(PropertySymbolResponse), "System.Collections.IEnumerator.Current", "ReflectedInterfaces.cs", 47),
            (typeof(MethodSymbolResponse), "Reset", "ReflectedInterfaces.cs", 51),
            (typeof(ClassSymbolResponse), "SharedNote", "SharedTypes.cs", 3),
            (typeof(ClassSymbolResponse), "LibraryTask", "SharedTypes.cs", 17),
            (typeof(ClassSymbolResponse), "CrossInterfaceUses", "CrossInterfaceUses.cs", 3),
            (typeof(MethodSymbolResponse), "Use", "CrossInterfaceUses.cs", 5),
            (typeof(MethodSymbolResponse), "UseAsync", "CrossInterfaceUses.cs", 12),
            (typeof(MethodSymbolResponse), "Loop", "CrossInterfaceUses.cs", 19),
            (typeof(MethodSymbolResponse), "Find", "CrossInterfaceUses.cs", 26),
            (typeof(MethodSymbolResponse), "Same", "CrossInterfaceUses.cs", 28),
            (typeof(MethodSymbolResponse), "Order", "CrossInterfaceUses.cs", 30),
            (typeof(ClassSymbolResponse), "LocalTask", "CrossUses.cs", 5),
            (typeof(ClassSymbolResponse), "CrossUses", "CrossUses.cs", 12),
            (typeof(MethodSymbolResponse), "Describe", "CrossUses.cs", 14),
            (typeof(MethodSymbolResponse), "Compare", "CrossUses.cs", 16),
            (typeof(MethodSymbolResponse), "Start", "CrossUses.cs", 18),
            (typeof(ClassSymbolResponse), "CollectionUses", "LocalCollection.cs", 18),
            (typeof(MethodSymbolResponse), "Watch", "LocalCollection.cs", 20),
            (typeof(MethodSymbolResponse), "Unwatch", "LocalCollection.cs", 22),
            (typeof(MethodSymbolResponse), "System.Collections.IEnumerable.GetEnumerator", "LocalWords.cs", 10),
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

   private static async Task<IReadOnlyList<INamedTypeSymbol>> GetInterfaceUsesAsync(Solution solution)
   {
      var types = new List<INamedTypeSymbol>();
      foreach (var (projectName, typeName) in new[] { ("CrossFrameworkTestProject", "CrossFrameworkTestProject.CrossInterfaceUses"), ("CrossFrameworkLibrary", "CrossFrameworkLibrary.LibraryInterfaceCalls") })
      {
         var compilation = await solution.Projects.Single(project => project.Name == projectName).GetCompilationAsync(CT)
            ?? throw new InvalidOperationException("The fixture project compiles");
         types.Add(compilation.GetTypeByMetadataName(typeName) ?? throw new InvalidOperationException($"The fixture declares {typeName}"));
      }

      return types;
   }

   private static int Line(Location location) => location.GetLineSpan().StartLinePosition.Line + 1;

   private static int Column(Location location) => location.GetLineSpan().StartLinePosition.Character + 1;
}
