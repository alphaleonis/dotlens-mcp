# dotlens-5jbi — reflection

## Execution
- GetDiagnosticsTool.GetFullProjectPath resolves a relative projectPath against the solution snapshot's directory (Path.GetFullPath(Path.Combine(...))) and normalizes a fully qualified one; no containment check. A `\0` guard keeps PROJECT_NOT_FOUND for such paths (Path.GetFullPath throws on it). Commit 6c024b4.
- Tests in GetDiagnosticsProjectsTests (AdhocWorkspace with a solution file path): relative, `./`, `..`, absolute, outside project by `../` and absolute, three not-found paths. Red 5/19, green 19/19; no existing expectation changed.
- Review (bugs, CODE_REVIEW_2026-12-06_03-22-16): APPROVED, no findings. The conductor fixed the `<returns>` doc to name the no-solution-file null.
- VERIFY: just check 3234 passed, 2 skipped.

## Open questions (filed: dotlens-is1s)

### Check a `../` projectPath against a real MSBuild-loaded solution
- **Kind:** manual-check
- **From:** dotlens-5jbi; GetDiagnosticsTool.GetFullProjectPath
- **What happened:** The tests use AdhocWorkspace, where the test sets each project's FilePath. Nobody checked that MSBuildWorkspace gives a project included from outside the solution directory a normalized full FilePath (no `..` segments); if it does not, the `../` lookup misses it.
- **How to check:** Load a solution whose .slnx includes a project by `../` (or the CrossFramework fixture if it does), then call get_diagnostics with `projectPath` set to that relative path, using a build of this branch.
- **Passing looks like:** The project's diagnostics come back, not PROJECT_NOT_FOUND.
