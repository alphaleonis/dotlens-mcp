namespace DotLens.Tests.Integration;

/// <summary>
/// A workspace loaded with a net10.0 fixture project that references a netstandard2.0 library, so the two projects see
/// the framework types through different reference assemblies.
/// </summary>
public sealed class CrossFrameworkFixtureWorkspace() : StandaloneFixtureWorkspace("CrossFrameworkTestProject");
