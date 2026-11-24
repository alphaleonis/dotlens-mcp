# Inserted-call targets — dotlens-y8oe, dotlens-b2a5 (2026-11-23)

## Acceptance results

- y8oe [run] the four cases: `OutgoingCallsAndFindCallers_BoundWithoutOneTypeArgumentForEveryConstraint_DoNotReachTheType` checks get_outgoing_calls, find_callers and find_references for each case at depth 1-3, with expectations from a compiler probe (brute force over every fixture type). The pinned-valid cases from j556 still pass. Added: `NullableArgumentUnderABound` and `UnmanagedConstraintThroughABound` (14 bound shapes, compiler-checked).
- b2a5 [run] find_callers on `ParityOneCursor.MoveNext`/`Current` and `ParityDerivedResource.Dispose` drop the unreachable sites (`InsertedCallsOnEachKindOfReceiver`, `InsertedCallThroughABaseOrInterfaceMember`); the two R2 known-difference rows are gone.
- b2a5 [run] two-way parity: `FindCallers_CalleesOfInsertedCalls_ListInTheFixtureMethodsExactlyTheSitesThatOutgoingCallsLists` compares both directions, excluding only find_callers' documented listing under base members of a listed callee.
- [run] full suite: 2892/2892.

Commit e1e154e. Reviews: bugs (NEEDS_CHANGES: 1 High — a Nullable<T> interface branch accepted int? under interface bounds, a regression against main) → fixed with the in-spec CanBeStruct class/new() gap; bugs re-review (1 High — no Enum route for `Y : class, Enum`, a regression from the fix) → fixed by checking enum and non-enum structs apart; bugs roster=3 re-review: APPROVED, 2 Minor → fixed. The conductor's diff read raised a suspected regression (CanBeUnmanaged without the enum type); the implementer showed it unreachable and tightened the null fallback.

## Deviations

- DispatchRule.Implicit now filters base-class members too, not only interface members: the ParitySealedResource using binds a class member, so b2a5's acceptance could not pass otherwise. find_references changes with it.
- Interface dispatch in DispatchFilter now follows the receiver's construction of the interface (IParityFeed<int> was listed for a StringFeed loop).

## Open questions (filed: dotlens-u0ov)

### Implicit-call filter now also covers base-class members, which changes find_references
- **Kind:** confirm
- **From:** dotlens-b2a5; `ReferenceSearch.DispatchFilter`, `DispatchRule.Implicit`
- **What happened:** b2a5 asked to apply the existing implicit-call filter to SymbolFinder's implicit references. That filter only checked interface members, but one of b2a5's named cases (a `using` on the sealed `ParitySealedResource` listed under `ParityDerivedResource.Dispose`) binds a class member. The implementer widened the rule so implicit calls through a base-class member are also filtered by receiver. As a result find_references, not only find_callers, stops listing an implicit use (foreach, using, await) when the receiver's type can never run the searched override.
- **Options:**
  - A. Keep it — find_callers and find_references agree with get_outgoing_calls on which overrides an inserted call reaches.
  - B. Reverse it for find_references only — find_references would list every implicit use of the base member's hierarchy again, and disagree with find_callers.
- **Recommendation:** A. Explicit calls are unaffected (a site at the member's name counts as explicit), and the tests pin both tools. Not checked: whether any agent workflow relies on find_references listing those unreachable implicit uses.
