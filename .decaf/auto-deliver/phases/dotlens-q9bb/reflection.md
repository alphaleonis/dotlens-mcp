# Anonymous-type collections, spread call graph — dotlens-q9bb, dotlens-rpdo (2026-11-21)

## Acceptance results

- q9bb: Add calls and spread tuple-element conversions for collection expressions and params collections over anonymous types are reported at the named-type locations; ImplicitCallTests with three new fixtures asserts exact locations and callers. Two unresolvable shapes are listed in the find_references/find_callers descriptions.
- rpdo: the recursion call graph links spreads to their enumeration members and element conversions from the same scan find_callers uses; CallGraphTests and CognitiveComplexityTests pin it.
- [run] full suite: 2790/2790.

Commit f10ad5f. Reviews: bugs (NEEDS_CHANGES: 1 High — a new fixture method named Convert broke SymbolLookupDisambiguationTests; 2 Medium — dropped contexts, incomplete unresolved list; 2 Low) → fixed; bugs re-review (APPROVED, 1 Medium — params collections) → fixed; fix-verifier: ADDRESSED, no breakage.

## Deviations

- rpdo changed the call graph only; analyze_method/get_outgoing_calls stay syntactic (see open question).

## Open questions (filed: dotlens-zlwe)

### analyze_method and get_outgoing_calls list no compiler-inserted calls
- **Kind:** decision
- **From:** dotlens-rpdo; `IntelligenceHelpers.EnumerateOutgoingCallsAsync`, `AnalysisHelpers`
- **What happened:** rpdo assumed analyze_method's outgoing calls use the AnalysisHelpers call graph; they don't — they list calls found in syntax, so foreach enumeration, spreads, deconstruction, implicit conversions and operators are missing there, while find_callers reports those sites (and the recursion analyses now follow them). An agent asking "what does this method call" gets a smaller answer than "who calls X" implies.
- **Options:**
  - A. Keep outgoing calls syntactic and say so in the tool descriptions.
  - B. Back analyze_method/get_outgoing_calls with the call graph (or ImplicitCalls), so they list compiler-inserted calls with a kind — a feature-sized follow-up touching result shapes and tests.
- **Recommendation:** B as a follow-up if agents use outgoing calls for impact analysis; at minimum A now. Not checked: how the descriptions currently phrase outgoing calls.

### Two collection shapes over anonymous types stay unresolved
- **Kind:** decision
- **From:** dotlens-q9bb; `ImplicitCalls.cs` (BindInPlace)
- **What happened:** find_references/find_callers still miss the Add calls when a generic method infers the collection type from the collection's own elements (`Only([new { A = 1 }])`, `Gather<T>(params Bag<T>)`), and when the method wins overload resolution only on how the elements convert. A target-typed `new()` gives inference nothing, so the in-place bind cannot recover the type. Both are listed in the tool descriptions, as the acceptance allowed.
- **Options:**
  - A. Accept, documented — rare shapes (anonymous types flowing into generic collection inference).
  - B. Pursue the heavier route (a copied syntax tree with a typed stand-in per site, one extra compilation each) — closes it at a cost with its own gaps (span/pattern operands, ref-struct lambda capture).
- **Recommendation:** A. Not checked: frequency in real code.
