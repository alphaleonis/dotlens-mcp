# Records held in library tuples — dotlens-qnrh (2026-11-21)

## Acceptance results

- A record or struct held in ValueTuple, Tuple, KeyValuePair, ValueTask or Lazy, reached only through ValueType, IComparable, IStructuralEquatable, IStructuralComparable, ITuple or object, keeps its printed/compared members; nested holders and self-constrained type parameters too. Runtime probes (reflection over holder interfaces, nested KeyValuePair TryFormat, IStructuralEquatable comparers) are tests.
- [run] full suite: 2770/2770.

Commit bca0da2. Reviews: bugs (2 Medium) → fixed; bugs re-review (APPROVED, 0; a set-aside real miss folded in) → fixed; bugs re-review (APPROVED, 1 Medium private-helper over-count) → fixed; fix-verifier at the cap: all ADDRESSED.

## Deviations

- ValueType rows in three test classes changed expectation to used, each backed by a ValueTuple probe; the held-value fixture interface changed from IComparable to IFormattable.

## Open questions (filed: dotlens-zlwe)

### Library structs other than the probed holders, seen through their own interfaces
- **Kind:** decision
- **From:** dotlens-qnrh; `UsageAnalysis.Formatters.cs` (LibraryHolderKeys)
- **What happened:** The fix covers the probed BCL holders (ValueTuple, Tuple, KeyValuePair, ValueTask, Lazy) through ValueType and the tuple interfaces. Any other library struct that holds a value and uses ValueType.Equals (which compares fields) can carry a record too, e.g. a boxed `List<T>.Enumerator` seen as `IEnumerator` or `IDisposable` compares `Current`. Such a record's fields can still be reported unused when the only comparison goes through that interface on a reflection-created holder.
- **Options:**
  - A. Accept the gap — rare (needs a boxed library struct holding a reflection-created record, compared through an unrelated interface).
  - B. Count every library interface implemented by any library struct for every record — closes it, but undoes the precision of keying IEquatable<int> and makes formats/comparisons of most interface-typed values count every record.
- **Recommendation:** A. Not checked: how often boxed library enumerators or similar structs are compared in real code.

### Precision over-counts left in the holder rules
- **Kind:** decision
- **From:** dotlens-qnrh; `UsageAnalysis.Formatters.cs`
- **What happened:** These shapes count members as used that cannot run, so find_unused_code misses some dead code (never reports live code as dead): `where T : unmanaged, IFormattable` counts formatters on classes; every struct is treated as possibly unmanaged, including structs with reference fields; `unmanaged, IEquatable<T>` counts class records (every record implements IEquatable of itself); an IComparable constraint combined with an interface no holder implements still counts every holdable type. Each review round on these rules found one more such edge.
- **Options:**
  - A. Accept them — the tool's bias is never to report live code as dead.
  - B. File a precision follow-up for each and keep tightening.
- **Recommendation:** A unless agents report missed dead code in practice; the remaining shapes are rare constraint combinations.
