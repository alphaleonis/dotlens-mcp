using DotLens.Infrastructure;

namespace DotLens.Tools.Shared;

/// <summary>
/// Selects the projects that a tool's project-name parameter names.
/// </summary>
public static class ProjectFilter
{
   /// <summary>
   /// Returns the projects that <paramref name="projectName"/> names, ignoring case.
   /// </summary>
   /// <remarks>
   /// A project file that targets several frameworks loads once per target, named like <c>Name(net10.0)</c>. The plain
   /// name of the file selects every one of those projects, and a name with the framework selects only that one.
   /// </remarks>
   /// <param name="projectName">The project's name, or null or empty for every project.</param>
   /// <returns>The projects in solution order, at least one when a name is given.</returns>
   /// <exception cref="ToolException">Thrown with PROJECT_NOT_FOUND when no project has the name.</exception>
   public static IReadOnlyList<Project> Select(Solution solution, string? projectName)
   {
      if (string.IsNullOrEmpty(projectName))
         return solution.Projects.ToList();

      var projects = solution.Projects
         .Where(p => p.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase) || IsTargetFrameworkOf(p, projectName))
         .ToList();

      if (projects.Count == 0)
      {
         throw new ToolException(
            ErrorCodes.ProjectNotFound,
            $"Project not found: {projectName}",
            $"Available projects: {string.Join(", ", solution.Projects.Select(p => p.Name))}");
      }

      return projects;
   }

   private static bool IsTargetFrameworkOf(Project project, string projectFileName) =>
      project.FilePath is { } path
      && EvaluatedCompileItems.TargetFrameworkFromName(project, path) is not null
      && Path.GetFileNameWithoutExtension(path).Equals(projectFileName, StringComparison.OrdinalIgnoreCase);
}
