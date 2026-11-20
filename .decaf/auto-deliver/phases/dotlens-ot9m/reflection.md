# Extension operators and spread enumeration — dotlens-ot9m, dotlens-130f (2026-11-20)

## Acceptance results

- ot9m: reproduction showed static extension-block operators (binary, unary, ==, true/false, compound via static +) already found; C# 14 instance compound assignment, ++ and -- were missing for every declaration site. `ImplicitCallTests` (19 operator cases) and `UsageAnalysisCompilerInsertedTests` assert exact locations, kinds, callers and unused sets. Extension-block conversion operators are a compile error (CS9282).
- 130f: 15 spread member cases plus initializer cases; a member only a spread enumerates is not reported by find_unused_code.
- [run] full suite: 2450/2450.

Commit b84e9fd. Reviews: bugs (NEEDS_CHANGES: High — a spread in an initializer with a nested foreach crashed every covered search) → fixed by annotation, with an audit of every speculative bind; scoped bugs re-review (APPROVED, no findings; two comment wordings fixed by the conductor).

## Deviations

- The ot9m nib said extension-block operators were not found anywhere; only instance compound/++/-- operators were missing, for every declaration site (not only extension blocks).
- A speculative bind that fails now skips its site instead of throwing.

## Follow-ups

- dotlens-05su — a spread's user-defined element conversion (filed at the project root).

## Open questions

None.
