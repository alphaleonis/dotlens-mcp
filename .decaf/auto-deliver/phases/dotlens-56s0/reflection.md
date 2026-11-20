# Compiler-inserted calls — dotlens-56s0, dotlens-l4ju (2026-11-20)

## Acceptance results

Prose criteria, each settled by execution: `ImplicitCallTests` (a 40-case theory over every shape, a 14-case dispatch theory, boundary, hierarchy, generic-receiver and generic-block tests) asserts exact locations, kinds and callers; l4ju runs on both a two-target and a single-target project. `UnusedCodeFixtureTests` guards find_unused_code.
- [run] full suite (`--max-threads 8`): 2142/2142, exit 0.

Commit 9116c26. Reviews: bugs (NEEDS_CHANGES: High — Dispose matched every foreach; Medium — property kind) → hierarchy rule; scoped bugs re-review (NEEDS_CHANGES: High name-based interface check, 3 Medium) → symbol-based dispatch, one rule for all implicit references; fix-verifier at the cap found one Medium regression (type parameters of the calling code) and then one Low (array type arguments), both fixed test-first and verified.

## Deviations

- Compiler-inserted property uses are `read`, not `call` as the acceptance (written by the conductor when filing) said; the nib carries the amendment.
- One rule now governs every implicit reference, Roslyn's own included: listed only within the searched member's hierarchy, with receiver dispatch. Explicit references keep Roslyn's cascade.
- find_unused_code reports more in one case (see the open question).

## Follow-ups

- dotlens-e8cv — compiler-inserted calls with no Roslyn binding API (tuple conversions, tuple equality, collection-expression Add, async builders). Filed at the project root, outside the v1.1.1 milestone.

## Open questions (filed: dotlens-e1ur)

### find_unused_code now reports Dispose of an IDisposable class that nothing creates
- **Kind:** confirm
- **From:** dotlens-56s0; `ReferenceSearch.ImplicitCallFilter`, `UnusedCodeFixtureTests.FindUnusedCode_InterfaceImplementationsAndOverrides_RunWhenTheirTypeIsUsedOrTheirBaseIsCalled`
- **What happened:** Before, Roslyn reported any `using` statement as a reference to every `Dispose` that implements `IDisposable`, so `find_unused_code` counted every `Dispose` as called once any `using` ran, and the fixture test said so on purpose. With implicit references now matched by the receiver's type, a `using` on `Handle` no longer calls `DeadHandle.Dispose`; since nothing creates a `DeadHandle`, its `Dispose` (and the `Release` it calls) are now reported as unused. This follows the tool's documented rule that an implementation runs when its type is used. A type created only by reflection or DI still counts through the existing hand-over rules.
- **Options:**
  - A. Keep it — consistent with the documented rule; finds dead disposal code.
  - B. Restore the conservative behavior — treat every `IDisposable.Dispose` implementation as called once any `using` runs; needs its own rule in `UsageAnalysis`, since find_references must keep the precise answer.
- **Recommendation:** A. The type itself is already reported unused in that case, so the members follow it. Not checked: how often real solutions create disposables only through paths the hand-over rules miss.

### Compiler-inserted property uses have kind read
- **Kind:** confirm
- **From:** dotlens-56s0; `FindReferencesTool.ClassifyReferenceAsync`
- **What happened:** The nib's acceptance asked for kind `call` on every compiler-inserted member. Properties the compiler reads (awaiter `IsCompleted`, `Length`/`Count` of index, range and list patterns, the list-pattern indexer) are reported as `read`, as `foreach`'s `Current` and every other property use already are; methods are `call`.
- **Options:**
  - A. Keep `read` — consistent with every other property reference.
  - B. Report them as `call` — a one-line change in the classifier plus test expectations; property kinds would then depend on whether the compiler or the user wrote the access.
- **Recommendation:** A.
