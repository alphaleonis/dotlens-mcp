# dotlens-wtfc — count each edit of a rename, code action or fix-all as its own change

## Execution
- Series single agent, tdd. The one-call switch (`GetTextChanges` → `Document.GetTextChangesAsync`) at the three sites; no expectation in the suite pinned changeCount 1.
- Deviation, kept through review: the raw diff lists only differing characters (`"" → "n"` for `Take` → `Taken`), which does not describe the renamed name the spec asks for, so rename_symbol's preview widens each change to its name. First by reusing `WidenToTokens` (merge-oriented; wrong, see review), then a preview-specific `WidenToNames` plus `SplitByToken`.
- apply_code_action and fix_all only report a count, so they take the raw diff; close edits of one action can merge into one change (count can be below a hand count, never a whole file). Not pinned.

## Review (bugs)
- Iteration 1 (CODE_REVIEW_2026-12-07_17-49-16), NEEDS_CHANGES: High — `WidenToTokens` merged names one token apart (`Take(Take(1))`, `Next.Next`, `Dictionary<Node,Node>`) for prefix/suffix renames; Medium — insertions picked up the neighbor token (`.ReTake` at the dot; `Take(`), pinned by the implementer's own test. Fixed test-first with `WidenToNames` (overlap-only grouping).
- Iteration 2 (CODE_REVIEW_2026-12-07_17-59-08), NEEDS_CHANGES: High — a doc-comment diff can be one raw change across several names. Fixed test-first with `SplitByToken` (descendIntoTrivia), falling back to the widened change.
- Iteration 3 (cap): fix-verifier ADDRESSED. Awareness (Low): `SplitByToken` has no guard on token order (unreachable on reading); a change `SplitByToken` cannot split may carry an unchanged neighbor identifier in its old/new text (replays correctly).
- Pre-existing, filed as draft dotlens-25bs: files a code action adds or removes are not listed.

## Acceptance
- [run] `*RenameSymbolChangeLocations*` 28/28 ✓; `*ChangeCount*` 4/4 ✓.
- [run] `just test`: 3464 tests, 3462 passed, 2 skipped ✓.

## Open questions (filed: dotlens-yy3q)

### rename_symbol's preview now runs its own name-widening and token-splitting step
- **Kind:** confirm
- **From:** dotlens-wtfc; `RenameSymbolTool.WidenToNames`, `GetInsertedName`, `GetNameStart`, `GetNameEnd`, `SplitByToken`
- **What happened:** The spec called this "the same one-line change" at three call sites. For rename_symbol, the one-line change lists only the characters that differ (renaming `Take` to `Taken` showed an insertion of `n` one column past the name), so the preview gained about 200 lines that widen each diff change to the whole name and split a change spanning several names (doc comments, names one token apart). Two review rounds found defects in the first versions; 28 location tests now pin it. Without it, counts are right only when the new name shares no prefix or suffix with the old one.
- **Options:**
  - A. Keep the widening and splitting — the preview lists each renamed name, as the acceptance's old text `Take` / new text `Renamed` reads; cost: more code in a file the reviews flag often.
  - B. Ask Roslyn for the rename locations instead (`Renamer.FindRenameLocationsAsync`) and build the preview from them — exact by construction, but a larger rework that a new item would plan.
  - C. Drop the widening and list the raw diff — simplest; counts and locations are off for prefix/suffix renames.
- **Recommendation:** A for this release: it passes every probe the reviews ran (about 40 shapes) and the full suite. B is the cleaner long-term design if the preview code keeps drawing findings; not probed whether Roslyn's rename locations cover the linked-copy merging rename_symbol does.
