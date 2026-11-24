# Cross-framework unused code, base method groups — dotlens-d8wg, dotlens-qvcj (2026-11-23)

## Acceptance results

- d8wg: did not reproduce; regression test pinned (mutation-checked). Commit fe21ba7, tests and fixture files only; reviewed by the conductor instead of the review loop (no production change).
- qvcj: scrapped — false premise (no method groups are listed by get_outgoing_calls).
- [run] full suite: 3072/3072.

## Open questions (filed: dotlens-u0ov)

### Should get_outgoing_calls and analyze_method list method groups?
- **Kind:** decision
- **From:** dotlens-qvcj (scrapped); `OutgoingCalls`, GetOutgoingCallsTool description ("Not listed: … method groups")
- **What happened:** find_callers lists a method group (`Func<int> f = M;`, `list.Select(Parse)`, `base.M`) as a site under the method, but get_outgoing_calls and analyze_method list no method groups, by a documented rule. So "who calls M" and "what does this method call" disagree for code that passes methods as delegates, which is common in LINQ-heavy code. A method group is not a call at that point; the delegate may be invoked later, elsewhere, or never.
- **Options:**
  - A. Keep the rule — outgoing calls list only calls; find_callers keeps listing method-group sites.
  - B. List method groups in outgoing calls with a new kind (e.g. `methodGroup`), so both tools agree — more entries, a new enum value.
  - C. Stop listing method groups in find_callers — the two agree, but agents lose "this method is passed as a delegate here", which matters for impact analysis.
- **Recommendation:** B. It mirrors how djym added `dispatch`: consumers that ignore the kind see extra entries only. Not checked: how many method groups typical solutions have.

## Follow-ups

- dotlens-cxsy (framework interface implementations across target frameworks; unsafe direction for find_unused_code).
