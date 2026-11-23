# Ref structs, repeated receiver parameters, contravariant arrays — dotlens-9q1v, dotlens-m7tm, dotlens-chjd (2026-11-23)

## Acceptance results

- 9q1v [run]: explicit calls through interface/object/class receivers no longer reach ref struct members in the four tools; setters and indexers covered.
- m7tm [run]: reproduced and fixed (one binding per receiver type parameter).
- chjd [run]: the IIn<X[]> class is checked exactly (probe2 corpus 72 → 0).
- Differential vs main over seven corpora: 0 drops in the implementer's runs. The capped review then found drops its corpora missed (receivers declared inside the implementing generic type; tuple names), filed as dotlens-hbf5.
- [run] full suite: 2933/2933.

Commit 79a6972. Reviews: bugs (3 High — ref struct setters lost callers; nested implementing parameters not wildcards; known difference without a nib) → fixed, filed dotlens-1f53, dotlens-clef, dotlens-kogc; bugs re-review: APPROVED, 2 Medium + an m7tm-scope gap → fixed; bugs roster=3 at the cap: NEEDS_CHANGES — 1 High (type parameters merged by symbol, regression vs main), 1 Medium (single-step Substitute, order dependence), minors (one fixed by the conductor; tuple names drop vs main) → filed dotlens-hbf5, dotlens-f051, first in order.

## Deviations

- The branch again carries a known regression against main (dotlens-hbf5) until the next lap closes it.
- `?[` element bindings now go through the explicit-use filter (beyond 9q1v; reviewer confirmed correct).
