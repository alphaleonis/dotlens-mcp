namespace DotLens.Tests.Integration;

/// <summary>
/// A workspace loaded with a project whose records live code reads only through their generated ToString.
/// </summary>
/// <remarks>
/// The project has its own solution because a live call of ToString makes every ToString override count as called,
/// which would change the results of the other unused-code fixtures.
/// </remarks>
public sealed class RecordFormattingFixtureWorkspace() : StandaloneFixtureWorkspace("RecordFormattingTestProject");
