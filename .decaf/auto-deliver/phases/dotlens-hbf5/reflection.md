# Same-symbol type parameters and binding chains — dotlens-hbf5, dotlens-f051 (2026-11-23)

## Acceptance results

- hbf5 [run]: Keyed/Wrap/PTup listed again; regression vs main closed. Corpora: 0 drops vs main.
- f051 [run]: chains resolve the same in every order; corpora: 0 order dependence.
- [run] full suite: 2935/2935.

Commit 246e041. Operator decision B mid-lap: kogc and 1f53 scrapped, the constraint rule frozen, one-sentence limitation added to four tool descriptions. Reviews: bugs (1 High — dynamic vs object dropped a main case; 1 Medium — GetAliases slowdown) → fixed; bugs re-review (1 High — dynamic failed new(), order dependence and drops) → fixed with one normalization, plus CanJoin for an order dependence HEAD had; bugs roster=3: APPROVED, 2 Minor → fixed by the conductor.

## Deviations

- Two lines of the scrapped kogc were kept, because the frozen rule forbids order dependence.
- The branch no longer carries a known regression against main.
