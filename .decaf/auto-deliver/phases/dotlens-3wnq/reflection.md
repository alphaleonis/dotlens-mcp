# dotlens-3wnq — record ToString reads in find_unused_code (2026-11-20)

## Acceptance results

Prose criteria, each settled by execution: `RecordFormattingFixtureTests` asserts the exact unused-symbol list for a dedicated fixture project covering interpolation, ToString(), concatenation, object parameters, generic methods, base records and interfaces (formatted and as conversion targets), plus records never formatted (still reported) and hand-written ToString/PrintMembers.
- [run] full suite (`--max-threads 8`): 2068/2068, exit 0.

Commit 8907859. Reviews: bugs (NEEDS_CHANGES: 1 High method groups, 2 Medium generic classes / derived via reflection, 1 Low skipped) → fixed; scoped bugs re-review (APPROVED, 3 Medium: generic interfaces, interface-typed values, extension-block method groups; 1 Low skipped) → fixed; fix-verifier at the cap: all ADDRESSED, no breakage.

## Deviations

- The fixture lives in its own project (RecordFormattingTestProject): a live ToString call in UnusedCodeTestProject makes every ToString override there count as called (filed as dotlens-ou0x).
- Per the spec's lean-wide bias, formatting a base record or a source interface counts for every record that derives from or implements it (records created by reflection or deserializers have no visible conversion).
- Skipped as lenient over-counts: generic LINQ methods over a record collection, and null/default assigned to an interface or delegate type mentioning the record.

## Follow-ups

- dotlens-ou0x — any ToString call makes every ToString override count as called (pre-existing, lenient).
- dotlens-ar54 — check whether properties read only by generated equality are reported (draft, unverified).
Both filed at the project root, outside the v1.1.1 milestone.

## Open questions

None.
