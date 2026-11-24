# zk42 cap findings — dotlens-eg88, dotlens-a5ee, dotlens-nprv (2026-11-23)

## Acceptance results

- eg88 [run]: ArrayCov/ArrayCovColl reached again; differential check vs main over two generated corpora: 0 drops.
- a5ee [run]: every constraint permutation (review probes, 120 orders of a budget-exhausting shape) gives the same listing; corpora: 0 order-dependent methods.
- nprv [run]: nine-argument receiver and the three-parameter repro finish promptly (warm 36 ms / 229 ms per search, the implementer's measurement; the tests use a 5 s hang guard and pin exact results). Cancellation is observed inside the search.
- [run] full suite: 2913/2913.

Commit c674a43. The known regression against main from 2ff39ff (eg88) is closed. Reviews: bugs (1 High — search still exponential and ignored cancellation, regression vs main) → fixed (budget, token, cache); bugs re-review: APPROVED, 2 Medium (budget re-introduced order dependence; vacuous cancellation test), 1 Low (timing) → fixed (canonical order); bugs roster=3: APPROVED, 2 Minor → fixed by the conductor.

## Deviations

- The differential oracle is ClassifyConversion over a finite pool, not full compilation; accepts were confirmed by compiling, rejections only within the pool.
- When the step budget runs out, the result can depend on type-parameter declaration order (permissive side only).

## Open questions (filed: dotlens-u0ov)

### The step budget's size was chosen without measurement on real solutions
- **Kind:** confirm
- **From:** dotlens-nprv; `ReferenceSearch.MaxSearchSteps` (20,000), `SearchContext`
- **What happened:** Each constraint check now stops after 20,000 search steps and answers "met" (lists the type). The number was picked so the review's repro and the nine-argument test finish in well under a second; a full-budget search takes about 70-130 ms. The budget resets per check, so one find_callers call over many types that each exhaust it could take a multiple of that. No real solution was measured.
- **Options:**
  - A. Keep 20,000 — exact answers for every corpus shape, bounded cost per check.
  - B. Lower it (e.g. 2,000) — faster worst case, more permissive over-reports on deep chains.
  - C. Add a per-call total budget on top — bounds a whole find_callers call, at the cost of results depending on which types are checked first.
- **Recommendation:** A, and revisit with dotlens-7o4b's performance work, which measures the inserted-call target search. Not checked: cost on a large real solution.
