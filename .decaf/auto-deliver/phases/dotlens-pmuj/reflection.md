# Record ToString through object, tool description — dotlens-pmuj, dotlens-6a2b (2026-11-21)

## Acceptance results

- pmuj: a record created only by reflection and formatted only as object keeps its printed members (ReflectedObjectFormatting.cs fixture, UsageAnalysisRecordFormattingTests' 26-case parity theory between generated and hand-written ToString, exact-set tests). Generated and hand-written formatters share GetFormatterTypeKeys.
- 6a2b: five new description lines written from the code; RuntimeBinderTests runs the real Microsoft.CSharp binder and pins that static and extension members (classic and extension-block) do not bind to a dynamic receiver.
- [run] full suite: 2540/2540.

Commit 9ea0f20. Reviews: bugs (APPROVED with 2 Medium, 1 Low: struct constraint, lost fixture negatives, ToString vs IFormattable) → fixed; bugs re-review (2 Medium, 1 Low: KeyValuePair.ToString reaches TryFormat, unmanaged, IEquatable<X> over-match) → fixed; bugs roster=3 re-review, triggered by the regression the previous fix round introduced (1 High: key mismatch for source generics over library generics; 2 Minor) → fixed, plus a considered item (generated ToString printing object members); fix-verifier at the cap: all ADDRESSED, no breakage.

## Deviations

- Explicit ToString calls now count as formats, with a narrow index for source types, arrays and type parameters constrained to them, and the full index (IFormattable/TryFormat too) for anything else. Found by reviews, beyond the nib's wording.
- Closed constructions of invariant generic library types are keyed by type arguments plus a wildcard key.
- RecordFormattingFixtureTests: seven records' printed members now count as read because the fixture formats object; a source-based test with no object format keeps the negative cases.
- find_unused_code on DotLens.slnx: 101 → 91 results (record members in SharedTypes.cs), 25.8 s → 26.5 s measured after the first implementation only.

## Follow-ups

- dotlens-o9vt — the generated-equality rule's same gap for object-typed Equals/GetHashCode (under nh23).

## Open questions (filed: dotlens-zlwe)

### An existing dispatch test's expectation was flipped for struct-constrained type parameters
- **Kind:** confirm
- **From:** dotlens-pmuj; `UsageAnalysisDispatchTests`, `UsageAnalysis.Formatters.cs`
- **What happened:** The row `Run<T>(T value) where T : struct => value.ToString()` expected the class `Dead`'s ToString to stay unused. A runtime probe showed an unknown struct such as `ValueTuple<object>` or `KeyValuePair<object,int>` formats any object it holds, so `Dead.ToString` can run; the row now expects used. The project rule says never change a test to accommodate a bug, so this is a change of expectation backed by the probe, not by the code.
- **Options:**
  - A. Keep it — struct-constrained parameters count as object; `unmanaged` ones stay ValueType and keep their precision.
  - B. Reverse it — treat struct-constrained parameters as ValueType again, accepting a false "unused" when outside code passes a struct wrapping an object.
- **Recommendation:** A; the probe settles what the runtime does. Not checked: how often struct-constrained generic formatting occurs in real solutions.
