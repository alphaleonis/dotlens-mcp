# dotlens-ra4w — refuse a rename whose generator keeps the old name of the generated part

## Execution
- Series single agent, tdd. Phase 2 explorer skipped: the z8tp implementer's report already mapped RenameRefusal, the generators and the rename flow.
- `RenameRefusal.FindKeptByGeneratorAsync(symbol, newName, solution, renameAsync, ct)`: gate on a generated declaration; compile the gated projects of the renamed solution; refuse when the old declaration ID still resolves to a generated declaration. rename_symbol passes its own renamed solution; analyze_change_impact runs `RenameSymbolTool.RenameAsync` (now internal) for gated symbols only.
- Before review, sent back once for an in-scope gap the implementer named: a ToolException from the rename in analyze_change_impact now gives isSafe:false with its message (dotlens-50fn rule), tested through the copy-merge refusal on a file linked into two projects.
- Generated file names are the generators' real ones (`Gen.g.cs`, `Fixed.g.cs`, `Hooks.g.cs`), not the probe table's `GenHalf.g.cs`.
- Hooks.* (generated partial definition, source implementation), which z8tp left unrefused, is refused here.

## Review (bugs)
- Iteration 1 (CODE_REVIEW_2026-12-07_17-23-10), NEEDS_CHANGES: High — a rename by position on a constructor or destructor bypassed the check (the lookup gives the method; the rename renames the type); Medium — the check ran for namespaces and refused a rename that compiles. Both fixed test-first (constructors/destructors checked as their type; check limited to named types, methods, properties, events).
- Iteration 2 (CODE_REVIEW_2026-12-07_17-31-39, re-review of the fix round), APPROVED with 1 Medium: limiting the kinds also lets through a namespace rename that splits a partly generated type (refused by iteration 1's code, not by main). Deferred under the scope rule (a new deciding procedure) as draft dotlens-9vb3, with the pre-existing type-parameter case the review parked.

## Acceptance
- [run] `*GeneratorKeepsTheName*` 20/20 ✓; `*GeneratorFollowsTheName*` 7/7 ✓.
- [run] `just test`: 3432 tests, 3430 passed, 2 skipped ✓.

## Open questions
None.
