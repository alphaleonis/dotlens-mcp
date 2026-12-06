# Group dotlens-nlxu + dotlens-ic89

## Execution
- One implementer in sequence, commit per item (e8e4833 nlxu, cc3e98f ic89), one `bugs` review over the group (soft reset to tag batch-nh23-group-nlxu, then back), full suite once.
- nlxu: `ReferenceSearch.FindTargetTypedDelegateCreationsAsync` (runs only for a delegate's constructor) lists `D d = new(M)` at its `new` keyword in find_callers and find_references (implicit); `OutgoingCalls` matches `BaseObjectCreationExpressionSyntax` for delegate creations. A scan beside the primary-constructor base calls rather than an ImplicitCalls shape (a new shape needs a ParityUses method in an existing fixture file). New fixture TargetTypedDelegateCreations.cs (field and property initializers, expression body, argument, lambda, `??`, conditional, generic delegate). Differential over the fixture solutions: 16 lines added at target-typed delegate creations, nothing removed.
- ic89: 24 tests renamed (18 named in the spec, 2 more the acceptance regex matched, 4 more naming the deleted constraint search or step budget); summaries rewritten; assertions untouched.

## Review (bugs, CODE_REVIEW_2026-12-06_21-47-58)
- APPROVED, 1 Low: the scan binds every target-typed `new(...)` when the search is a delegate's constructor, including shapes that cannot be delegates. Skipped: cost only on delegate-constructor searches.
- Noted, not filed (permissive rule, rare query): find_references on a delegate's constructor also lists the sites that only name the delegate type (Roslyn's cascade; pre-existing, pinned unchanged by the new ReferenceSearchFixtureTests case).

## Acceptance
- nlxu [run] `*DelegateConstructor*` 8/8, expecting 25:31 in both directions ✓; FindCallersToolTests/AnalyzeMethodToolTests cases ✓.
- ic89 [run] rg — no output ✓; assertion diff — no output on ic89's commit ✓; OutgoingCallsParityTests 182/182 ✓.
- [run] `just check`: build succeeded; 3264 tests, 3262 passed, 2 skipped ✓.

## Open questions
None.
