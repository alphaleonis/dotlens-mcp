# Base calls, hiding, cross-framework overrides — dotlens-5i3f, dotlens-n501, dotlens-ha3g (2026-11-23)

## Acceptance results

- [run] find_callers: base calls only under their bound member; hiding-member calls dropped; parity tests have no known differences. find_references / analyze_change_impact unchanged vs before (rename-oriented).
- [run] ha3g: cross-framework Dispatch entries (new CrossFramework fixture projects).
- [run] full suite: 3071/3071.

Commit c2997bd. Review: bugs APPROVED, 1 Medium (base rule hid rename-impact sites) + 2 Low → fixed (UseScope References/Calls); fix-verifier ADDRESSED.

## Deviations

- The nibs asked for find_references to follow find_callers; it does not (review finding): find_references lists every use a rename touches, and Roslyn's rename does rename hiding members when nothing overrides the base. Filed dotlens-gyjx for that rename behavior.

## Follow-ups

- dotlens-d8wg, dotlens-qvcj, dotlens-gyjx. Remaining over-reports not filed (operator prefers permissive): find_references sibling-implementation cascade (pinned by a CSharp15 test), `Moved?.Invoke()` under an overriding event, `g.M(2)` on G<int> under GO.M.
