# dotlens-nt9s — Phase 2: find_references answers with Roslyn's references plus inserted calls

## Acceptance results

- [run] `just check` — passed: build + full suite on bd3e7ed, 3537 total, 0 failed; a54cf41 changes one doc summary only (build clean, `dotnet format --verify-no-changes` exit 0).
- [run] RoslynReferenceParityTests — passed (1/1 on a54cf41): 215 members over two fixtures, both directions; a record ToString override lists no other override's calls; the PoolBase `using (IDisposable)` is listed.
- [run] InsertedCallListingTests — passed (23/23 on a54cf41), covering find_references and analyze_change_impact for every phase-1 inserted-call case.
- [manual → executed] No test change removes a reference v1.1.0 listed; commit messages list every changed expectation — settled: v1.1.0's find_references is plain `SymbolFinder.FindReferencesAsync` plus three corrections; this phase removes only reachability filtering (added after v1.1.0) and adds inserted calls; the m1po implementer's before/after comparison over every member of two fixtures found 0 references removed and 28 added; every changed expectation in fbf52be, 5ded6dd and bd3e7ed adds references, and each commit message lists them.

## Execution

- One review group (5euc, m1po, a80g): three implementers (each fresh, as the previous one passed ~450k tokens), one conductor full suite, one `bugs` review — APPROVED, 0 findings. One set-aside item acted on: the find_unused_code search's summary overstated its tie to find_references (fixed in a54cf41).
- a80g's parity test needed no production fix.
- Set aside by the review, unverified and contrived: inserted calls are de-duplicated by site only, so an inserted call to a second definition at a site already reported for another would be counted once (no caller reads the definition).

## Deviations

- m1po's example (from decision 2.1) was amended before it was built: an inserted using bound to IDisposable.Dispose is listed on Resource.Dispose, as a written d.Dispose() is (first open question).
- analyze_method takes no accessor, so "analyze_method follows" does not reach event accessors (second open question).

## Open questions (filed: dotlens-741m)

### An inserted using on T : IDisposable is listed in find_references on Resource.Dispose
- **Kind:** confirm
- **From:** dotlens-5euc, dotlens-m1po; `ReferenceSearch.FindLinkedThroughMetadataAsync`
- **What happened:** The plan's decision 2.1 says a `using (x)` on `T : IDisposable` appears in find_callers on `Resource.Dispose` but not in find_references, "linked only through metadata (1.3)". The metadata-link rule as built (ysxa) and kept by decision 1.3 drops only members reached *through* the metadata member (a sibling `Other.Dispose`); it keeps the metadata member the searched member implements directly (`IDisposable.Dispose`), so a written `d.Dispose()` on an `IDisposable` is listed for `Resource.Dispose` (as in v1.1.0). Decision 2.1's main rule is that an inserted call is listed exactly where a written call to the same member is, so the run follows that rule: the inserted using is listed on `Resource.Dispose`. m1po's text was amended accordingly.
- **Options:**
  - A. Keep it: inserted and written calls to IDisposable.Dispose are both listed for every Dispose that implements it directly — consistent forms, matches v1.1.0 for written calls, no reference dropped.
  - B. Leave out the uses of the metadata member itself too — matches 2.1's example, but drops written `d.Dispose()` and `o.ToString()` references that v1.1.0 listed for an implementing or overriding member, and needs a change to the metadata-link rule that rename_symbol shares.
- **Size:** under A, find_references on `WorkspaceManager.Dispose` grows from 45 references to 829 (every foreach over an interface-typed enumerable and every type-parameter using in the solution, through IDisposable.Dispose); the same holds for awaiters' OnCompleted. Time is unchanged within noise (median ~0.5–0.9 s both ways). find_callers grew the same way in phase 1.
- **Recommendation:** A: it is the only option where the two forms agree without dropping v1.1.0 references. If the size matters more, B is the lever, and it would apply to written calls too. Not checked: whether the 2.1 example was meant as a change to the metadata-link rule.

### analyze_method takes no event accessor
- **Kind:** confirm
- **From:** dotlens-5euc; `LookupFilters.CallableMethod`
- **What happened:** The phase says analyze_method follows find_references, and m1g6's note asked for accessor cases in all three tools. analyze_method refuses every accessor ("Expected a callable method … is the event accessor"), so it got no accessor case; accepting accessors would change its public contract.
- **Options:**
  - A. Leave analyze_method refusing accessors — no contract change.
  - B. Accept accessors in analyze_method — a public contract change, decided together with whether find_callers accepts events (m1g6's question).
- **Recommendation:** A for now; decide B with m1g6's event question.
