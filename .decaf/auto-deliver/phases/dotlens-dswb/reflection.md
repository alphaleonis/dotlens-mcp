# dotlens-dswb (with dotlens-jmmq) — through for usings and delegate Invoke

## Acceptance results

- dotlens-dswb [run] RoslynCallerParityTests, OutgoingCallsParityTests (both directions, no listed exceptions), GetOutgoingCallsToolTests, `just check` — passed: full suite 3550 total, 0 failed on bb54ff9; `dotnet format --verify-no-changes` exit 0.
- dotlens-jmmq [run] FindCallersToolTests (delegate Invoke lists only invocations, no type as `through`), `just check` — passed in the same run.

## Execution

- One group (dswb, jmmq): an implementer for dswb, a fresh one for jmmq (the first passed 420k tokens), one conductor full suite, one `bugs` review — APPROVED with one Medium (jmmq's type skip dropped `new D(M)` from a delegate constructor's callers, a v1.1.0 caller) and one Low (test comments). Both fixed (bb54ff9), the Medium test-first; a fix-verifier confirmed both with no breakage.

## Follow-ups filed

- dotlens-dvjb (draft, under bomn after jmmq): analyze_method on a delegate's Invoke may count references to the delegate type as callers — unverified, reproduce first.
- dotlens-nlxu (draft, under nh23): target-typed `new(M)` of a delegate is not listed under its constructor (a new inserted-call kind, out of plan scope; not a v1.1.0 regression).
- The re-implementation drop (CompilerInsertedDispatch 201) is folded into phase 1's sibling-search decision in `phases/dotlens-9atc/reflection.md`.

## Open questions (filed: dotlens-741m)

### Which member a using on a class or struct counts as calling
- **Kind:** confirm
- **From:** dotlens-dswb; `ImplicitCalls.GetUsingDisposeCalls`, `OutgoingCalls.AddDisposeCalls`, find_callers / find_references using sites
- **What happened:** The compiler binds every `using` (except a ref struct's pattern Dispose) to `IDisposable.Dispose`. Roslyn's searches report a `using (res)` on a class under the class's own Dispose, and an interface-typed `using (IDisposable d = …)` under the class as well, with no `through`. The run gives all three tools one rule: a using binds to the static resource type's implementation of IDisposable.Dispose when that type is a class or struct (so `using (res)` is a direct call of `Res.Dispose`, and a type with an explicit `IDisposable.Dispose` is found), and to IDisposable.Dispose when the type is an interface or type parameter (listed with `through IDisposable.Dispose`).
- **Options:**
  - A. The static-type rule above — matches Roslyn and Visual Studio for class receivers, gives interface receivers their `through`, and keeps a concrete using out of every other Dispose's callers.
  - B. The compiler's binding for every using (IDisposable.Dispose) — literal to plan decision 2.1, but `using (res)` on a concrete class would then be listed under every Dispose implementation in the solution, through IDisposable.Dispose.
- **Recommendation:** A. Not checked: foreach's Dispose follows the same question; the implementer is briefed to apply the same rule to it.
