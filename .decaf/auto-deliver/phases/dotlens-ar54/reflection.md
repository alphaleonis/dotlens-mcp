# dotlens-ar54 — record equality reads in find_unused_code (2026-11-20)

## Acceptance results

- [run] `dotnet test --project tests/DotLens.Tests/DotLens.Tests.csproj --filter-method "*RecordEqualityFixtureTests.FindUnusedCode_*"`: exit 0, 2/2 (exact unused set; hand-written Equals(R?) record keeps its skipped property reported).
- [run] full suite: 2207 passed, 3 skipped (dotlens-r1yq), 0 failed.

Commit c02ce52. Reviews: bugs (APPROVED, 3 Medium: generic base records, tests that could not fail, records held in plain structs) → fixed, with seed-disable proof per site kind; scoped bugs re-review (NEEDS_CHANGES: High — types appended to an existing fixture file; Medium at confidence 50 — plain-struct policy) → types moved to a new file; the struct policy is an open question. No third review: the High fix was a test-file move with no production change.

## Deviations

- The formatting fixture created on this branch by dotlens-3wnq hashed three records meant as unformatted; the conductor changed those three calls to null checks on the same lines (no line moved).
- The same generic-base-record gap was closed for formatting (dotlens-3wnq code, same branch).

## Open questions (filed: dotlens-e1ur)

### Plain structs follow the record rule for equality
- **Kind:** confirm
- **From:** dotlens-ar54; `UsageAnalysis.RecordSites.cs` (struct holders)
- **What happened:** A record held in a plain (non-record) struct used as a hash key was reported unused, though the struct's inherited `ValueType.Equals`/`GetHashCode` compare every field and so run the record's equality. The run made any source struct without its own `Equals(object)` a holder like a record. Side effect: the struct's own fields now count as read wherever the struct is compared, hashed, boxed or passed to outside generic code, so an unread field of such a struct is no longer reported in those cases. The nib's rule names records only.
- **Options:**
  - A. Keep it — no false "unused" for records inside structs; plain structs get the lenient record policy.
  - B. Keep structs exact for their own fields — count a struct only as a holder of records, not its own fields; small change in `TargetsIn`, plus fixture expectations.
- **Recommendation:** A, matching the tool's bias; B is reasonable if you want unread struct fields reported. Not checked: how common compared structs with unread fields are.
