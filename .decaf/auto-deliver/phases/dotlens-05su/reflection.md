# Spread element conversions — dotlens-05su (2026-11-21)

## Acceptance results

- find_references/find_callers list the user-defined element conversion of each spread at its `..` with kind call, for every target kind and operator shape in the implementer's Roslyn shape table; tuple-element conversions too. ImplicitCallTests asserts exact locations and callers. find_unused_code is unaffected (conversion operators are roots; verified in UsageAnalysis.IsOpen).
- [run] full suite: 2775/2775.

Commit 8e4b6df. Reviews: bugs (APPROVED, 1 Medium: anonymous-type collection types fail the text rebind) → fixed for arrays, spans, builders and interfaces; fix-verifier: ADDRESSED, no breakage.

## Follow-ups

- dotlens-q9bb — collection-expression Add calls and spread conversions into Add-based collections over anonymous types (under nh23).
- dotlens-rpdo — outgoing calls miss spread enumeration and element conversion (under nh23).

## Open questions

None.
