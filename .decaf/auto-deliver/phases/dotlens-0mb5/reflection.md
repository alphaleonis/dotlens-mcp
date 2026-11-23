# Primary constructors — dotlens-0mb5, dotlens-bhjj (2026-11-23)

## Acceptance results

- 0mb5 [run]: no exception for struct/record struct/generic primary constructors; pre-existing on main (afde040).
- bhjj [run]: base call listed under the primary constructor at get_outgoing_calls' location, both directions.
- [run] full suite: 2999/2999.

Commit 91007b9. Review: bugs APPROVED, 1 Medium (GetCallingSymbol scope) → fixed; fix-verifier ADDRESSED.

## Notes

- The installed DotLens MCP server (an older build) gave wrong outgoing calls for primary constructors during the implementer's checks; the branch code is correct. Reinstall the tool from this branch before relying on it for primary constructors.

## Follow-ups

- dotlens-dlik, dotlens-21y3.
