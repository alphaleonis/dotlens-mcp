# dotlens-n48n — list the base constructor call that the compiler inserts

## Execution
- Series implementer, test-first. `ReferenceSearch.FindBaseConstructorCallsAsync` (was FindPrimaryConstructorBaseCallsAsync) covers the implicit constructor, the primary constructor without base arguments and the written constructor without an initializer; `ImplicitCalls.FindImplicitBaseCalls` binds them. New `OutgoingCallKind.BaseConstructor`; `OutgoingCalls.FindAsync` no longer returns early for an implicit parameterless constructor.
- Also fixed on the way: find_references listed a base constructor reference at a static constructor and at a partial constructor's defining declaration; a top-level `Program`'s implicit constructor took the top-level statements' calls (found by the differential).
- Calls of `object()` stay unlisted in every direction (implementer's decision, accepted; see open questions).
- Differential over the fixture solutions: only additions at implicit base calls (191 callers, 189 references, 216 BaseConstructor outgoing); find_unused_code stops reporting 11 constructors called only implicitly.
- Expectation changes: RcpParrot at 54:21 in RoslynCallerParityTests (approved in the spec) and RoslynReferenceParityTests (the same site; the implementer did not run that class, so VERIFY caught it and the conductor added it), SplitImplicitPc at 47:22 in OutgoingCallsParityTests (the item's primary shape, approved by the conductor).
- The spec's `*ImplicitBaseConstructor*Unused*` filter matched no test (xUnit v3 takes no mid-pattern wildcard); reworded to `*FindUnusedCode_ImplicitBaseConstructor*`.

## Review (bugs)
- CODE_REVIEW_2026-12-06_22-38-11: APPROVED, 1 Medium — one compilation copy per derived class (1000 derived: 37 ms → 1.3 s). Fixed by batching one copy per project: 300 derived + 40,000 types 8845 → 81 ms; IsolatedProjectTestBase() on DotLens.slnx 103 → 15 ms. Two Minors fixed (stale comment, undisposed workspace).
- Re-review CODE_REVIEW_2026-12-06_22-52-38: APPROVED, 1 Medium latent — the batch wrote implicit constructors as private, so a batch with a class and its derived class dropped the derived call. Unreachable from today's caller; fixed test-first (implicit accessibility). Fix-verifier: ADDRESSED.

## Acceptance
- [run] `*ImplicitBaseConstructor*` 12/12 ✓; `*FindUnusedCode_ImplicitBaseConstructor*` 1/1 ✓.
- [run] `just check`: first run failed RoslynReferenceParityTests (the 54:21 site above); after the fix build succeeded, 3275 tests, 3273 passed, 2 skipped ✓. Commit dddbc57.

## Open questions (filed: dotlens-xlx6)

### Calls of object's constructor stay unlisted
- **Kind:** confirm
- **From:** dotlens-n48n; src/DotLens/Tools/Shared/ReferenceSearch.cs (`FindBaseConstructorCallsAsync`), src/DotLens/Tools/Intelligence/OutgoingCalls.cs
- **What happened:** Every class without a written base calls `object()`. The implementer left these inserted calls out of all three tools: find_callers and find_references on `object()` answer as before, and get_outgoing_calls does not list `object()` under a constructor, so both directions agree.
- **Options:**
  - A. Keep them out — `object()` is never a useful search target, and listing it would add a callee to nearly every constructor's outgoing calls.
  - B. List them — complete, but noisy, and find_callers on `object()` would list every class in the solution.
- **Recommendation:** A. Not checked: whether a user has asked for `object()` callers.
