# dotlens-ou0x — ToString override over-counting (2026-11-20)

## Acceptance results

Executed: `UsageAnalysisDispatchTests` (receiver-dispatch table for object virtuals, user virtual/abstract and interface members, base calls, generics, structs, tuples) and `UnusedCodeFixtureTests` with a new live ToString call on unrelated types in UnusedCodeTestProject (`UnrelatedToString.cs`): `DeadHandle.Describe` (DispatchRoots.cs:26) stays reported.
- [run] full suite (`--max-threads 8`): 2204 passed, 3 skipped (dynamic receivers, dotlens-r1yq), 0 failed.

Commit abd8456. Reviews: bugs (APPROVED, 1 Medium: nested tuple deconstruction lost the override's receiver) → fixed; fix-verifier: ADDRESSED, no breakage.

## Deviations

- The dispatch rule applies to find_unused_code only; find_references and find_callers keep listing sibling overrides' explicit calls as Roslyn cascades them.
- Three dynamic-receiver cases are skipped tests citing dotlens-r1yq (a pre-existing gap: Roslyn reports no reference for dynamic calls).

## Follow-ups

- dotlens-r1yq — calls on a dynamic receiver are not counted (pre-existing, severe direction).
- dotlens-3wxk — a ToString override formatted only through a base type or object can be reported unused (pre-existing).
Both filed at the project root.

## Open questions

None.
