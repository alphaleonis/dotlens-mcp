# dotlens-8g07 — loops the compiler runs by index list no enumerator calls in the call tools

## Execution
- Series implementer, test-first. `ImplicitCalls.LoopsByIndex` holds the rule (array incl. multi-dimensional, string, Span/ReadOnlySpan by type, inline array); `ImplicitCallSite.IsRun` on the scan; a filter on Roslyn's caller path matching only the loop's own foreach keyword; analyze_method's callers filtered the same way (they come from find_references, which still lists the loops — a defect in the specified behavior, fixed in the branch).
- IL read with ilspycmd for each loop shape; `GetModelAsync` switched to the document's cached model after the compilation model made warm find_callers on IEnumerator.MoveNext ~940 ms (back to ~250 ms).
- find_unused_code needed no change (it counts through find_references); the CHANGELOG claim was dropped.
- Differential over 11 fixture solutions: call tools only lost lines (1694, 36 sites, all index-run loops); find_references and find_unused_code unchanged.
- Expectation change: OutgoingCallsParityTests, 15 array-loop sites leave find_callers on ParityOneCursor.MoveNext (kept on the find_references side).
- The spec's `*LoopByIndex*FindReferences*` filter could match nothing (mid-pattern wildcard); reworded to `*FindReferences_LoopByIndex*` before dispatch.

## Review (bugs, CODE_REVIEW_2026-12-07_00-02-24)
- APPROVED, 1 Medium (confirmed): a source System.Span<T> polyfill without a ref indexer or Length runs its enumerator, but the rule dropped it. Fixed test-first (collection type, int Length, ref / ref readonly int indexer; 7 variants checked against IL). Fix-verifier: ADDRESSED; its question whether a metadata indexer is named `this[]` is settled by the BCL span cases passing in the full suite.
- Noted, not filed: find_references lists Dispose for span loops but not array/string loops (pre-existing, rare); FeedLoop through IEnumerator.MoveNext under CharEnumerator/Span enumerator (pre-existing permissive over-report).

## Acceptance
- [run] `*LoopByIndex*` 51/51 ✓; `*FindReferences_LoopByIndex*` 3/3 ✓; OutgoingCallsParityTests 182/182 ✓; RoslynCallerParityTests 1/1 ✓.
- [run] `just check`: build succeeded; 3326 tests, 3324 passed, 2 skipped ✓. Commit b8c1f9b.

## Open questions
None.
