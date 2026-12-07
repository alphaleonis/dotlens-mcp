using DotLens.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace DotLens.Tests.Infrastructure;

/// <summary>
/// Covers how <see cref="PathUtils.NameSameFile(SyntaxTree, SyntaxTree)"/> decides whether two paths that differ
/// only in letter case name one file, and the spelling lookup it reads the disk with.
/// </summary>
public class PathUtilsFileIdentityTests
{
   private static readonly string Root = Path.GetPathRoot(Path.GetTempPath()) ?? throw new InvalidOperationException("The temporary path has a root");

   private static string Under(params string[] segments) => Path.Join([Root, .. segments]);

   [Fact]
   public void ResolveSpelling_CaseSensitiveDirectoryWithFooAndfoo_ResolvesEachToItself()
   {
      var listing = Listing((Root, ["repo"]), (Under("repo"), ["Foo.cs", "foo.cs"]));

      Assert.Equal(
         [Under("repo", "Foo.cs"), Under("repo", "foo.cs")],
         [PathUtils.ResolveSpelling(Under("repo", "Foo.cs"), listing), PathUtils.ResolveSpelling(Under("repo", "foo.cs"), listing)]);
   }

   [Fact]
   public void ResolveSpelling_CaseInsensitiveDirectoryWithLibraryReachedAsLIBRARY_ResolvesToLibrary()
   {
      var listing = Listing((Root, ["repo"]), (Under("repo"), ["Library.cs"]));

      Assert.Equal(
         [Under("repo", "Library.cs"), Under("repo", "Library.cs")],
         [PathUtils.ResolveSpelling(Under("repo", "LIBRARY.cs"), listing), PathUtils.ResolveSpelling(Under("repo", "Library.cs"), listing)]);
   }

   [Fact]
   public void ResolveSpelling_DirectorySegmentsDifferInCase_ResolvesEachSegment()
   {
      var listing = Listing((Root, ["Repo"]), (Under("Repo"), ["Shared"]), (Under("Repo", "Shared"), ["Library.cs"]));

      Assert.Equal(Under("Repo", "Shared", "Library.cs"), PathUtils.ResolveSpelling(Under("REPO", "shared", "LIBRARY.cs"), listing));
   }

   [Fact]
   public void ResolveSpelling_MissingFile_ReturnsNull()
   {
      var listing = Listing((Root, ["repo"]), (Under("repo"), ["Other.cs"]));

      Assert.Null(PathUtils.ResolveSpelling(Under("repo", "Library.cs"), listing));
   }

   /// <summary>
   /// FOO.CS matches both entries ignoring case and neither exactly.
   /// </summary>
   [Fact]
   public void ResolveSpelling_SeveralEntriesMatchIgnoringCase_ReturnsNull()
   {
      var listing = Listing((Root, ["repo"]), (Under("repo"), ["Foo.cs", "foo.cs"]));

      Assert.Null(PathUtils.ResolveSpelling(Under("repo", "FOO.CS"), listing));
   }

   [Fact]
   public void ResolveSpelling_DirectoryThatCannotBeListed_ReturnsNull()
   {
      var listing = Listing((Root, ["repo"]));

      Assert.Null(PathUtils.ResolveSpelling(Under("repo", "Foo.cs"), listing));
   }

   [Fact]
   public void ResolveSpelling_RelativePath_ReturnsNull()
   {
      var listing = Listing((Root, ["repo"]), (Under("repo"), ["Foo.cs"]));

      Assert.Null(PathUtils.ResolveSpelling(Path.Join("repo", "Foo.cs"), listing));
   }

   [Fact]
   public void NameSameFile_PathsNotOnDiskDifferingInCase_AreOneFile()
   {
      var directory = Path.Combine(Path.GetTempPath(), $"DotLensTests_{Guid.NewGuid():N}");

      Assert.True(PathUtils.NameSameFile(Tree(Path.Combine(directory, "Library.cs")), Tree(Path.Combine(directory, "LIBRARY.cs"))));
   }

   [Fact]
   public void NameSameFile_PathsDifferingBeyondCase_AreTwoFiles()
   {
      var directory = Path.Combine(Path.GetTempPath(), $"DotLensTests_{Guid.NewGuid():N}");

      Assert.False(PathUtils.NameSameFile(Tree(Path.Combine(directory, "Library.cs")), Tree(Path.Combine(directory, "Libraries.cs"))));
   }

   [Fact]
   public void NameSameFile_FooAndfooOnCaseSensitiveDisk_AreTwoFiles()
   {
      using var directory = new TempDirectory();
      Assert.SkipUnless(directory.RespectsCase && !OperatingSystem.IsWindows(), "Needs a file system that respects letter case, off Windows.");
      var upper = directory.Write("Foo.cs", "");
      var lower = directory.Write("foo.cs", "");

      Assert.False(PathUtils.NameSameFile(Tree(upper), Tree(lower)));
      Assert.NotEqual(PathUtils.GetFileIdentity(Tree(upper)), PathUtils.GetFileIdentity(Tree(lower)));
   }

   /// <summary>
   /// The disk holds only Library.cs, so LIBRARY.cs names no file there.
   /// </summary>
   [Fact]
   public void NameSameFile_OtherSpellingOfFileOnCaseSensitiveDisk_AreTwoFiles()
   {
      using var directory = new TempDirectory();
      Assert.SkipUnless(directory.RespectsCase && !OperatingSystem.IsWindows(), "Needs a file system that respects letter case, off Windows.");
      var path = directory.Write("Library.cs", "");

      Assert.False(PathUtils.NameSameFile(Tree(path), Tree(Path.Combine(directory.FullPath, "LIBRARY.cs"))));
   }

   [Fact]
   public void NameSameFile_OtherSpellingOfFileOnCaseInsensitiveDisk_AreOneFile()
   {
      using var directory = new TempDirectory();
      Assert.SkipWhen(directory.RespectsCase, "Needs a file system that ignores letter case.");
      var path = directory.Write("Library.cs", "");
      var other = Path.Combine(directory.FullPath, "LIBRARY.cs");

      Assert.True(PathUtils.NameSameFile(Tree(path), Tree(other)));
      Assert.Equal(PathUtils.GetFileIdentity(Tree(path)), PathUtils.GetFileIdentity(Tree(other)));
   }

   private static SyntaxTree Tree(string path) => CSharpSyntaxTree.ParseText("", path: path);

   /// <summary>
   /// Returns a listing that knows only the given directories, each by its full path as the disk spells it.
   /// </summary>
   private static Func<string, IReadOnlyCollection<string>?> Listing(params (string Directory, string[] Entries)[] directories)
   {
      var byDirectory = directories.ToDictionary(d => d.Directory, d => (IReadOnlyCollection<string>)d.Entries, StringComparer.Ordinal);
      return directory => byDirectory.GetValueOrDefault(directory);
   }
}
