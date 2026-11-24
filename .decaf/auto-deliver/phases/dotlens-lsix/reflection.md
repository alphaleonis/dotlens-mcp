# Recursion call graph families — dotlens-lsix (2026-11-24)

## Acceptance results

- [run] GetCalledMethods_CompilerInsertedCalls, Cognitive_RecursionCycleRunsThroughUsingsPatternsAndBuilders, grep: pass.
- [manual] remarks: verified by reviewer inspection (lower confidence) — held below.
- [run] full suite: 3123/3123.

Commit 5d925fd. Review: bugs APPROVED, 1 Medium (gate untested closed) + 1 Low (cache) → fixed; two leads (CFG on error code; using in a base-argument lambda) checked, not real, pinned by tests; fix-verifier ADDRESSED.

## Open questions (filed: dotlens-u0ov)

### The recursion call graph remarks match its behavior
- **Kind:** manual-check
- **From:** dotlens-lsix; `AnalysisHelpers.FindRecursionCycleMembers` / `GetCycleMembers` remarks, `GetDisposeTarget`
- **What happened:** The nib's [manual] criterion asks that the remarks list every family the graph links, including the interface-implementation rule, and no longer claim using or Add link to nothing. The reviewer read them against the code and found them accurate; the operator-true/false, query and interpolated-handler sentences repeat the nib's "already linked" list and were not re-probed.
- **How to check:** Read the remarks on `FindRecursionCycleMembers` in `src/DotLens/Tools/Analysis/AnalysisHelpers.cs` and `GetDisposeTarget`.
- **Passing looks like:** every family in the nib's list is named; no sentence says using or Add link to nothing; the Dispose mapping to the static type's implementation is stated.
