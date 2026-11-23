# Linear inserted-call targets — dotlens-7o4b (2026-11-23)

## Acceptance results

- [run] 200 vs 2000 classes: ~10x (was ~75x); exact target set.
- [run] full suite: 2994/2994.

Commit 861e15f. Review: bugs APPROVED, 1 Low (comment) → fixed by the conductor. Differential: 0 differences over 6,955 lookups.

## Deviations

- The timing test's bound has about 1.8x headroom under load (reviewer); it passed in the full suite. If it flakes, widen the bound rather than retry.
