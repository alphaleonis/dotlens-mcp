# Ref struct equality reads — dotlens-wrko (2026-11-23)

## Acceptance results

- [run] equality path excludes ref structs; lookup and acceptance theories, mutation 15/18 fail.
- [run] full suite: 2993 passed.

Commit 4c9f5e2. Review: bugs APPROVED, no findings. The reviewer traced the "operator == counts as used with no caller" observation to a deliberate root rule (UsageAnalysis.IsOpen; operators are roots), which predates this run and errs toward "used"; not filed.
