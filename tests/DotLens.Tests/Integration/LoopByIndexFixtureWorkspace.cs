namespace DotLens.Tests.Integration;

/// <summary>
/// A workspace loaded with a project whose foreach loops the compiler runs by index, beside loops that call an
/// enumerator.
/// </summary>
/// <remarks>
/// The project has its own solution because each loop over an array binds to IEnumerator.MoveNext and Current, which
/// would change what the other fixtures list under those members.
/// </remarks>
public sealed class LoopByIndexFixtureWorkspace() : StandaloneFixtureWorkspace("LoopByIndexTestProject");
