using System.Text;
using DotLens.Infrastructure;
using Xunit;

namespace DotLens.Tests.Infrastructure;

public class ProjectFileLineEndingTests
{
   [Theory]
   [InlineData("<Project>\n</Project>\n", "<A>\r\n<B>\n", "<A>\n<B>\n")]
   [InlineData("<Project>\r\n</Project>\r\n", "<A>\r\n<B>\n", "<A>\r\n<B>\r\n")]
   [InlineData("<Project>\r\n</Project>\n", "<A>\r\n<B>\n", "<A>\r\n<B>\n")]
   [InlineData("<Project></Project>", "<A>\r\n<B>\n", "<A>\r\n<B>\n")]
   [InlineData("<Project>\n</Project>", "<A>\u2028<B>\r\n", "<A>\u2028<B>\n")]
   [InlineData("<Project>\r\n</Project>", "<A>\r<B>\n", "<A>\r<B>\r\n")]
   public void WithLineEndingsOfThis_GivesTheTextTheProjectFilesLineEnding(string projectText, string text, string expected)
   {
      var items = ProjectFileCompileItems.Parse("App.csproj", Encoding.UTF8.GetBytes(projectText));

      Assert.Equal(expected, items.WithLineEndingsOfThis(text));
   }
}
