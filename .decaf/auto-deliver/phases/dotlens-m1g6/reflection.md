# dotlens-m1g6 — find_callers on an event accessor lists no += or -= sites

## Acceptance results

- [run] `dotnet test … --filter-method "*AccessorOf*Event*"` — the filter as written matches nothing under xUnit v3 (wildcards only at the ends); the equivalent `--filter-method "*AccessorOf*"` ran the same tests: 26/26 passed on 9f2d46c, including the nib's cross-framework Theory and single-framework cases with exact sites and `through`.
- [run] `just test` — passed: 3466 total, 0 failed on 9f2d46c.

## Execution

- One implementer; route: the accessor's event is searched (Roslyn reports `+=`/`-=` on the event, never on the accessor — confirmed by probe), and `RunsEventAccessorAsync` keeps only event assignments of the accessor's kind. `through` maps to the bound event's accessor of the same kind.
- Review iteration 1: the review orchestrator first reported two findings (hiding event, generic `through`) before its reviewer had run, then retracted them; the implementer had already shown both were not defects, and its 10 cases stay as regression coverage. The real finding (High): a parenthesized target `(x.E) += h` was dropped — fixed test-first. Two minor fixes (comment, one semantic model per tree). Iteration 2 re-review: APPROVED, 0 findings.

## Deviations

- find_references on an accessor has the same gap (Roslyn's FindReferencesAsync also returns nothing); left for dotlens-nt9s, which owns find_references. Noted there.

## Open questions (filed: dotlens-741m)

### Should find_callers accept an event itself?
- **Kind:** decision
- **From:** dotlens-m1g6; `FindCallersTool` lookup filter (`IMethodSymbol or IPropertySymbol`)
- **What happened:** find_callers refuses an event, so an agent can ask about an event only through its add or remove accessor. get_outgoing_calls names the event itself (not the accessor) as what a `+=` calls, so the symbol one tool reports is one the other refuses. `ReferenceSearch.FindCallersAsync` already handles an event correctly (the cross-framework event test passes).
- **Options:**
  - A. Accept events: add `IEventSymbol` to the tool's lookup filter and its parameter and tool descriptions — get_outgoing_calls' callees become queryable as-is; a public contract change (the tool's accepted symbol kinds), so it needs the operator's approval.
  - B. Keep accessors only — no contract change; agents must translate get_outgoing_calls' event entries to `add_X`/`remove_X` themselves.
- **Recommendation:** A, ideally with dotlens-tqra (phase 3), which realigns get_outgoing_calls with find_callers. Not checked: whether WRONG_SYMBOL_KIND tests pin the refusal.
