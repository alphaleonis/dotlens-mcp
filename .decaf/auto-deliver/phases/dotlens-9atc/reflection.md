# dotlens-9atc — Phase 1: find_callers answers with Roslyn's callers plus inserted calls

## Acceptance results

- [run] `just check` — passed: build + full suite on d86a0da, 3439 passed, 2 skipped, 0 failed (7m58s, capped at 12 threads). The later commit ee2db9b only renames five tests; ImplicitCallTests re-run 258/258, `dotnet format --verify-no-changes` exit 0.
- [run] RoslynCallerParityTests — passed (1/1 on ee2db9b): 107 fixture members, both directions, with `through`.
- [run] InsertedCallListingTests — passed (7/7 on ee2db9b).
- [manual → executed] No test change removes a caller v1.1.0 listed without approval; commit messages list every changed expectation — settled by inspection: v1.1.0's FindCallersAsync (`git show v1.1.0:…/ReferenceSearch.cs`, 510 lines) is plain `SymbolFinder.FindCallersAsync` with no sibling, dispatch or ImplicitCalls code, and the new find_callers keeps every Roslyn caller except the plan's base-call and hiding rules (the group review probed that every changed caller list still holds every caller it held before, except the three sibling-search sites v1.1.0 never listed). The 8pfd and utp7 commit messages list every changed expectation.

## Execution

- One review group (8pfd, utp7, zlty): one implementer for 8pfd and utp7, a fresh one for zlty (the first passed 600k tokens), one conductor full suite, one `bugs` review — APPROVED, one Low (five ImplicitCallTests names still claimed "only" for find_callers), fixed in ee2db9b.
- zlty's parity test found one production bug, fixed in d86a0da: `through` named the property instead of its accessor when the searched member is an accessor (await IsCompleted, `?[ ]` indexers).

## Deviations

- The phase's "What to build" said analyze_method's and analyze_change_impact's caller lists change with find_callers. Both take callers from `ReferenceSearch.FindReferencesAsync`, so they change in phase 2 (dotlens-nt9s) instead.
- find_callers' differences from get_outgoing_calls and find_references are listed by name in the parity tests, naming dotlens-tqra and dotlens-nt9s, until those phases remove them.

## Follow-ups filed

- dotlens-dswb (todo, after tqra): a `using` with an interface-typed declaration (`using (IDisposable d = new R())`) gets Roslyn's CalledSymbol, the class's Dispose, so find_callers shows no `through` though the call binds to IDisposable.Dispose.
- dotlens-n48n (draft, under nh23): implicit base-constructor calls (a derived class's implicit constructor calling the base's parameterless one) are found by neither Roslyn nor the ImplicitCalls scan.
- Event `+=`/`-=` under add/remove accessors: already dotlens-m1g6, next in the plan.

## Replan

- Injected dotlens-dswb into the plan after phase 3 (blocked by tqra), since its fix must change get_outgoing_calls' `through` too. No remaining phase looks unnecessary.

## Open questions (filed: dotlens-741m)

### find_callers no longer lists a using through an interface that only an override re-implements
- **Kind:** decision
- **From:** dotlens-8pfd; `ReferenceSearch.FindCallersAsync` (sibling search removed), tests `UsingThroughTheInterfaceThatAnOverrideImplements(PoolBase)`, `Tools_UsingThroughTheInterfaceThatAnOverrideImplements`, `SiblingThroughMetadataMember_FollowAClassInMetadataThatMapsAnInterfaceToAMemberBelow`
- **What happened:** The plan's decision 1.4 dropped the sibling search because Roslyn already finds a `using (IDisposable r)` caller of `PoolBase.Dispose`. That was probed only for a derived class that *inherits* `PoolBase.Dispose` as its `IDisposable.Dispose` implementation. When the derived class *overrides* Dispose and lists IDisposable itself, or the class that maps the interface is in metadata, Roslyn's search (which goes up from the searched member and down to its overrides, never up from an override) does not report the site. With the sibling search gone, find_callers on `PoolBase.Dispose` drops 3 sites that the integration branch listed (v1.1.0 did not list them either). utp7's binding rule does not bring them back, since `IDisposable.Dispose` is not in `PoolBase.Dispose`'s own hierarchy. find_references, analyze_method and analyze_change_impact still list them until phase 2.
- **Options:**
  - A. Keep the plan as decided and accept the narrower answer; the call is still found by find_callers on the override and on IDisposable.Dispose — no extra code, matches v1.1.0 and VS.
  - B. Extend find_callers' hierarchy walk one step: also count calls bound to members that an override or implementation of the searched member overrides or implements (marked `through`) — restores the 3 sites with a declaration-only rule, at the cost of one implemented-member lookup per override; needs the same rule in get_outgoing_calls (phase 3) to keep parity.
- **Same shape, later (dotlens-dswb):** a using or foreach on a class type now binds to that type's own Dispose implementation (see the dswb reflection). A class *derived* from it that re-implements IDisposable (explicit `void IDisposable.Dispose()`) is what runs at run time, but it is neither an override nor in the bound member's hierarchy, so the loop at `CompilerInsertedDispatch.cs` 201 is no longer listed under `DispatchReimplementingEnumerator`'s Dispose (the branch listed it through its reachability filter). Option B below, extended to "members that a type derived from the bound member's type maps the same interface member to", would cover both cases with one declaration-only rule.
- **Recommendation:** A for this run, since it is what the plan decided and matches v1.1.0. B is a declaration-only rule (no run-time reasoning), so it would fit the plan's constraints if the operator wants the case back; the operator's earlier "never drop a caller main finds" preference argues for B. Not checked: how often this shape occurs in real code.

### find_callers on a Dispose lists every using and foreach in the solution
- **Kind:** confirm
- **From:** dotlens-utp7; `ReferenceSearch.FindInsertedCallsInHierarchyAsync`
- **What happened:** Following decision 2.1, an inserted call bound to `IDisposable.Dispose` counts for every implementation of it, marked `through IDisposable.Dispose`. On the DotLens solution, find_callers on `WorkspaceManager.Dispose` went from 43 sites to 786 (time unchanged: 155 ms → 137 ms median). The same holds for every awaiter's `OnCompleted` and every `IEnumerator.MoveNext`/`Current`. find_callers' default `maxResults` is 50, so an agent sees the first 50 in file order, and direct calls are not ranked first.
- **Options:**
  - A. Keep it as the plan decided; agents filter on `through` — matches Roslyn's own answer for written calls through the interface and what the plan's 2.1 example states.
  - B. Keep the full list but order direct callers (no `through`) before indirect ones, so the first page holds the certain callers — a small sort change in find_callers and get_outgoing_calls.
  - C. Add a parameter to leave out callers that go through a member from metadata — smaller answers, at the cost of a new tool parameter (public contract).
- **Recommendation:** A for this run, as the plan's spec dictates it. B is cheap and makes the 50-result page useful; worth deciding before v1.2.0. Not checked: how agents actually page through such lists.
