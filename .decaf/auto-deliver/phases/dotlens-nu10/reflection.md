# Group dotlens-nu10 + dotlens-j5vb + dotlens-z8tp — rename refusals for symbols with no editable declaration

## Execution
- One implementer, one item per turn, commit per item (23f80be nu10, 9a1bdfe j5vb, f503b19 z8tp), one `bugs` review over the group (soft reset to tag batch-nh23-group-nu10, then back), review fixes in 09185fb, full suite once.
- nu10: rename_symbol looks up with `FindAtLeastOneAsync`, refuses a single discard/dynamic result through `RenameRefusal.FindWithoutDeclaration`, then selects the source symbol with `SelectSingleSourceSymbolAsync` (extracted from `FindSingleSourceSymbolAsync`, behavior unchanged, so by-name lookups still prefer a source match over a metadata one).
- j5vb: `RenameRefusal.FindImplicit` — implicit this/base, value, field, indexer (named kinds only). The crashes in the nib came from Roslyn's Renamer; the refusal pre-empts them.
- z8tp: `RenameRefusal.FindOnlyGeneratedFile` — every declaration (Locations plus a partial member's other part) in a SourceGeneratedDocument. New shared test generators (`tests/DotLens.Tests/Helpers/TestGenerators.cs`) gated per shape; `CallOfIBGenerator` gated on `B.IB` resolving, LinkedMemberAcrossProjectsTests unchanged.
- Before dispatch: three acceptance filters with mid-pattern wildcards (j5vb, z8tp, wtfc) reworded in the nibs.

## Review (bugs, CODE_REVIEW_2026-12-07_16-49-23)
- APPROVED, 1 Medium (confirmed by a probe): FindImplicit ran before the metadata-result check, so an indexer from metadata got the indexer message from analyze_change_impact but SYMBOL_IN_METADATA from rename_symbol. Fixed test-first (moved after the metadata check; `list[0]` case added to `*FromMetadataByPosition*`).
- 1 Low: the newly public `SelectSingleSourceSymbolAsync` reported an empty list as SYMBOL_IN_METADATA; ArgumentException guard + test.
- Fix-verifier: both ADDRESSED, no breakage.
- Pre-existing, filed as draft dotlens-b31b: the indexer-accessor refusal says "Rename this[] instead", which is now refused.

## Acceptance
- nu10 [run] `*WithoutADeclaration*` 4/4 ✓; `*FromMetadataByPosition*` 13/13 ✓ (no expectation changed).
- j5vb [run] `*ImplicitSymbol*` 21/21 ✓; `*ImplicitSymbolUnchanged*` 3/3 ✓.
- z8tp [run] `*DeclaredOnlyInGeneratedCode*` 8/8 ✓; `*PartlyGeneratedUnchanged*` 3/3 ✓.
- [run] `just test`: 3400 tests, 3398 passed, 2 skipped ✓.

## Open questions
None.
