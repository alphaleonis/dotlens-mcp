# find_unused_code false "unused" — dotlens-3wxk, dotlens-r1yq (2026-11-20)

## Acceptance results

- 3wxk: `UsageAnalysisFormatterTests` (59+ cases and an exact-set test) and the RecordFormatting fixture (`HandFormattedThroughBase.cs`): a hand-written ToString on a type created only by reflection and formatted only through a base type, an interface or object is not reported; tests assert exact sets.
- r1yq: `UsageAnalysisDynamicTests` (31 cases + exact set); the three formerly skipped `UsageAnalysisDispatchTests` cases run and pass; the find_references decision is recorded on the nib.
- [run] full suite: 2402/2402, 0 skipped.

Commit 3d738dc. Reviews: bugs (NEEDS_CHANGES: 2 High, 1 Medium, 1 Low, all formatter gaps) → fixed; scoped bugs re-review (NEEDS_CHANGES: 1 High base-class IFormattable overrides, 2 Low) → fixed; fix-verifier at the cap: all ADDRESSED, no breakage. find_unused_code on DotLens.slnx: warm runs about 4-7% slower, same 99 results.

## Follow-ups

- dotlens-pmuj — printed members of a record formatted only as object.
- dotlens-6a2b — tool description and the unsourced dynamic-binder claim.
Both filed at the project root.

## Open questions (filed: dotlens-e1ur)

### find_references does not list calls on dynamic values
- **Kind:** confirm
- **From:** dotlens-r1yq; `UsageAnalysis.DynamicUses.cs`
- **What happened:** The nib asked to decide whether find_references/find_callers list dynamic call sites. Only find_unused_code counts them now, matched by member name and argument count. find_references stays exact, because a name match is a guess: `d.ToString()` would appear as a reference to every ToString in the solution, and rename and change-impact act on those results.
- **Options:**
  - A. Keep it — find_references stays exact; dynamic calls are invisible there.
  - B. List dynamic sites in find_references/find_callers as flagged candidates (a distinct kind or flag), so callers see possible uses — a follow-up; rename and change-impact must then skip or warn on them.
- **Recommendation:** A for now; B if agents miss dynamic callers in practice. Not checked: how much dynamic code real target solutions have.

### Formatting any object-typed value counts every hand-written ToString as used
- **Kind:** confirm
- **From:** dotlens-3wxk; `UsageAnalysis.Formatters.cs`
- **What happened:** A format of an object-typed or dynamic value (logging, `Console.WriteLine(object)`, `string.Format`) can run any ToString override, so it now counts for every hand-written formatter in the solution. Most real solutions format some object somewhere, so in practice no hand-written ToString is reported unused any more, and dotlens-ou0x's narrowing no longer affects ToString (it still affects Equals, GetHashCode, Dispose and other overrides). Unconstrained type parameters count as object only when their method or type is visible outside the assembly; otherwise they stand for the type arguments source supplies.
- **Options:**
  - A. Keep it — no false "unused" for formatters of reflection-created types.
  - B. Narrow it — count an object-typed format only for types that can reach object without a visible conversion (created by reflection/deserialization or handed to outside code), keeping ToString overrides of types never created reportable; a design-sized follow-up.
- **Recommendation:** A, per the tool's bias. Not checked: how many unused ToString overrides real solutions have.
