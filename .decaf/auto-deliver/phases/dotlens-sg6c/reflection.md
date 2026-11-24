# Method groups in outgoing calls — dotlens-sg6c (2026-11-24)

## Acceptance results

- [run] `--filter-method "*MethodGroup*"`: exit 0, 19/19 (every shape in the spec, nameof unlisted, a two-way comparison with find_callers over all 34 fixture symbols). Covers items 1–3 (site/column parity, virtual/abstract/interface dispatch equal to find_callers' overrides, no dispatch through base, callKinds [explicit, methodGroup]).
- [run] `rg -n "Not listed:.*method groups" GetOutgoingCallsTool.cs`: no output.
- [run] Full suite: exit 0, 3236/3236 (one run).

Commit 6bf96da. Implementation by one series TDD agent; review `bugs` APPROVED with 0 findings, so no fix rounds.

## Deviations

- No breakdown: the run was invoked on the single feature sg6c, which already carries its spec and acceptance; it served as its own phase.
- Integration branch `deliver/dotlens-sg6c`, created off `deliver/dotlens-nh23` at 0015f26 (the skill's `deliver/<slug>` rule), so it fast-forwards onto nh23.
- Tests live in a new class `OutgoingCallsMethodGroupTests` (repeats four small helpers from `OutgoingCallsParityTests`).

## Review awareness items (not fixed)

- Pre-existing, outside the spec: a group or named call whose receiver binds to an override (`this.Work` inside a derived class) is not listed under the overridden base member, though find_callers lists the site there. Filed as a follow-up by close-out.
- Cosmetic: `callKinds` follows enum order, so a callee with both lists [`dispatch`, `methodGroup`]; property descriptions at AnalyzeMethodTool.cs:179 and GetOutgoingCallsTool.cs:28,31 still say "calls".

## Open questions

None.
