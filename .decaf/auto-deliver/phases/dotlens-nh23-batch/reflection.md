# nh23 batch run, 2026-11-24

Operator variation: every scoped nib implemented and committed first (one serial implementer per area, full suite and one commit per nib by the conductor), then one review pass over main@ec870d3..HEAD. Scope: h1xt, akot, 9ga7, 6ks6, 3au2, 0p9a, 6xpu, s1cd (y4tc excluded by the operator).

## Per nib

### dotlens-h1xt — aa74dc1
- Event-level find_references and find_callers on an override of `ObservableCollection<T>.CollectionChanged` list the base event's uses in both frameworks, exactly. Full suite 3274/3274.
- A mutation showed the explicit uses come from Roslyn's cascade, not from `FindTargetBaseCopiesAsync`; the tests pin the result, not the copy path.
- The find_callers tool rejects events, so the implementer also tested the accessors; find_callers on an event accessor returns nothing (pre-existing, also single-framework). That Theory moved to bug dotlens-m1g6.

### dotlens-akot
- The interface-gate cache is keyed by ID plus declaring file paths (source) or ID plus assembly name / platform (metadata). The nib's literal case passed before the fix; the bug shows only when one search meets both same-named interfaces (extern-alias layout), whose tests failed before the fix.
- In every layout the implementer ran, the shared cache made find_references list too few of the *other* interface's metadata-implementer calls; it never dropped a caller find_callers lists, contrary to the nib's wording.
- Probe: `FindImplementationsAsync` crosses versions of one assembly but not platform copies; the gate now searches other platform copies, a branch no test reaches. Follow-ups (drafts, reproduce first): dotlens-zlrj (platform-copy implementer miss), dotlens-jr7f (search skips non-dependent projects).

## Open questions

### ysxa's find_references change has no CHANGELOG entry
- **Kind:** decision
- **From:** dotlens-akot (noticed); dotlens-ysxa, `CHANGELOG.md`
- **What happened:** ysxa (ec870d3) made find_references, analyze_change_impact and analyze_method drop uses linked to the searched member only through a member from metadata. That is a user-visible change against v1.1.0, and Unreleased has no entry for it. akot's fix to ysxa's cache needs none of its own, since the cache is unreleased.
- **Options:**
  - A. Add a Fixed entry for ysxa before the release — one line in CHANGELOG.md.
  - B. Leave it out — the release notes understate what changed in find_references.
- **Recommendation:** A; the change alters results users see. Not added in this run because ysxa is closed and outside its scope.

### The gate's search of other platform copies has no test
- **Kind:** confirm
- **From:** dotlens-akot; `ReferenceSearch.FindLinkedThroughMetadataAsync`
- **What happened:** For a metadata interface, the gate now also searches the implementers of its other platform copies, because a probe showed `FindImplementationsAsync` does not cross them. No input reached that branch, since Roslyn's cascade never contained a member only those implementers lead to (see dotlens-zlrj). It fails open (lets members through), so the cost of it being wrong is extra listed uses, not drops.
- **Options:**
  - A. Keep it — the safe side under the "never drop" rule; revisit with zlrj.
  - B. Remove it until zlrj gives a reachable case — less untested code, but a drop if the cascade ever contains such a member.
- **Recommendation:** A, per the permissive-over-exact rule for caller analysis.

### find_callers lists an inserted call through a sibling interface member, but not an explicit one
- **Kind:** decision
- **From:** dotlens-9ga7; `ReferenceSearch.FindCallersAsync`, `FindImplicitUsesThroughSiblingsAsync`
- **What happened:** After 9ga7, find_callers on `PoolBase.Dispose` lists `using (resource)` over an `IDisposable` that can be a `Pool`, but not `((IDisposable)resource).Dispose()`, which find_references lists. That follows find_callers' documented one-way rule for explicit calls (the existing `coll.Clear()` for `IClear.Clear` difference), but the compiler-inserted and explicit forms of the same call now disagree.
- **Options:**
  - A. Keep the one-way rule for explicit calls and document the asymmetry — no new search.
  - B. List explicit calls through a sibling too — find_callers and find_references agree; another rule for what counts as a caller, so its own nib.
- **Recommendation:** A for this release; B needs its own spec because it changes a documented rule. Not measured how often this shape occurs.

### find_callers runs a second whole-solution search when the member has siblings
- **Kind:** confirm
- **From:** dotlens-9ga7; `FindImplicitUsesThroughSiblingsAsync`
- **What happened:** When an override or implementation of the searched member also implements or overrides a member outside the searched member's chain (e.g. any virtual `Dispose` whose override implements `IDisposable`), find_callers now runs one more `SymbolFinder.FindReferencesAsync` over the solution. Other members pay nothing. Not timed.
- **Options:**
  - A. Keep it — correctness first; time it on DotLens.slnx in the review pass.
  - B. Fold the sibling uses into the existing reference search — no second pass, larger change.
- **Recommendation:** A, unless the review measures a large slowdown.

### rename_symbol's refusal for an inherited implementation leaves out "would not compile"
- **Kind:** confirm
- **From:** dotlens-6ks6; `RenameSymbolTool.GetMetadataBaseMessage`
- **What happened:** The refusal message for an implicit implementation of a metadata interface member says the member "would no longer implement" it, without "so the code would not compile", because per the nib's decision the rename compiles when the class inherits another implementation. Overrides and explicit implementations say it would not compile.
- **Options:**
  - A. Keep the softer wording for implicit implementations — accurate in both cases.
  - B. Say "would not compile" everywhere — simpler, wrong for the inherited case.
- **Recommendation:** A.

### WRONG_SYMBOL_KIND name lookups list at most five symbols
- **Kind:** confirm
- **From:** dotlens-3au2; `SymbolLookupService.NotFoundErrorAsync`
- **What happened:** The spec says a name lookup that finds several symbols lists each one's kind and name. The implementation lists five, then "and N more", the same cap the ambiguity error uses, since a simple name can match dozens of symbols.
- **Options:**
  - A. Keep the cap of five — short errors, matches the ambiguity error.
  - B. List every symbol — as specified, long messages for common names.
- **Recommendation:** A.

### WRONG_SYMBOL_KIND names drop nullable annotations
- **Kind:** confirm
- **From:** dotlens-3au2
- **What happened:** A constructor `Widget(string? name)` is named `'Widget.Widget(string)'` in the message. The names are for telling the agent what it hit, not for re-use as a lookup.
- **Options:**
  - A. Keep it.
  - B. Include the annotations — one display-format flag, more precise.
- **Recommendation:** A unless the review finds a lookup form that needs the annotation.
