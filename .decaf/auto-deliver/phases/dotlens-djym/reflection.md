# Dispatch entries for named virtual calls — dotlens-djym (2026-11-23)

## Acceptance results

- [run] two-way parity with find_callers over interface/abstract/virtual fixture members; known differences 5i3f, n501.
- [run] full suite: 3048/3048.

Commit 7553887. Reviews: bugs APPROVED, 2 Medium (abstract overrides; dispatch crowding limits) → fixed; bugs re-review: 1 High (hiding members listed) + 1 Low → fixed; bugs roster=3: APPROVED, no findings. Three pre-existing tests changed expectations; the first review checked each against the compiler and confirmed them as correct behavior.

## Open questions (filed: dotlens-u0ov)

### How get_outgoing_calls and analyze_method mark calls reached by dispatch
- **Kind:** confirm
- **From:** dotlens-djym; `OutgoingCallKind.Dispatch`, `OutgoingCalls`, `GetOutgoingCallsTool`, `AnalyzeMethodTool`
- **What happened:** The nib left open how a named call through a virtual or interface member should show the overrides it can reach. The implementer added a new call kind, `dispatch`, appended to the enum. In analyze_method each reachable override is its own entry (callee, call site, kind dispatch); in get_outgoing_calls the callee's `callKinds` includes `dispatch`. The bound member keeps its `explicit` entry. Dispatch entries come after the method's own calls, so the result limits drop them first, while totals still count them. A call on a widely implemented interface (e.g. `IDisposable.Dispose`, `object.Equals`) lists every implementation in the solution.
- **Options:**
  - A. Keep it — matches how compiler-inserted calls already list implementations; consumers that ignore `dispatch` see the old output plus extra entries at the end.
  - B. A per-entry flag (`viaDispatch`) instead of a kind — cannot express a callee bound at one site and dispatched at another in get_outgoing_calls' per-callee grouping.
  - C. Off by default behind a parameter (e.g. `includeDispatch`) — smaller default output for calls on very common interfaces, at the cost of a new parameter.
- **Recommendation:** A. Not checked: output size on real code with heavy `object.Equals`/`ToString` calls; if it proves noisy, C is a small follow-up.
