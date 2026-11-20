namespace DotLens.Tests.Integration;

/// <summary>
/// A workspace loaded with a project whose records live code reads only through their generated equality.
/// </summary>
/// <remarks>
/// The project has its own solution because a live call of Equals or GetHashCode makes every override of it count as
/// called, which would change the results of the other unused-code fixtures.
/// </remarks>
public sealed class RecordEqualityFixtureWorkspace() : StandaloneFixtureWorkspace("RecordEqualityTestProject");
