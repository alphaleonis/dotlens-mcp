using DotLens.Infrastructure.SymbolLookup;
using DotLens.Tests.Helpers;
using DotLens.Tools.Refactoring;
using Xunit;

namespace DotLens.Tests.Refactoring;

/// <summary>
/// Covers the change count of implement_missing_members: one change for each separate edit that it makes in a file.
/// </summary>
public class ImplementMissingMembersChangeCountTests
{
   private const string Folder = "ImplementMissingMembersChangeCount";

   private static CancellationToken CT => TestContext.Current.CancellationToken;

   /// <summary>
   /// Both members go into one block in the class body, so they make one edit.
   /// </summary>
   [Fact]
   public async Task ImplementMissingMembersChangeCount_OneInsertedBlock_CountsOneChange()
   {
      const string source = """
public interface IWork
{
    void Run();
    int Count();
}

public class Work : IWork
{
}

""";
      var workspace = InMemorySolution.FakeWorkspace(InMemorySolution.Create(Folder, ("App.cs", source)));

      var result = await new ImplementMissingMembersTool(workspace, new SymbolLookupService(workspace))
         .ImplementMissingMembersAsync(new LookupByName { Name = "Work" }, cancellationToken: CT);

      var file = Assert.Single(result.Data.ChangedFiles);
      Assert.Equal((InMemorySolution.FilePath(Folder, "App.cs"), 1), (file.FilePath, file.ChangeCount));
      Assert.Equal("""
public interface IWork
{
    void Run();
    int Count();
}

public class Work : IWork
{
    public int Count()
    {
        throw new System.NotImplementedException();
    }

    public void Run()
    {
        throw new System.NotImplementedException();
    }
}

""", file.NewText);
   }
}
