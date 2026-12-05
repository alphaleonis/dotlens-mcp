# dotlens-ha84 — Phase 6: Remove the reachability code and finish the v1.2.0 release text

## Breakdown

- dotlens-mpui — delete the reachability filter, the constraint and sibling searches, the ref-struct rule and the interface gate (pure deletion, zero-difference differential).
- dotlens-06xd — finish the v1.2.0 CHANGELOG, measure the plan's cost against e3fabd7 (the commit before the plan's first phase) and re-check dotlens-jr7f (after mpui).
- Assumption: "the Unreleased section becomes v1.2.0's" is read as its content describing v1.2.0; the heading stays `## Unreleased` until the operator cuts the release. jr7f is reproduced and annotated, never closed by the loop.

## Acceptance results

- [run] `just check` — passed on 259d73a: format clean, 3209 total, 0 failed, 2 skipped (3214 before; 5 removed tests of deleted helpers, listed in a6c373b).
- [run] `rg` for ConstraintSearch|DispatchFilter|FindSiblingsAsync|CanHoldRefStruct|FindInsertedCallTargetsAsync and for DispatchRule|FindDispatchedReferencesAsync|UseScope. in src — no output.
- [run] `nibs get dotlens-jr7f -f status` — `status: todo`; re-checked 2026-12-05, still reproduces, dated note on it.
- [manual, executed] CHANGELOG: each claim probed on v1.1.0 (installed server) and HEAD (in-process) by the implementer; the reviewer re-ran the doubtful ones. ysxa has an entry.
- [manual, executed] Measurement recorded in dotlens-06xd's and dotlens-ha84's closing summaries (find_callers object.ToString warm ~860-1000 -> ~305-350 ms; find_unused_code unchanged).

## Follow-ups filed

- dotlens-ic89 (draft, under nh23): rename the 18 OutgoingCallsParityTests whose names describe the removed rule.
- dotlens-33b6 (draft, under nh23): find_unused_code counts PoolBase.Dispose's use by a using of IDisposable, which its description ties to find_callers, which does not list it.

## Execution

### dotlens-mpui (a6c373b)
- Pure deletion: ReferenceSearch.cs 4060 -> 1796 lines, ImplicitCalls.cs 2050 -> 1974; nothing needed moving out. Differential of six tools over all 10 fixture solutions: 0 lost / 0 gained, no find_unused_code change (base-vs-base noise only in extension-block definition names).
- Removed tests that only exercised deleted helpers (listed in the commit). 18 OutgoingCallsParityTests names still describe the removed rule (e.g. `…_ReachOnlyTheTypesOfAConstructionThatCompiles`) while their asserts expect every implementation; left unrenamed for the review to judge.
- DotLens tool issue: get_diagnostics with a relative projectPath (`src/DotLens/DotLens.csproj`) returns PROJECT_NOT_FOUND; the absolute path works. Reported to the operator, no nib filed yet.

### dotlens-06xd (3a20bbd, review fix 259d73a)
- The MCP server in this session is the installed v1.1.0, not the branch, so it served as the v1.1.0 reference; HEAD was checked in-process. The get_diagnostics relative-path PROJECT_NOT_FOUND seen earlier is therefore v1.1.0 behavior, unchecked at HEAD.
- The Pool/PoolBase entry was removed: HEAD's find_callers does not list a using of IDisposable for PoolBase.Dispose, and the reviewer confirmed v1.1.0's did not either.

### Review (`bugs`, 1 iteration, APPROVED)
- 1 Low: the ysxa entry named only members that themselves override or implement a metadata member; PoolBase.Dispose also loses an unrelated using. Reworded by the conductor, with a duplicated Deconstruct sentence removed (259d73a).
- The reviewer's differential of FindReferencesAsync and find_unused_code over all 10 fixture solutions was identical; the removed interface gate agreed with the remaining base-member check on all 484 evaluations.

## Open questions (filed: dotlens-741m)

### Is relative projectPath in get_diagnostics a bug on the branch too
- **Kind:** manual-check
- **From:** dotlens-mpui; `GetDiagnosticsTool` projectPath matching
- **What happened:** The installed DotLens (v1.1.0) returned PROJECT_NOT_FOUND for `get_diagnostics` with `projectPath: "src/DotLens/DotLens.csproj"`, while the absolute path worked. Tool paths elsewhere accept relative paths. Nobody checked the branch, and no nib is filed: the operator was asked whether to file one.
- **How to check:** Run the branch's server (`dotnet run --project src/DotLens`) on DotLens.slnx and call get_diagnostics with that relative projectPath.
- **Passing looks like:** The project's diagnostics come back (or a deliberate refusal that names relative paths); if PROJECT_NOT_FOUND, file a bug nib.
