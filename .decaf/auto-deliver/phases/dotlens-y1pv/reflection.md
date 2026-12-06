# dotlens-y1pv group — bomn follow-ups, third run (y1pv, 07u9, ld65)

## Breakdown

- Leaf items refined on 2026-12-06 (no breakdown), grouped by area: one implementer in sequence y1pv → 07u9 → ld65, a commit per item, one `bugs` review over the group, the full suite once in VERIFY. Phase 2 explorer fan-out skipped: the conductor had read the code for every item during refine minutes earlier.

## Execution

### dotlens-y1pv (471feda)
- Test summary only; expected set unchanged.

### dotlens-07u9 (74347ca)
- The new test's get_outgoing_calls half failed: `CallTargets.FindSharingMembersAsync` kept only shared members in source, so get_outgoing_calls left out `IDisposable.Dispose` through `PoolBase.Dispose`, which find_callers lists. The conductor ruled it a defect in jbwx's Rule 1 behavior on this branch (spec and CHANGELOG say both directions agree) and had it fixed here. The filter guarded nothing: `FindSharedMembersAsync` already merges a member seen through two reference assemblies.
- Differential of get_outgoing_calls over the fixture solutions: 0 lost, 0 gained (no fixture has the shape). The reviewer's probe on the base tag vs the change: exactly three callees added (`IComparable<T>.CompareTo`, `IEquatable<T>.Equals`, `IDisposable.Dispose`), each closing a gap find_callers already covered.

### dotlens-ld65 (b9c301d)
- `Reimplementations.SearchAsync` also returns the source overrides (transitive, `new` excluded) of each re-implementation; covers find_callers and get_outgoing_calls. CHANGELOG Rule 2 entry names the overrides and states find_references lists these calls under the member they bind to.
- Two brief errors by the conductor, caught by the implementer: analyze_method's incoming callers come from find_references (so 0 on `R3ReSub.Dispose`, matching the CHANGELOG statement), and find_unused_code skips every override, so its acceptance assertion is met but cannot fail. The fixture's types are public: an override of an implicit implementation cannot be internal here.
- Differential: find_callers and get_outgoing_calls 0 lost, 0 gained over the fixture solutions. Timing unchanged within noise (find_callers on IDisposable.Dispose 353-414 → 356-407 ms warm).

## Review (bugs, CODE_REVIEW_2026-12-06_16-59-39)
- APPROVED: 2 Low, no fixes, no re-review.
  - #1 the override expansion also lists an override whose class re-maps `IDisposable.Dispose` explicitly: a rare over-report both directions agree on. Skipped under the permissive rule; not filed.
  - #2 the find_unused_code assertion cannot fail. Skipped: it pins the tool's answer on the shape, harmless.
- Pre-existing, filed as draft dotlens-5fo8: get_outgoing_calls leaves out metadata base members and overrides (`FindBaseMembersAsync`, `FindOverridesAndImplementationsAsync` keep only source members) that find_callers lists the call under — missing callees, identical on the group base tag.

## Acceptance

- y1pv: grep 0 ✓; the expected-sites diff against `main` prints 2 lines because WrongSymbolKindTests.cs does not exist on main (added on this branch); the same diff against the group base prints 0 ✓ (the criterion's intent). Filtered WrongSymbolKindTests 20/20 ✓. Manual: summary names the 21:7 site as an accepted over-report ✓ (conductor read the diff).
- 07u9: filtered test 1/1 ✓, both directions asserted.
- ld65: filtered tests 2/2 ✓; CHANGELOG greps 1 and 1 ✓ (the second already gave 1 before the edit, so it does not discriminate); manual differential executed by the implementer: 0 lost ✓.
- Full suite (`just check`): build succeeded; 3239 tests, 3237 passed, 2 skipped, 0 failed ✓.

## Open questions (filed: dotlens-gdlg)

### A test-only item also changed get_outgoing_calls
- **Kind:** confirm
- **From:** dotlens-07u9; src/DotLens/Tools/Shared/ReferenceSearch.cs (`CallTargets.FindSharingMembersAsync`), commit 74347ca
- **What happened:** 07u9 was refined as a test-only task. Its new test found that get_outgoing_calls left out a shared member from the framework (`IDisposable.Dispose` through `PoolBase.Dispose`) that find_callers lists the call under. The run fixed it in the same commit, by dropping a source-only filter, since the branch's CHANGELOG promises both directions agree. The change adds callees only where find_callers already lists the call; on the fixture solutions it changed nothing, and on a probe it added three callees.
- **Options:**
  - A. Keep the fix in 74347ca — the two tools agree on this shape, as the CHANGELOG says.
  - B. Revert the source change and file it as its own bug — 07u9's test then fails until that bug is fixed, so the test would have to wait too.
- **Recommendation:** A: it is a one-line removal of a filter that guarded nothing, reviewed and probed with no over-report. Not checked: whether main's get_outgoing_calls had the same gap (it predates Rule 1, so likely no such entry at all).
