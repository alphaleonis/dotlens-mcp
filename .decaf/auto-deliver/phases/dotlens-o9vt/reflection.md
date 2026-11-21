# Generated equality through object — dotlens-o9vt (2026-11-21)

## Acceptance results

- A record created only by reflection and compared or hashed only as object keeps its fields; field-comparing structs too. UsageAnalysisRecordEqualityTests (36+7-row theories, reflection scenario), RuntimeEqualityTests (runtime probes of which calls run Equals/GetHashCode), UsageAnalysisDeconstructionTests (restored negatives).
- [run] full suite: 2679/2679.

Commit 95a8568. Reviews: bugs (3 Medium: library calls that never compare, held values through arrays/List, lost deconstruction negatives) → fixed; bugs re-review (1 High: the allowlist made ValueTask<T> reference-equal, a fix-round regression; 1 Low) → fixed by inverting the default; bugs roster=3 re-review (APPROVED, 3 Minor including a verified over-count through System.Enum and Tuple<int> bases) → fixed; fix-verifier at the cap: all ADDRESSED, no breakage. find_unused_code on DotLens.slnx: 30.2 s → 31.0 s, same 91 results.

## Deviations

- Two fixture tests' expected sets changed because live fixture code hashes object values and uses HttpContext.Items; source-based tests keep the negatives.
- The test compilation (UsageAnalysisSource) now references System.Collections.Immutable.

## Follow-ups

- dotlens-qnrh — records held in library tuples reached through ValueType or tuple interfaces (pre-existing in both rules; a test row pins the gap and the commit names it).

## Open questions (filed: dotlens-zlwe)

### Handing a value to any library method counts as comparing it
- **Kind:** confirm
- **From:** dotlens-o9vt; `UsageAnalysis.RecordEquality.cs` (GetHandedOutTypes, NoValueComparers)
- **What happened:** Library code that receives an object-typed or generic value may compare or hash it (Dictionary<string,object>.ContainsValue, LINQ Distinct/Contains, xUnit Assert.Equal), so any such hand-off now counts as an equality read of every record and field-compared struct whose keys match, the same soundness argument the operator accepted for formats on dotlens-3wxk. Only object.ReferenceEquals and the format-only Console/string/StringBuilder methods are excluded, each pinned by a runtime probe. In practice most solutions hand an object to some library method, so generated-equality fields of reachable-as-object records are rarely reported unused.
- **Options:**
  - A. Keep it — no false "unused" for fields read by library-side equality.
  - B. Narrow it — count only library parameters that can compare (collection element/key types, EqualityComparer, Assert-style APIs) via a curated list; misses unknown libraries.
- **Recommendation:** A, matching the formats decision. Not checked: how many record fields real solutions leave unused.
