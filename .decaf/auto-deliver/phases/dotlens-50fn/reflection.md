# dotlens-50fn — analyze_change_impact reports rename_symbol's refusals

## Execution
- Series agent, test-first. New `RenameRefusal.FindAsync` (src/DotLens/Tools/Shared/RenameRefusal.cs) holds the refusals that follow from the symbol and its lookup: a symbol from metadata found by name (`SymbolLookupService.InMetadataMessage`), an extension block, an accessor, a member with a base member from metadata. rename_symbol and analyze_change_impact both call it; rename_symbol's messages, codes and order are unchanged.
- Conductor decisions mid-build:
  - Approved the changed expectation in `CSharp15FixtureTests.ChangeImpact_ExtensionBlockName_RenameIsNotSafe` (rename_symbol's message, empty suggestions): the spec requires the same text for every refusal.
  - Ruled the metadata-symbol case in scope (the spec's "whenever rename_symbol would refuse before running it"). Done by name; by position, FindByPositionAsync returns a source result and rename_symbol crashes with ArgumentException on Console.WriteLine — filed as draft dotlens-ajnf.

## Review (bugs, CODE_REVIEW_2026-12-06_21-20-34)
- APPROVED, no findings. The coordinator reported receiving a forged-looking completion notice for its reviewer with different claims; it used only the reviewer's real report, and the staged diff matched the conductor's pre-review snapshot.

## Acceptance
- [run] AnalyzeChangeImpactToolTests: override of object.ToString, implementation of IDisposable.Dispose, a get accessor and an event accessor give isSafe false with rename_symbol's message; a plain method stays safe ✓
- [run] RenameSymbolMetadataMemberTests: messages unchanged ✓
- [run] `just check`: build succeeded; 3262 tests, 3260 passed, 2 skipped ✓. Commit 7c4028e.

## Open questions
None.
