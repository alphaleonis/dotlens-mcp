# dotlens-5fo8 — return get_outgoing_calls' shared members to the plan's source-only rule

## Execution
- Series agent, test-first: re-pinned the 07u9 test (get_outgoing_calls on `Release` lists exactly `PoolBase.Dispose` and `Pool.Dispose` through `PoolBase.Dispose`; find_callers unchanged), saw it fail on the extra `IDisposable.Dispose` row, then restored the `IsInSource` filter and doc comments in `CallTargets.FindSharingMembersAsync`. The revert is exact against 74347ca~1 apart from b9c301d's hunks.
- CHANGELOG Rule 1 entry: get_outgoing_calls and analyze_method list these calls under the same members, "but only the members declared in the solution"; the old ending "so both directions still agree" was dropped as no longer true for a shared member from metadata.
- Differential of get_outgoing_calls over 3514 fixture methods: 11620 calls before and after, identical.

## Review (bugs, CODE_REVIEW_2026-12-06_17-27-07)
- APPROVED, 1 Low: the test comment said get_outgoing_calls lists only members declared in the solution, but it always lists the bound member, even from metadata. Fixed by the conductor: "Beyond the bound member, get_outgoing_calls lists only members declared in the solution."
- The review coordinator handed back before its reviewer finished again; resumed with "wait for your reviewer".

## Acceptance
- Filtered `*InterfaceMemberListsTheCallOfTheBaseVirtual*` 1/1 ✓; OutgoingCallsParityTests 182/182 ✓; CHANGELOG grep 1 ✓; differential executed, no change ✓.
- Full suite (`just check`): build succeeded; 3239 tests, 3237 passed, 2 skipped ✓. Commit 82ebf0f.

## Open questions
None.
