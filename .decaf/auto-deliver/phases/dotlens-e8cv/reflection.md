# dotlens-e8cv — compiler-inserted calls without a Roslyn binding API (2026-11-20)

## Acceptance results

- Bindable shapes: `ImplicitCallTests` theories assert exact locations, kinds and callers for tuple conversions, tuple equality, collection-expression Add and spreads, params collections (explicit and implicit call sites), and async method builders, plus gate cases.
- Unbindable shapes: listed in the nib with reasons (spread enumeration → dotlens-130f; extension operator true/false on a tuple-equality result).
- [run] full suite: 2292 passed, 3 skipped (dotlens-r1yq), 0 failed.

Commit 80e433e. Reviews: bugs (APPROVED, 3 Medium: span builder check dropped pattern shapes, loose gate, async void builders) → fixed; scoped bugs re-review (APPROVED, 2 Medium: params collections without call syntax, perf of name gates; 2 Low) → fixed with measured gates (~15% → ~5.5% on DotLens.slnx, same 99 results); fix-verifier at the cap found one Medium (Add gate missed inherited and extension Adds) → widened and tested; full suite in place of a further verifier.

## Deviations

- find_callers attributes calls at a method modifier, a constructor name or a type name (implicit/primary constructors) to that function.
- find_unused_code on DotLens.slnx is about 6% slower (warm runs), with identical results.

## Follow-ups

- dotlens-130f — spread enumeration calls (filed at the project root).
- dotlens-ot9m — uses of C# 14 extension-block operators not found (pre-existing, reported by the reviewer; filed at the project root).

## Open questions

None.
