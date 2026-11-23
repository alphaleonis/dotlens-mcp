# Ref struct formatters — dotlens-clef (2026-11-23)

## Acceptance results

- [run] find_unused_code formatter path: ref struct formatters counted only through own type / allows-ref-struct type parameters (theory of 25 IsUsed rows + 14 referrer rows; mutations of either half fail tests). A used ref struct's ToString counts as used through the pre-existing rule, so the acceptance's "reported unused through object" holds when the type is otherwise unused.
- [run] full suite: 2975/2975.

Commit 3300217. Reviews: bugs: APPROVED, 1 Medium (vacuous test rows) → fixed; fix-verifier: ADDRESSED.

## Follow-ups

- dotlens-wrko (equality path, same flaw).
