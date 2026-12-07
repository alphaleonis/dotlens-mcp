# dotlens-25bs, dotlens-m7q5, dotlens-k3zv — files that a tool adds, removes, renames or moves

## Execution
- Review group, one implementer, one commit per item (f0d6b6b, 7e3f0ba, 4c7e976), plus 69e8875 (MSBuild evaluation reads standard output only) and the review fixes (a1770e5).
- m7q5: the implementer stopped at two existing assertions that pinned the bug. The conductor read both, saw that the spec decides them, and approved exactly those two lines.
- 69e8875 is beyond the specs. The implementer saw 0 to 2 failures per run of the group's tests and traced one to the evaluation parsing stderr as JSON. Fixed here because m7q5 and k3zv rest on those evaluations and `just test` would fail at random.
- k3zv: a move onto an existing file is refused, where the spec kept today's silent overwrite.

## Review (bugs)
- Iteration 1 (CODE_REVIEW_2026-12-07_21-00-44), APPROVED with 3 Medium: a comment-only ItemGroup deleted from the project file; two renames to one path lose a file; an action that renames every framework's copy throws. All fixed test-first.
- Iteration 2 (CODE_REVIEW_2026-12-07_21-23-10), APPROVED with 2 Medium, 1 Low. Fixed: a removal-only change restored old project file bytes over a newer edit. Left alone: #2 (only a third-party action reaches it) and #3 (a project file reformatted when a reference also changes).
- fix-verifier on the last fix: ADDRESSED, by reading.

## Acceptance
- [run] `*AddedOrRemovedFile*` 12, `*ChangedFileType*` 4, `*AddedFileInEveryFramework*` 18, `*ApplyChanges_AddDocument*` 11, `*RenamesOrMovesAFile*` 47, `*RenameOrMoveOfASharedFile*` 4: all pass ✓
- [run] `just test`: 3739 tests, 3737 passed, 2 skipped ✓

## Open questions
None.
