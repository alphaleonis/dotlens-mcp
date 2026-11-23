# Constraint chains and ref-struct receivers — dotlens-zk42, dotlens-cyxr (2026-11-23)

## Acceptance results

- zk42 [run]: reproduced (Chain listed SInt, PairSame listed PDiff, ChainBox 11 types vs 3). Chains now list compiler-accepted types in the three tools; expectations from ~150,000 probe constructions over three rounds.
- cyxr [run]: reproduced and fixed for inserted calls (using/foreach/await), find_unused_code's implicit uses included.
- [run] full suite: 2907/2907.

Commit 2ff39ff. Reviews: bugs (1 High — exact bindings dropped variance/array-covariant types, regression vs HEAD) → fixed; bugs re-review (1 High — unbound parameters missed variance-reached types, order-dependent, regression vs main; 1 Medium — test pinned the explicit ref-struct false positive → filed dotlens-9q1v as a known difference) → fixed; bugs roster=3 re-review at the cap: NEEDS_CHANGES — 1 High (reference arrays under IList/ICollection dropped, regression vs main), 2 Medium (order dependence under the fallback; cap overflow hang). Per CLAUDE.md the cap findings became nibs dotlens-eg88, dotlens-a5ee, dotlens-nprv, placed first so they land on this branch before any merge.

## Deviations

- The branch carries a known regression against main (dotlens-eg88) between this commit and the next lap's fix; the integration branch must not merge before eg88 closes.

## Decisions

### Keep chasing exact constraint checks, or settle for a permissive rule?
- **Resolved 2026-11-23 by the operator: B.** dotlens-hbf5 and dotlens-f051 (regressions and order dependence) are fixed. dotlens-kogc and dotlens-1f53 are scrapped as accepted over-reports, and the tool descriptions state the limitation.
- **Kind:** decision
- **From:** dotlens-y8oe, dotlens-awel, dotlens-39sl, dotlens-zk42 and their follow-ups; `ReferenceSearch.MeetsConstraints`, `Resolve`, `MatchesArgument`
- **What happened:** Making the inserted-call target search list *exactly* the types the compiler accepts for type-parameter receivers has taken three groups today. Every group needed three review rounds, nearly every round found a regression in the previous fix (Nullable<T> interfaces, the Enum route, nested containing types, variance, arrays, constraint order, an overflow hang), and each group filed more follow-ups. The code is now a small constraint solver with candidate caps and a permissive fallback. The cases it settles are rare in real code (multi-level type-parameter bounds, variance across chains); the cost is complexity and regression risk in a helper that find_callers, find_references, get_outgoing_calls, analyze_method and find_unused_code share.
- **Options:**
  - A. Keep going — fix eg88/a5ee/nprv/m7tm and future edge cases exactly; correct but open-ended, and each round risks dropping real callers.
  - B. Fix the regressions against main (eg88, nprv), then freeze the rule: exact for single-level constraints, permissive (list the type) for anything a single level cannot settle; scrap the remaining over-report nibs (a5ee, m7tm) as accepted over-reports, documented in the tool descriptions.
  - C. Revert the chain solver (2ff39ff) to the per-parameter checks of 4e0dbbe plus a permissive rule for chains — less code, some over-reports return.
- **Recommendation:** B. A missed caller is worse than an extra one for these tools, and the permissive side has never dropped a caller. Not checked: how often multi-level bounds occur in real solutions.
