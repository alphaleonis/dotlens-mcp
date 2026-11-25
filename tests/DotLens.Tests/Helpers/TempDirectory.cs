namespace DotLens.Tests.Helpers;

/// <summary>
/// A new directory under the temporary directory, deleted with its contents on dispose.
/// </summary>
public sealed class TempDirectory : IDisposable
{
   public TempDirectory()
   {
      FullPath = Path.Combine(Path.GetTempPath(), $"DotLensTests_{Guid.NewGuid():N}");
      Directory.CreateDirectory(FullPath);
   }

   public string FullPath { get; }

   /// <summary>
   /// Whether the directory's file system keeps apart two names that differ only in letter case.
   /// </summary>
   public bool RespectsCase
   {
      get
      {
         var probe = Path.Combine(FullPath, "case-probe");
         File.WriteAllText(probe, "");
         try
         {
            return !File.Exists(Path.Combine(FullPath, "CASE-PROBE"));
         }
         finally
         {
            File.Delete(probe);
         }
      }
   }

   /// <summary>
   /// Writes a file at a path relative to the directory, with '/' separators, and returns its full path.
   /// </summary>
   public string Write(string relativePath, string content)
   {
      var path = Path.Combine(FullPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
      Directory.CreateDirectory(Path.GetDirectoryName(path) ?? FullPath);
      File.WriteAllText(path, content);
      return path;
   }

   public void Dispose() => Directory.Delete(FullPath, recursive: true);
}
