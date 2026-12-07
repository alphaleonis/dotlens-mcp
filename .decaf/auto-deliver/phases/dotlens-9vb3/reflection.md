# dotlens-9vb3, dotlens-7nvn, dotlens-b31b — rename refusals for generated code and indexer accessors

## Execution
- Review group, one implementer, one commit per item (95e2c46, 0bddfe0, bafb95c) plus the review fixes (70dd413). No explorer: the conductor read RenameRefusal and the rename flow first.
- 9vb3: `RenameRefusal.GeneratedCode.cs` holds the generator checks. The namespace check covers every project with a generated type of the namespace, wider than the spec's edited projects, because the narrower rule misses a real break (tested).
- 7nvn: `RenameMembers` shares one rename-scope search between the metadata-tie check and the linked-member check.

## Review (bugs)
- Iteration 1 (CODE_REVIEW_2026-12-07_19-38-26), APPROVED with 1 Medium (a namespace reached through an extern alias or a generated alias refused wrongly) and 1 Low (an explicit implementation renamed to its own name refused). Both refuse renames that worked before the group, so both were fixed test-first.
- fix-verifier: both ADDRESSED. Low, not run: `HasNamespace` accepts the new name in an extern-aliased reference that the source does not go through. Left alone as rare.
- Left alone, beyond the specs: the two awareness items listed in 9vb3's closure summary.

## Acceptance
- [run] `*NamespaceTheGeneratorKeeps*` 66, `*TypeParameterTheGeneratorKeeps*` 18, `*GeneratorFollowsTheRename*` 4, `*NamespaceThatAGeneratorAlsoDeclares*` 2, `*LinkedMemberTheGeneratorKeeps*` 52, `*LinkedMemberTheGeneratorFollows*` 5, `*GeneratedUseOfLinkedMember*` 4, `*IndexerAccessor*` 8, `*RenameSymbol_Accessor_Refuses*` 3: all pass ✓
- [run] `just test`: 3650 tests, 3648 passed, 2 skipped ✓

## Open questions
None.
