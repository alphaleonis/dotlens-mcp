# dotlens-jr7f — find_references and rename_symbol across linked members' projects

## Execution
- Series agent, test-first. New `ReferenceSearch.FindRenameScopeAsync`: Roslyn's search, then every linked source member that is not below the searched member's own bases (`IsBelow`, `GetOwnBaseMembers`, no search) is searched in every project that can refer to it, until no new link appears; the hiding and metadata-link rename rules then apply to everything found. rename_symbol renames the names only those searches find (`FindLinkedRenameNamesAsync`, `AddLinkedNamesAsync`, merged with Roslyn's edits by token).
- Conductor decisions mid-build:
  - Approved the changed expectation in `OutgoingCallsParityTests.FindReferencesAndFindCallers_SiblingThroughMetadataMember_FollowTheOtherSameNamedInterfaceToItsOwnImplementers`: find_references also lists the other project's three uses (the linked member's own uses; the test's summary had pinned the gap).
  - The spec's "find_callers … with B's call left out" was stale: since 3504ee0 (Rule 1) find_callers lists B's call through Both.M. The test pins today's 4 sites.
  - The implementer's proposed follow-up (B depends on A, so Roslyn searched B before discovering IB.M) was ruled in scope and fixed: the first version's "covered projects" shortcut missed it.
- Cost: warm find_references on DotLens.slnx, same tree: object.ToString ~585 → ~565 ms, IDisposable.Dispose ~880 → ~890 ms, identical sites. Differential over the fixture solutions (9517 members): 13840 sites, 0 lost, 0 gained.

## Review (bugs, CODE_REVIEW_2026-12-06_20-51-48)
- APPROVED, Medium 1, Low 1.
  - #1 Medium: the linked search skipped source-generated documents. Fixed (TDD) with a test incremental generator; it exposed a crash in AddLinkedNamesAsync on a generated document, now skipped as Roslyn's rename does. Fix-verifier: ADDRESSED, no breakage.
  - #2 Low: one more find-references search per rename of a hierarchy member (~230 ms on WorkspaceManager.Dispose). Skipped.
- Set aside by the reviewer: a pre-existing rename refusal gap (a linked member that implements a metadata member gets renamed and its project stops compiling) — filed as draft dotlens-6l7t, placed after dotlens-50fn, whose shared refusal check it touches. Unverified: the added rename edits skip Roslyn's conflict resolution; no breaking case was built.
- Conductor reflowed one doc comment the reviewer noted.

## Acceptance
- [run] LinkedMemberAcrossProjectsTests: 15/15 (IA/IB, extern-alias, dependent-interfaces, chained E, OwnB layouts; generated uses) ✓ — find_references, analyze_change_impact and analyze_method list B's call; find_callers lists today's sites (see decision above); rename_symbol renames B's call and every project compiles.
- [run] `just check`: build succeeded; 3254 tests, 3252 passed, 2 skipped ✓. Commit f477800.

## Open questions (filed: dotlens-xlx6)

### A pinned "stays out" test now expects the other project's uses
- **Kind:** confirm
- **From:** dotlens-jr7f; tests/DotLens.Tests/Integration/OutgoingCallsParityTests.cs (`FindReferencesAndFindCallers_SiblingThroughMetadataMember_FollowTheOtherSameNamedInterfaceToItsOwnImplementers`), commit f477800
- **What happened:** First and Second each declare their own IClear, linked only through List<int>.Clear. find_references on First's IClear.Clear already listed Third's uses of Second's IClear; the test pinned that Second's own uses stay out. With jr7f's rule (search each linked member's own projects) it now lists them too, and rename_symbol renames them. The conductor approved this as following the nib's rule.
- **Options:**
  - A. Keep it — find_references lists every use of each linked member, and the rename keeps Second compiling.
  - B. Exclude members linked only through a member from metadata from the extra search, so the old answer returns; a rename would then leave Second's uses on the old name.
- **Recommendation:** A: it is the same linked member whose uses in Third were already listed; listing them only outside its own project was the gap jr7f closes.
