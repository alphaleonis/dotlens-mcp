using DotLens.Infrastructure;

namespace DotLens.Tools.Shared;

/// <summary>
/// Selects the projects that a tool's project-name parameter names.
/// </summary>
public static class ProjectFilter
{
   /// <summary>
   /// Returns the projects whose name equals <paramref name="projectName"/>, ignoring case.
   /// </summary>
   /// <remarks>
   /// A project that targets several frameworks loads once per target, named like <c>Name(net10.0)</c>, so its plain
   /// name matches none of them.
   /// </remarks>
   /// <param name="projectName">The project's name, or null or empty for every project.</param>
   /// <returns>The projects in solution order, at least one when a name is given.</returns>
   /// <exception cref="ToolException">Thrown with PROJECT_NOT_FOUND when no project has the name.</exception>
   public static IReadOnlyList<Project> Select(Solution solution, string? projectName)
   {
      if (string.IsNullOrEmpty(projectName))
         return solution.Projects.ToList();

      var projects = solution.Projects
         .Where(p => p.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase))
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
}
