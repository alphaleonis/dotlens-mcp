# dotlens-tqra — Phase 3: get_outgoing_calls mirrors find_callers

## Acceptance results

- [run] `just check` — passed: build + full suite on 1f7185b, 3541 total, 0 failed.
- [run] OutgoingCallsParityTests — passed in the full suite; both directions, no listed exceptions (`rg -n tqra tests src` prints nothing).
- [run] `rg -n '^\s*Dispatch,' src/DotLens/Tools/Intelligence/OutgoingCalls.cs` — no output.
- [manual → executed] Each outgoing entry other than the bound member names the bound member in `through`, in both tools — settled by tests that assert `through` exactly: GetOutgoingCallsToolTests (interface, property, base-call, hiding, method-group and shared-site cases), AnalyzeMethodToolTests (per-call `through`), and the parity tests, which compare `through` with find_callers in both directions.

## Execution

- One review group (ddub, lmh9), each with its own implementer (ddub's passed 400k tokens), one conductor full suite, one `bugs` review: APPROVED with one Medium (a direct call could lose its site to another call's override entry at a nested deconstruction), fixed test-first by a fresh fixer (1f7185b), confirmed by a fix-verifier.
- get_outgoing_calls entry counts grow where calls go through framework members (FormatDocumentBatchAsync 59 → 92, LoadSolutionAsync 59 → 124); timing unchanged or faster (no receiver-type search).

## Follow-ups filed

- dotlens-jmmq (todo, after dswb): find_callers on `Func<TResult>.Invoke` lists a type reference as a call through the delegate type.
- Notes added to dotlens-dswb (using over an explicit Dispose missed by find_callers; outgoing now binds a using on a class to the type's Dispose implementation, as Roslyn does) and dotlens-lhi6 (framework-member copies inconsistent across target frameworks).

## Open questions (filed: dotlens-741m)

### get_outgoing_calls lists one entry per callee and through, and counts those
- **Kind:** confirm
- **From:** dotlens-ddub; `GetOutgoingCallsTool` (`OutgoingCalleeInfo.Through`, `outgoingCallCount`)
- **What happened:** With `through` added, a callee called both directly and through another member (e.g. `Impl.M` from `impl.M()` and from `iface.M()`) gets two get_outgoing_calls entries, and `outgoingCallCount` counts (callee, through) pairs instead of callees. The fixture's virtual-member method went from 8 entries to 14. analyze_method lists per call site and is unaffected.
- **Options:**
  - A. Keep (callee, through) entries — each entry says exactly how the callee is reached; counts grow where calls go through bases or interfaces.
  - B. One entry per callee with a list of `through` members — keeps the old count meaning; a nested list in the output.
- **Recommendation:** A, as built: it mirrors find_callers' one-entry-per-call shape. Not checked: whether any client relies on `outgoingCallCount` meaning distinct callees.

### Entries under overrides and implementations come after every other entry
- **Kind:** confirm
- **From:** dotlens-ddub; `OutgoingCalls.CallList.ToSourceOrderedListAsync`
- **What happened:** The old ordering put Dispatch entries last so a limit cut them first. With Dispatch gone, the entries under overrides and implementations (now kind Explicit/MethodGroup with `through`) still come after every other entry of the method, rather than at their site. One `object.ToString()` call in DotLens lists about 180 overrides, more than analyze_method's default limit of 50, so placing them at the site would push the method's later calls out of the first page.
- **Options:**
  - A. Keep them last — every call the method makes stays on the first page; the list is not in pure source order.
  - B. Place them at their site — pure source order; one call on an object member can fill the first page.
- **Recommendation:** A.
