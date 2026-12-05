# dotlens-ruy9 — Phase 4: find_unused_code uses find_callers' callers and counts record members with their type

## Acceptance results

- [run] `just check` — passed on b0d6b63: format clean, 3167 total, 0 failed, 2 skipped.
- [run] UnusedCodeRecordTests — 5/5.
- [run] `ls` of the four UsageAnalysis partials — no such file, all four (exit 2).
- [run] InsertedCallListingTests — 31/31, with find_unused_code reporting none of the inserted-call members.
- [manual, executed] No test change reports a member unused that v1.1.0 did not, without approval — settled by the differential over the 10 fixture solutions (harness in the scratchpad, outputs out-v110 / out-fix2) plus the expectation lists in the commit messages: the only such members are the six the operator approved.
- Task checks: no FindDispatchedReferencesAsync under Tools/Analysis; UsageAnalysisDispatchTests 131/131; UsageAnalysisDynamicTests 32/32 with no expectation changed; the tool description states the override, record, struct and dynamic rules and nothing about where a record is formatted or compared.

## Breakdown

- dotlens-wfm7 — find_unused_code takes find_callers' callers as the referrers of overrides and implementations.
- dotlens-zltk — members a record's generated code reads count as used whenever the record is used; the formatting and equality reach analysis is deleted (after wfm7).
- Run as one review group: an implementer per task (the first reached 322k tokens, so zltk got a fresh one), then one `bugs` review over the group and one conductor full suite in VERIFY.

## Execution

### dotlens-wfm7 (8e29ad7)
- Every symbol starts from find_references' unfiltered search. An override or implementation keeps the references that bind to itself or its accessors and adds every find_callers site, through sites included, plus its containing type as before.
- Differential over the 10 fixture solutions: only DeadHandle.Dispose, Release and Describe (UnusedCodeTestProject/DispatchRoots.cs) moved, unused to used. Every member unused afterwards is also unused at v1.1.0.
- Referrer-level losses (16 lines, no status change): 13 Dispose implementations lost AnalyzerWarnings.CreateWithoutDispose (an implicit HttpMessageInvoker.Dispose reference that reaches them only through IDisposable.Dispose from metadata, which find_callers does not list); two Reset overrides lost RrpUses (a `<see cref>` to the base member in a doc comment); one explicit set accessor lost a property-pattern read (accessors are never candidates). These follow plan decision 4.1 ("exactly find_callers' callers").
- Timing: TestFixtures about the same (1946 -> 1833 ms default options); ReferenceSearchTestProject 13.2 -> 16.0 s and UnusedCodeTestProject 1.7 -> 2.1 s, since overrides now run find-references plus FindCallersAsync. v1.1.0 took 1.3 s on TestFixtures.
- Changed test expectations are listed in the commit body; all go from unused to used.

### dotlens-zltk
- The generated-read rule (`UsageAnalysis.IsReadByGeneratedRecordCode`) is pinned against the compiler by GeneratedRecordReadsTests, which emits 14 records and reads the IL of every generated ToString, PrintMembers, Equals and GetHashCode. Permissive call: members PrintMembers prints count even when ToString is hand-written, because any ToString can call PrintMembers.
- The guard stopped six test changes that would report as unused a member v1.1.0 did not report (Dead.Printed in four rows, HandNote.Printed, and ReflectedDerivedNote.DescribeDerived/.Text, ReflectedShape.DescribeShape, ReflectedValue.DescribeValue). Each belongs to a type that is itself reported unused; v1.1.0 kept them only through the metadata object.ToString cascade the plan removed. The operator approved accepting them (option A, 2026-12-05) over always counting object overrides as used (option B).
- Commits: wfm7 8e29ad7, zltk 91a422b, review fixes b0d6b63.

### Review (`bugs`, 3 iterations, final APPROVED)
- Iteration 1 (APPROVED, 2 Medium, 1 Low): #1 struct fields that only ValueType.Equals reads were reported unused again (a regression against main, whose equality analysis zltk deleted); #2 nameof and cref references through a base or interface member no longer counted for implementations (v1.1.0-used members newly unused). Both fixed test-first: a declarations-only struct-field rule (`IsReadByValueTypeEquality`) and name-only references kept for dispatched members. #3 (stale CHANGELOG) skipped: phase 6 (dotlens-ha84) rewrites that section.
- Iteration 2 (APPROVED, 2 Medium): the name-only fix also kept a sibling implementation's nameof (`nameof(LiveI.M)` kept dead `DeadI.M`); fixed by keeping only names of the member's own base and interface members (`IsKeptForDispatchedAsync`, `GetBaseMembersAsync`). The struct rule's description claimed the fields always run; reworded.
- Iteration 3 (APPROVED, 1 Low): GetHashCode reads only a struct's first field, so the wording now names only ValueType.Equals; fixed by the conductor.
- Final differential over the 10 fixture solutions: apart from the new GeneratedRecordReads.cs fixture, nothing is reported unused that v1.1.0 did not report, other than the four approved HandFormattedThroughBase.cs members.

## Open questions (filed: dotlens-741m)

### How broad the struct-field rule is
- **Kind:** confirm
- **From:** dotlens-zltk (review fix b0d6b63); `UsageAnalysis.IsReadByValueTypeEquality`, find_unused_code's tool description
- **What happened:** Deleting the record and struct equality analysis made find_unused_code report struct fields that only ValueType.Equals reads (StructHolder.Item, Packet.Data and others) as unused, which main did not. The review fix restores them with a rule that needs only declarations: every instance field of a used struct that is not a record struct or ref struct and does not override Equals(object) counts as used. main counted such a field only where code compares or boxes the struct, so a struct used only through `typeof` or through field writes now hides its dead fields, which main reported. Nothing is reported unused that main counted as used.
- **Options:**
  - A. Keep the declaration rule — mirrors the record rule you approved in plan decision 4.2, never reports used code as unused, and needs no reasoning about where a value is compared.
  - B. Narrow it to structs that code boxes or compares — reports more dead fields, but brings back a search over comparison and boxing sites of the kind the plan removed; file it as a nib.
- **Recommendation:** A. It matches the plan's direction (declarations only, misses dead code rather than reporting live code). Not checked: how many struct fields in a real solution such as DotLens itself the broader rule hides.
