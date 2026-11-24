# Method tools on primary constructors — dotlens-o275 (2026-11-24)

## Acceptance results

- [run] four tools pinned per type shape; full suite 3143/3143.

Commit 6959550. Review: bugs APPROVED, no findings. One existing test changed its expected messages (the old messages were the defect named by the nib; reviewer confirmed).

## Open questions (filed: dotlens-u0ov)

### What the method tools do with a primary constructor
- **Kind:** confirm
- **From:** dotlens-o275; GetMethodSourceTool, AddNullChecksTool, AnalyzeControlFlowTool, AnalyzeDataFlowTool, GetMethodInfoTool
- **What happened:** Since symbol lookups can reach a primary constructor, each method tool needed a defined answer. The implementer chose: get_method_source returns the type's header (doc comments and attributes through the parameter list, base list and constraints) plus a new `initializers` list of the instance initializers the constructor runs; add_null_checks and both flow-analysis tools refuse with NOT_SUPPORTED ("a primary constructor has no body"); get_method_info keeps listing every overload and marks compiler-declared ones `isImplicit: true` (omitted when false, while get_instantiation_options always writes the field).
- **Options:**
  - A. Keep these.
  - B. add_null_checks inserts `?? throw` guards into the initializers that store parameters — useful for the common case, but cannot cover parameters only captured by members.
  - C. Data flow over the base arguments and initializers as separate regions — needs a new response shape.
- **Recommendation:** A. The refusals are honest and cheap to revisit; the `isImplicit` omission-vs-always difference is cosmetic. Not checked: whether agents call add_null_checks on primary constructors often.
