# dotlens-jbwx group — find_callers follow-ups (jbwx, j1dn, tdph)

## Breakdown

- Leaf items refined on 2026-12-06 (no breakdown): dotlens-jbwx (two declaration-only rules: a member an override shares; an inserted Dispose under a derived type's re-implementation), dotlens-j1dn (find_callers accepts events, raises listed in both directions), dotlens-tdph (direct sites first, each group in source order).
- Grouped by area per the operator's bug-run preference: one implementer in sequence jbwx → j1dn → tdph, a commit per item, one `bugs` review over the group, the full suite once in VERIFY. dotlens-5jbi (get_diagnostics) runs after, alone.

## Execution

### dotlens-jbwx
- Both rules built in find_callers and get_outgoing_calls (FindSharedMembersAsync, Reimplementations; ImplicitCallSite.InterfaceMember records the interface member BindDispose narrowed). Differential vs batch-callers-group-1: 0 lost, 10 gained (5 kinds x 2 TFMs in ReferenceSearchTestProject), including one get_outgoing_calls gap closed (HiddenRelayUses.Run lists IHiddenPlug.Plug).
- Four existing OutgoingCallsParityTests expectations the spec did not name gained callers, each a direct Rule 1 consequence (HiddenRelaySocket.Plug; two same-named IClear interfaces implemented by one class; ref-struct R.P implementing IG.P/IS.P/IRW.P). The conductor approved updating them (gains only, no rule choice).
- Out of scope, to file: find_references does not list the Rule 2 loop (DispatchReimplementingEnumerator's Dispose at 201:7), while find_callers now does.

### dotlens-j1dn (f0838db)
- No search change: find_callers and get_outgoing_calls already listed raises of field-like events in both directions; new fixture EventCallerUses.cs and tests pin them. Differential vs 3504ee0: 0 lost, 0 gained. DotLens declares no events, so nothing to time.
- The WRONG_SYMBOL_KIND message changed to "a method, property or event"; PositionalRecordLookupTests' expected text updated by the conductor (a direct consequence of the accepted kinds).
- Out of scope, to file: a parenthesized `(Beaten) += handler` site is reported at the event name by find_callers (14:8) and at the parenthesis by get_outgoing_calls (14:7).

### dotlens-tdph
- FindCallersTool orders the flattened sites: no `through` first, then with, each by ordinal full path then position, before maxResults. Tool-level differential: identical site sets, order changed for 215 members; no existing expectation changed. Sorting is on the full path, so a result mixing files inside and outside the solution directory can look unsorted on the displayed paths.

## Review (bugs, CODE_REVIEW_2026-12-06_03-11-06)
- APPROVED: 0 Critical/High, 1 Medium, 2 Low; differential against batch-callers-group-1 found 0 lost sites in either direction and no new parity mismatch. No fixes, so no re-review.
- Deferred as drafts under dotlens-bomn: #1 raise of a virtual field-like event under events it cannot raise (dotlens-y1pv, new rule for raises); #2 Rule 2 misses overrides of a virtual re-implementation (dotlens-ld65); #3 Rule 1 links interfaces through an unreachable sibling override (dotlens-956a).
- Implementer discoveries filed: find_references misses the Rule 2 loop (dotlens-7wye); parenthesized += column differs between the tools (dotlens-31ab).
- dotlens-33b6 (under nh23) re-checked: its premise no longer holds after 3504ee0; note appended, left as draft for the operator to scrap.

## Open questions (filed: dotlens-is1s)

### A get-only interface property lists setter uses through a sibling interface
- **Kind:** confirm
- **From:** dotlens-jbwx; OutgoingCallsParityTests.FindCallersAndFindReferences_RefStructMembersOfGetOnlySetOnlyAndReadWriteInterfaces_ListEveryReceiver
- **What happened:** `R.P` implements get-only `IG.P`, set-only `IS.P` and read-write `IRW.P`. Under Rule 1, find_callers on `IG.P` now lists writes made through `IS.P` and `IRW.P` (and `IS.P` lists reads through `IG.P`), since `R.P` shares them. The test already listed `R`'s own setter uses under `IG.P`, because a search on a property counts every use of its implementations. A write through `IS.P` can never run a member of `IG.P`; it runs `R.set_P`.
- **Options:**
  - A. Keep it: a property-level search counts every use of the members it shares, the same as it already counts the implementing property's own setter uses; asking about `IG.get_P` gives only reads.
  - B. Limit Rule 1 for properties to uses whose accessor the searched property declares — a get-only property lists no write through a sibling; an extra accessor check in both directions.
- **Recommendation:** A: it follows the rule as specified and the existing property-level behavior, and the accessor search is the precise route. Not checked: whether agents query interface properties at the property or accessor level in practice.

### Rule 1 on an interface member lists calls bound to class members
- **Kind:** confirm
- **From:** dotlens-jbwx
- **What happened:** The rule is symmetric: find_callers on `IDisposable.Dispose` now also lists a call bound to `PoolBase.Dispose` (`poolBase.Dispose()`), through `PoolBase.Dispose`, because `Pool.Dispose` implements the one and overrides the other. Asking about an interface member thus also returns calls of a base class's virtual that some implementer overrides.
- **Options:**
  - A. Keep it symmetric — find_callers on either member lists the other's calls, so neither direction is a special case.
  - B. Apply Rule 1 only when the searched member is a class member (the PoolBase case the item was filed for) — narrower interface answers, an asymmetric rule.
- **Recommendation:** A: the operator chose agreement between tools, and find_references on IDisposable.Dispose already cascades to these. Not checked: how many extra sites this adds on IDisposable.Dispose in DotLens.
- Perf: the first version made find_callers on object.ToString ~30x slower (each of 176 overrides re-ran Roslyn's interface-member search on object.ToString) and get_outgoing_calls on a ToString caller ~25x. A per-query cache of direct bases fixed it; the name pre-filter (a) was rejected because Roslyn's FindImplementedInterfaceMembersAsync also considers derived classes. Residual: +70 ms (~23%) on object.ToString for the hierarchy Rule 1 needs; still ~3x faster than before the plan. Accepted by the conductor (open question below).

### find_callers on a widely overridden member costs ~70 ms more
- **Kind:** confirm
- **From:** dotlens-jbwx; ReferenceSearch.FindSharedMembersAsync, FindHierarchyMembersAsync
- **What happened:** Rule 1 needs the searched member's overrides and implementations to find the members they share. For `object.ToString` on DotLens that is 695 members, and building it adds ~70 ms warm (313-319 -> 383-412 ms, ~23%), with no new site found. Other queries are within ~20% (Dispose ~12-18% in noisy runs), get_outgoing_calls and find_unused_code unchanged; the plan as a whole still made this query ~3x faster.
- **Options:**
  - A. Accept it — no further change; the rule's answer depends on that hierarchy.
  - B. File a nib to find shared members without the full hierarchy (e.g. only overrides whose type implements some interface) — needs a proof it never misses a shared member, given Roslyn's derived-class interface mapping.
- **Recommendation:** A: a fixed 70 ms on the most overridden member in the solution, with correctness intact. Not checked: the cost on a solution with many more ToString overrides.

### Scrap dotlens-33b6, whose premise dotlens-jbwx removed
- **Kind:** confirm
- **From:** dotlens-jbwx; dotlens-33b6 (draft under dotlens-nh23)
- **What happened:** 33b6 reported that find_unused_code counts a `using` as a use of `PoolBase.Dispose` while find_callers on `PoolBase.Dispose` did not list it. Since 3504ee0 find_callers lists it (through IDisposable.Dispose), so the two tools agree and the find_unused_code description is accurate. The run appended the re-check to 33b6 and left it as a draft.
- **Options:**
  - A. Scrap 33b6 — nothing left to do.
  - B. Keep it and refine it to look for another shape where the description and behavior differ.
- **Recommendation:** A: the reported case is settled and pinned by a test. Not checked: other shapes of the description's claim.
