# dotlens-lhi6 — Phase 5: Mixed target frameworks give single-framework answers

## Acceptance results

- [run] `just check` — passed on 7646534: format clean, 3214 total, 0 failed, 2 skipped.
- [run] CrossFrameworkFixtureTests — 36/36, including the four tools on the netstandard2.0 library's Dispose and MoveNext and each framework copy of IDisposable.Dispose and IEnumerator.MoveNext.
- [run] `rg` for FindMetadataCopiesAsync, FindTargetBaseCopiesAsync, TakesObjectFromSeveralAssembliesAsync — no output.
- [run] InsertedCallListingTests — 64/64, every site listed once (multi-token elements included).
- Task checks: PlatformKeyTokens declared once (ReferenceSearch.cs); InsertedCalls_SameTypeNameInTwoUnrelatedAssemblies_StayApart and CallersAndUses_SameTypeNameInTwoUnrelatedAssemblies_StayApart pin that third-party types stay apart.

## Follow-ups filed

- dotlens-8g07 (draft, under nh23): a foreach over an array counts as a call of every IEnumerator implementation's MoveNext and Current.
- dotlens-hj96 (draft, under nh23): get_outgoing_calls misses a record's generated implementation of a source interface member that find_callers lists.

## Breakdown

- dotlens-48cu — inserted calls through a framework member match every target framework's copy by one platform identity rule.
- dotlens-j9x7 — delete the per-copy framework searches, the mixed-framework gate and the interface-gate cache (after 48cu).
- One review group; a fresh implementer per task (48cu's reached 275k tokens).

## Execution

### dotlens-48cu (ffde39d)
- The identity rule is `ReferenceSearch.GetPlatformId`, behind `IsSameSymbol`; UsageAnalysis moved from a doc-ID-only comparison to `IsSameSymbol`, so same-name third-party types stay apart there too. ImplicitCalls scans every inserted-call kind (foreach, deconstruction, GetAwaiter and collection initializer Add included); a site Roslyn also reports is listed once. OutgoingCalls takes these calls from ImplicitCalls.
- RED baseline: find_callers on one framework copy of IEnumerator.MoveNext, IEnumerable<T>.GetEnumerator, IEnumerator<T>.Current and ICollection<T>.Add missed the other framework's foreach and initializer sites; ReflectedCursor.Current.get missed the library's own foreach.
- Differential over the fixture solutions: 0 sites lost, 2536 gained (mostly single-framework: deconstructing foreach over arrays, the foreach Current getter), all already listed by get_outgoing_calls; no find_unused_code status change.
- Cost on DotLens.slnx: no measurable difference (find_callers WorkspaceManager.Dispose 371-517 -> 329-412 ms; find_unused_code DotLens 4014 -> 3939 ms warm).
- Out-of-scope discovery (follow-up at RECONCILE): a foreach over an array binds, in the semantic model, to IEnumerable.GetEnumerator/MoveNext/Current although the compiler loops by index, so every IEnumerator implementation counts as called from every array loop. find_callers and get_outgoing_calls already did this for non-deconstructing loops before this phase.

### dotlens-j9x7 (a4fc62c)
- Deleted FindMetadataCopiesAsync, DispatchFilter.FindTargetBaseCopiesAsync, SearchProjectsAsync's copy loop, TakesObjectFromSeveralAssembliesAsync/ObjectAssemblyMixes, and the interface gate's platform-copy search and shared "platform" cache key.
- Deleting them alone lost 17 get_outgoing_calls entries in CrossFramework (implementations in the other framework's project), because SymbolFinder's implementation, derived-class and override searches do not match a platform type's copies. `FindPlatformSubtypesAsync` (source subtypes of any copy, matched by GetPlatformId) replaces them, behind FindSubtypesAsync, FindImplementationsAsync and FindOverridesAsync.
- It also finds a record's compiler-declared implementations of a platform interface: get_outgoing_calls gained 51 record Equals(R?) calls in RecordEqualityTestProject that find_callers already listed. Differential: 0 lost, 51 gained, no find_unused_code change.
- Deviation: the interface gate and its implementers cache stay (keyed by ID plus assembly name); the gate is reachability code that phase 6 deletes.

### Review (`bugs`, 2 iterations, final APPROVED)
- Iteration 1 (NEEDS_CHANGES, 1 High, 1 Low): a collection-initializer Add of a multi-token element was listed twice (scan span = whole element, Roslyn = first token); the dynamic-use interface key had narrowed to platform interfaces, dropping source polyfills. Both fixed test-first (7646534).
- Iteration 2 (APPROVED, 1 Low): the IAsyncDisposable polyfill theory passes without the key fix (the using scan already finds it); the INotifyCompletion theory guards the key. Left as is. The conductor aligned the AddInitializerCalls summary with its remark.
- Cost: get_outgoing_calls on one DotLens method is 25-60 ms slower warm (FindCallersAsync 86-149 -> 123-174 ms), consistent with the uncached FindPlatformSubtypesAsync (not profiled); a pass over all 133 ReferenceSearch methods is not slower.

## Open questions (filed: dotlens-741m)

### Cache the platform-subtype search, or accept the per-query cost
- **Kind:** decision
- **From:** dotlens-j9x7; `ReferenceSearch.FindPlatformSubtypesAsync`
- **What happened:** The search that replaced the per-copy searches walks every source type of every project for each platform type it is asked about, now in every solution. get_outgoing_calls on a single DotLens method became 25-60 ms slower warm; find_callers and find_unused_code did not measurably change, and a pass over many methods was not slower. The cause is inferred, not profiled.
- **Options:**
  - A. Accept it for v1.2.0 and let phase 6's measurement record it — no new state to keep in sync with workspace edits.
  - B. Cache the result per solution snapshot (as the deleted gate cached its answer) — removes the fixed cost, adds a cache keyed on Solution.
- **Recommendation:** A, unless the phase 6 measurement on the DotLens solution shows a larger cost. Not checked: a profile confirming the cause, and the cost on a solution larger than DotLens.
