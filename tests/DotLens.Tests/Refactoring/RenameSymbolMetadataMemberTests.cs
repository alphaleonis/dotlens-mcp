using System.Collections.ObjectModel;
using DotLens.Infrastructure;
using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tools.Refactoring;
using DotLens.Tools.Shared;
using FakeItEasy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Refactoring;

/// <summary>
/// Covers rename_symbol on members that override or implement a member from metadata, which it refuses, and on members
/// that only hide one with new, which it renames.
/// </summary>
public class RenameSymbolMetadataMemberTests
{
   private static CancellationToken CT => TestContext.Current.CancellationToken;

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_OverrideOfAMemberFromMetadata_RefusesTheRename(bool preview)
   {
      const string source = """
public class Point
{
    public override string ToString() => "point";
}
public static class Uses
{
    public static string Run(Point point, object value) => point.ToString() + value.ToString();
}

""";

      await AssertRefusedAsync(
         source,
         new LookupByName { Name = "Point.ToString" },
         preview,
         "Cannot rename Point.ToString(): it overrides object.ToString(), which is declared in metadata and keeps its name. Under another name, Point.ToString() would no longer override object.ToString(), so the code would not compile. Nothing was renamed.");
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_PropertyOverrideOfAMemberFromMetadata_RefusesTheRename(bool preview)
   {
      const string source = """
public class AppException : System.Exception
{
    public override string Message => "app";
}

""";

      await AssertRefusedAsync(
         source,
         new LookupByName { Name = "AppException.Message" },
         preview,
         "Cannot rename AppException.Message: it overrides System.Exception.Message, which is declared in metadata and keeps its name. Under another name, AppException.Message would no longer override System.Exception.Message, so the code would not compile. Nothing was renamed.");
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_EventOverrideOfAMemberFromMetadata_RefusesTheRename(bool preview)
   {
      const string source = """
using System.Collections.ObjectModel;
using System.Collections.Specialized;

public sealed class LocalCollection : ObservableCollection<int>
{
    private NotifyCollectionChangedEventHandler? _handlers;

    public override event NotifyCollectionChangedEventHandler? CollectionChanged
    {
        add => _handlers += value;
        remove => _handlers -= value;
    }
}

""";

      await AssertRefusedAsync(
         source,
         new LookupByName { Name = "LocalCollection.CollectionChanged" },
         preview,
         "Cannot rename LocalCollection.CollectionChanged: it overrides System.Collections.ObjectModel.ObservableCollection<int>.CollectionChanged, which is declared in metadata and keeps its name. Under another name, LocalCollection.CollectionChanged would no longer override System.Collections.ObjectModel.ObservableCollection<int>.CollectionChanged, so the code would not compile. Nothing was renamed.");
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_ImplicitImplementationOfAMemberFromMetadata_RefusesTheRename(bool preview)
   {
      const string source = """
public sealed class Resource : System.IDisposable
{
    public void Dispose() { }
}
public static class Uses
{
    public static void Run(Resource resource) => resource.Dispose();
}

""";

      await AssertRefusedAsync(
         source,
         new LookupByName { Name = "Resource.Dispose" },
         preview,
         "Cannot rename Resource.Dispose(): it implements System.IDisposable.Dispose(), which is declared in metadata and keeps its name. Under another name, Resource.Dispose() would no longer implement System.IDisposable.Dispose(). Nothing was renamed.");
   }

   /// <summary>
   /// Resource.Dispose implements IDisposable.Dispose only for PooledResource, which derives from Resource.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_InheritedImplementationOfAMemberFromMetadata_RefusesTheRename()
   {
      const string source = """
public class Resource
{
    public void Dispose() { }
}
public sealed class PooledResource : Resource, System.IDisposable
{
}

""";

      await AssertRefusedAsync(
         source,
         new LookupByName { Name = "Resource.Dispose" },
         preview: true,
         "Cannot rename Resource.Dispose(): it implements System.IDisposable.Dispose(), which is declared in metadata and keeps its name. Under another name, Resource.Dispose() would no longer implement System.IDisposable.Dispose(). Nothing was renamed.");
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_ExplicitImplementationOfAMemberFromMetadata_RefusesTheRename(bool preview)
   {
      const string source = """
public sealed class Resource : System.IDisposable
{
    void System.IDisposable.Dispose() { }
}

""";

      await AssertRefusedAsync(
         source,
         new LookupByPosition { FilePath = FilePath("App.cs"), Line = 3, Column = 29 },
         preview,
         "Cannot rename Resource.System.IDisposable.Dispose(): it implements System.IDisposable.Dispose(), which is declared in metadata and keeps its name. An explicit implementation must have the name of the member it implements, so the code would not compile. Nothing was renamed.");
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_OverrideOfASourceOverrideOfAMemberFromMetadata_RefusesTheRename(bool preview)
   {
      const string source = """
public class Shape
{
    public override string ToString() => "shape";
}
public class Circle : Shape
{
    public override string ToString() => "circle";
}

""";

      await AssertRefusedAsync(
         source,
         new LookupByName { Name = "Circle.ToString" },
         preview,
         "Cannot rename Circle.ToString(): it overrides object.ToString(), which is declared in metadata and keeps its name. Under another name, Circle.ToString() would no longer override object.ToString(), so the code would not compile. Nothing was renamed.");
   }

   /// <summary>
   /// X.Dispose implements both IA.Dispose and IDisposable.Dispose, so the rename of IA.Dispose reaches it.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_InterfaceMemberWhoseImplementationImplementsAMemberFromMetadata_RefusesTheRename(bool preview)
   {
      const string source = """
public interface IA { void Dispose(); }
public sealed class X : IA, System.IDisposable
{
    public void Dispose() { }
}

""";

      await AssertRefusedAsync(
         source,
         new LookupByName { Name = "IA.Dispose" },
         preview,
         "Cannot rename IA.Dispose(): it would also rename X.Dispose(), which implements System.IDisposable.Dispose(). System.IDisposable.Dispose() is declared in metadata and keeps its name. Under another name, X.Dispose() would no longer implement System.IDisposable.Dispose(). Nothing was renamed.");
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_InterfaceMemberThatAMemberFromMetadataImplements_RefusesTheRename(bool preview)
   {
      const string source = """
using System.Collections.Generic;
public interface IClear { void Clear(); }
public sealed class C : List<int>, IClear { }
public static class Uses
{
    public static void Run(C c, IClear m, List<int> l)
    {
        c.Clear();
        m.Clear();
        l.Clear();
    }
}

""";

      await AssertRefusedAsync(
         source,
         new LookupByName { Name = "IClear.Clear" },
         preview,
         "Cannot rename IClear.Clear(): System.Collections.Generic.List<int>.Clear() implements it for C. System.Collections.Generic.List<int>.Clear() is declared in metadata and keeps its name. Under another name, IClear.Clear() would have no implementation in C, so the code would not compile. Nothing was renamed.");
   }

   /// <summary>
   /// IClear.Clear has a body, so under another name it becomes C's implementation and the code still compiles.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_InterfaceMemberWithABodyThatAMemberFromMetadataImplements_RefusesTheRename(bool preview)
   {
      const string source = """
using System.Collections.Generic;
public interface IClear { void Clear() { } }
public sealed class C : List<int>, IClear { }

""";

      await AssertRefusedAsync(
         source,
         new LookupByName { Name = "IClear.Clear" },
         preview,
         "Cannot rename IClear.Clear(): System.Collections.Generic.List<int>.Clear() implements it for C. System.Collections.Generic.List<int>.Clear() is declared in metadata and keeps its name. Under another name, a call of IClear.Clear() on a C would run a default implementation of IClear.Clear(), not System.Collections.Generic.List<int>.Clear(). Nothing was renamed.");
   }

   /// <summary>
   /// IClearAll implements IClear.Clear with a body, which under another name becomes C's implementation.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_InterfaceMemberWithAnInheritedBodyThatAMemberFromMetadataImplements_RefusesTheRename()
   {
      const string source = """
using System.Collections.Generic;
public interface IClear { void Clear(); }
public interface IClearAll : IClear { void IClear.Clear() { } }
public sealed class C : List<int>, IClearAll { }

""";

      await AssertRefusedAsync(
         source,
         new LookupByName { Name = "IClear.Clear" },
         preview: true,
         "Cannot rename IClear.Clear(): System.Collections.Generic.List<int>.Clear() implements it for C. System.Collections.Generic.List<int>.Clear() is declared in metadata and keeps its name. Under another name, a call of IClear.Clear() on a C would run a default implementation of IClear.Clear(), not System.Collections.Generic.List<int>.Clear(). Nothing was renamed.");
   }

   /// <summary>
   /// Both links IA.Clear to IClear.Clear, which List&lt;int&gt;.Clear implements for C.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_InterfaceMemberLinkedToOneThatAMemberFromMetadataImplements_RefusesTheRename()
   {
      const string source = """
using System.Collections.Generic;
public interface IA { void Clear(); }
public interface IClear { void Clear(); }
public sealed class Both : IA, IClear { public void Clear() { } }
public sealed class C : List<int>, IClear { }

""";

      await AssertRefusedAsync(
         source,
         new LookupByName { Name = "IA.Clear" },
         preview: true,
         "Cannot rename IA.Clear(): it would also rename IClear.Clear(), which System.Collections.Generic.List<int>.Clear() implements for C. System.Collections.Generic.List<int>.Clear() is declared in metadata and keeps its name. Under another name, IClear.Clear() would have no implementation in C, so the code would not compile. Nothing was renamed.");
   }

   /// <summary>
   /// P declares no ToString, so object.ToString implements IText.ToString for it.
   /// </summary>
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task RenameSymbol_InterfaceToStringThatAMemberFromMetadataImplements_RefusesTheRename(bool preview)
   {
      const string source = """
public interface IText { string ToString(); }
public sealed class P : IText { }

""";

      await AssertRefusedAsync(
         source,
         new LookupByName { Name = "IText.ToString" },
         preview,
         "Cannot rename IText.ToString(): object.ToString() implements it for P. object.ToString() is declared in metadata and keeps its name. Under another name, IText.ToString() would have no implementation in P, so the code would not compile. Nothing was renamed.");
   }

   [Fact]
   public async Task RenameSymbol_MemberThatHidesAMemberFromMetadataWithNew_RenamesItAndItsUses()
   {
      const string source = """
public class Label
{
    public new string ToString() => "label";
}
public static class Uses
{
    public static string Run(Label label, object value) => label.ToString() + value.ToString();
}

""";

      var renamed = await RenameAsync(source, new LookupByName { Name = "Label.ToString" }, "Describe");

      Assert.Equal(
         new Dictionary<string, string>
         {
            ["App.cs"] = """
public class Label
{
    public new string Describe() => "label";
}
public static class Uses
{
    public static string Run(Label label, object value) => label.Describe() + value.ToString();
}

""",
         },
         renamed);
   }

   /// <summary>
   /// Every member that Square.Name overrides or implements is in source, so the rename reaches all of them.
   /// </summary>
   [Fact]
   public async Task RenameSymbol_HierarchyWithoutAMemberFromMetadata_RenamesEveryMemberAndUse()
   {
      const string source = """
public interface INamed
{
    string Name();
}
public abstract class Shape : INamed
{
    public abstract string Name();
}
public class Square : Shape
{
    public override string Name() => "square";
}
public static class Uses
{
    public static string Run(INamed named, Shape shape, Square square) => named.Name() + shape.Name() + square.Name();
}

""";

      var renamed = await RenameAsync(source, new LookupByName { Name = "Square.Name" }, "Title");

      Assert.Equal(new Dictionary<string, string> { ["App.cs"] = source.Replace("Name()", "Title()", StringComparison.Ordinal) }, renamed);
   }

   private static async Task AssertRefusedAsync(string source, SymbolLookup target, bool preview, string expectedMessage)
   {
      var workspace = FakeWorkspace(CreateSolution(source));

      var exception = await Assert.ThrowsAsync<ToolException>(() => new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, "Renamed", preview, cancellationToken: CT));

      Assert.Equal(ErrorCodes.NotSupported, exception.Code);
      Assert.Equal(expectedMessage, exception.Message);
      A.CallTo(() => workspace.ApplyChanges(A<Solution>._, A<CancellationToken>._)).MustNotHaveHappened();
   }

   /// <summary>
   /// Returns the text of each file that a preview of the rename changes, by file name.
   /// </summary>
   private static async Task<Dictionary<string, string>> RenameAsync(string source, SymbolLookup target, string newName)
   {
      var solution = CreateSolution(source);
      var workspace = FakeWorkspace(solution);
      var result = await new RenameSymbolTool(workspace, new SymbolLookupService(workspace))
         .RenameSymbolAsync(target, newName, verbosity: ToolResultVerbosity.Full, cancellationToken: CT);

      Assert.True(result.Data.Preview);
      Assert.Equal(result.Data.TotalFiles, result.Data.Changes.Count);
      var texts = new Dictionary<string, string>();
      foreach (var file in result.Data.Changes)
      {
         var document = solution.Projects.SelectMany(project => project.Documents).First(document => document.FilePath == file.FilePath);
         var text = await document.GetTextAsync(CT);
         var changes = (file.Changes ?? throw new InvalidOperationException("Full verbosity lists the changes")).Select(change => new TextChange(
            TextSpan.FromBounds(Position(text, change.StartLine, change.StartColumn), Position(text, change.EndLine, change.EndColumn)),
            change.NewText ?? throw new InvalidOperationException("Full verbosity lists the new text")));
         texts.Add(Path.GetFileName(file.FilePath), text.WithChanges(changes).ToString());
      }

      return texts;

      static int Position(SourceText text, int? line, int? column) =>
         text.Lines.GetPosition(new LinePosition(
            (line ?? throw new InvalidOperationException("Full verbosity lists the span")) - 1,
            (column ?? throw new InvalidOperationException("Full verbosity lists the span")) - 1));
   }

   private static IWorkspace FakeWorkspace(Solution solution)
   {
      var workspace = A.Fake<IWorkspace>();
      A.CallTo(() => workspace.WriteLock).Returns(new AsyncLock());
      A.CallTo(() => workspace.Solution).Returns(solution);
      A.CallTo(() => workspace.EnsureSolutionLoaded()).Returns(solution);
      A.CallTo(() => workspace.IsSolutionLoaded).Returns(true);
      A.CallTo(() => workspace.UseAbsolutePaths).Returns(true);
      A.CallTo(() => workspace.FormatPath(A<string?>._)).ReturnsLazily((string? path) => path ?? "");
      A.CallTo(() => workspace.GetDocumentAsync(A<string>._, A<CancellationToken>._)).ReturnsLazily((string path, CancellationToken _) =>
         solution.Projects.SelectMany(project => project.Documents).First(document => document.FilePath == path));
      return workspace;
   }

   /// <summary>
   /// Returns a solution with one project that compiles <paramref name="source"/> as App.cs, with the core references
   /// and the assembly of <see cref="ObservableCollection{T}"/>.
   /// </summary>
   private static Solution CreateSolution(string source)
   {
      var projectId = ProjectId.CreateNewId();
      return new AdhocWorkspace().CurrentSolution
         .AddProject(ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            "App",
            "App",
            LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable),
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
            metadataReferences: [.. TestHelpers.CoreReferences, MetadataReference.CreateFromFile(typeof(ObservableCollection<>).Assembly.Location)]))
         .AddDocument(DocumentId.CreateNewId(projectId), "App.cs", SourceText.From(source), filePath: FilePath("App.cs"));
   }

   private static string FilePath(string fileName) => Path.Combine(Path.GetTempPath(), "RenameMetadataMember", "App", fileName);
}
