# Inserted-call targets, second round — dotlens-awel, dotlens-39sl, dotlens-pflh (2026-11-23)

## Acceptance results

- awel [run]: new()/class receivers list the derived class without a parameterless constructor and the boxed struct whose constructions compile (`NewOrClassConstraint_...`); the reviewer compiled 3,360 combinations against the test table.
- 39sl [run]: shape 2 (`X : Enum, IEquatable<X>` family) omitted; shape 1 did not reproduce — the compiler accepts a ref struct meeting `IEnumerable<object>` through `IEnumerable<string>` under `allows ref struct` (implementer and reviewer both compiled it), so it stays listed and a test pins it. The nib's premise was wrong on that shape.
- pflh [run]: reproduced and fixed; generic handlers covered.
- [run] full suite: 2898/2898.

Commit 4e0dbbe. Reviews: bugs (NEEDS_CHANGES: 1 High — exact-receiver handler check compared a generic definition with its construction) → fixed; bugs re-review: APPROVED, but its "pre-existing" Substitute gap (`Outer<T>.IInner`) was new in this change → fixed by the conductor's call; bugs re-review 3: APPROVED, 1 Medium (nested type parameter early return in MatchesArgument, a regression from that fix) → fixed at the cap; fix-verifier: ADDRESSED, no breakage.

## Deviations

- awel's rule applies to every receiver type parameter, not only new()/class (needed once constraint types are substituted; compiler-confirmed).
- The containing-type comparison added to IsConstructedAs/MatchesArgument also removed a pre-existing over-report (`Fixed<T> where T : Outer<int>.IInner`, `ListImpl<X> : IFoo<List<X>>` under any receiver).

## Follow-ups

- dotlens-zk42, dotlens-cyxr (both unverified; reproduce first).
