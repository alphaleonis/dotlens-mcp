using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers which members of a record find_unused_code counts as read by the record's generated Deconstruct.
/// </summary>
public class UsageAnalysisDeconstructionTests
{
   /// <summary>
   /// Live.Run deconstructs DeconstructedName, and CustomDeconstructedName through its hand-written Deconstruct, which
   /// reads no At. It reads UndeconstructedName.Text without a deconstruction. Each record writes its Equals,
   /// GetHashCode and PrintMembers, so no generated Equals or ToString reads At. See
   /// UsageAnalysis.GetGeneratedDeconstructReadersAsync.
   /// </summary>
   [Fact]
   public async Task FindUnused_RecordsThatNothingDeconstructs_ReportsTheirUnreadPositionalProperties()
   {
      var unused = await UsageAnalysisSource.FindUnusedAsync(
         """
         internal sealed record DeconstructedName(string Text, int At)
         {
            public bool Equals(DeconstructedName? other) => ReferenceEquals(this, other);

            public override int GetHashCode() => 0;

            private bool PrintMembers(System.Text.StringBuilder builder) => false;
         }

         internal sealed record UndeconstructedName(string Text, int At)
         {
            public bool Equals(UndeconstructedName? other) => ReferenceEquals(this, other);

            public override int GetHashCode() => 0;

            private bool PrintMembers(System.Text.StringBuilder builder) => false;
         }

         internal sealed record CustomDeconstructedName(string Text, int At)
         {
            public void Deconstruct(out string Text, out int At)
            {
               Text = this.Text;
               At = 0;
            }

            public bool Equals(CustomDeconstructedName? other) => ReferenceEquals(this, other);

            public override int GetHashCode() => 0;

            private bool PrintMembers(System.Text.StringBuilder builder) => false;
         }

         public static class Live
         {
            public static int Run()
            {
               var (text, at) = new DeconstructedName("a", 1);
               var count = text.Length + at;
               count += new UndeconstructedName("b", 2).Text.Length;
               var (customText, customAt) = new CustomDeconstructedName("c", 3);
               return count + customText.Length + customAt;
            }
         }
         """,
         "DeconstructedName",
         "UndeconstructedName",
         "CustomDeconstructedName");

      Assert.Equal(["UndeconstructedName.At", "CustomDeconstructedName.At"], unused);
   }
}
