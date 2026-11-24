# Primary constructor lookups — dotlens-dlik, dotlens-21y3 (2026-11-23)

## Acceptance results

- dlik [run]: by name and parameter-list position, both tools; base argument list resolves for get_outgoing_calls only (see open question).
- 21y3 [run]: alias base call listed once in find_references, analyze_method, analyze_change_impact; find_unused_code counts it.
- [run] full suite: 3032/3032.

Commit 4c0e50f. Review: bugs APPROVED, 1 Medium (acceptance wording, below). Cost measured on DotLens.slnx: find_unused_code +1%.

## Open questions (filed: dotlens-u0ov)

### analyze_method at a primary constructor's base argument list analyzes the base constructor
- **Kind:** confirm
- **From:** dotlens-dlik; `RoslynHelpers.FindSymbolAtPosition`, `SymbolLookupService`
- **What happened:** dlik's acceptance asked that get_outgoing_calls and analyze_method both resolve the primary constructor from a position on the base argument list (`class C(int y) : Base(y)`, caret on `Base(`). Only get_outgoing_calls does, because it looks up the *enclosing* method. analyze_method follows the existing rule that a position on an argument list stands for the member being called (as for `new T(` and `: base(`), so it analyzes `Base(int)`. A test pins this. analyze_method reaches the primary constructor by its parameter list or by `C..ctor`.
- **Options:**
  - A. Keep it — one consistent argument-list rule for every position-taking tool.
  - B. Special-case analyze_method at a primary constructor's base argument list to the primary constructor — matches the nib's wording, but makes that one position mean something different from `: base(` in an explicit constructor.
- **Recommendation:** A. Not checked: whether agents use the base argument list as a position to reach the primary constructor.

## Follow-ups

- dotlens-o275.
