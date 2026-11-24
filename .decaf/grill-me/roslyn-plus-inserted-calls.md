# Grill Session: Reference analysis as "Roslyn's answers plus compiler-inserted calls"

## Context

- v1.1.0's ReferenceSearch (510 lines) is Roslyn's SymbolFinder plus three corrections: one result per use in a file shared by several projects, the indexer in a null-conditional access, and the declared member of a caller. It has no dispatch filtering and no ImplicitCalls.
- Since v1.1.0 (dotlens-nh23): ImplicitCalls.cs (1,989 lines, about 20 kinds of inserted call) and ReferenceSearch.cs grew to 3,940 lines. Of that, ~1,570 lines are the generic constraint search and ~400 the DispatchFilter.
- DispatchFilter is used by find_references (DispatchRule.Implicit), find_callers, find_unused_code (FindDispatchedReferencesAsync, DispatchRule.All) and get_outgoing_calls (NamedCallTargets, FindInsertedCallTargetsAsync).
- find_unused_code counts an override or interface implementation as used whenever its type is used (UsageAnalysis.GetReferrersAsync).

## Areas

| # | Area | Status | Branches |
|---|------|--------|----------|
| 1 | What the dispatch filtering removal covers | ✅ Done | 5/5 resolved |
| 2 | How inserted calls are listed | ✅ Done | 2/2 resolved |
| 3 | get_outgoing_calls and analyze_method (forward direction) | ✅ Done | 3/3 resolved |
| 4 | find_unused_code | ✅ Done | 3/3 resolved |
| 5 | Multi-target framework identity work | ✅ Done | 1/1 resolved |
| 6 | Release placement and the open nh23 bugs | ✅ Done | 2/2 resolved |

## Resolved Decisions

### 1. What the dispatch filtering removal covers

- **1.1 Calls through a base or interface member**: find_callers and find_references list exactly what Roslyn lists, with no reachability filter. Each caller that reaches the searched member only through a base or interface member it overrides or implements is marked with the member it calls (e.g. "through IEnumerator.MoveNext"). Why: any filter guesses what is impossible, and the guesses drop real callers (a subclass `Sub : Cursor, IEnumerator<string>` makes the "impossible" foreach over IEnumerable<string> reach Cursor.MoveNext). It matches VS and v1.1.0, and the mark gives the agent what the filter was for without guessing. Roslyn's FindCallersAsync on Cursor.MoveNext was probed: it lists direct calls and foreach over IEnumerable<int> and IEnumerable<string>, not foreach over List<int>.
- **1.2 find_callers' rules for written calls**: keep the base-call rule (a `base.M()` call runs only the member it names, 5i3f) and the hiding rule (a call on a `new` member does not reach the member it hides, n501). Drop the ref-struct rule (9q1v). Why: the two kept rules each follow from one language fact, cannot drop a real caller and are small. The ref-struct rule needs generic reasoning since C# 13's `allows ref struct`, and the case is rare and carries the 1.1 mark.
- **1.3 find_references' rename-scope rules**: keep both. Members related to the searched member only by hiding are left out, and so are members linked only through a member from metadata (ysxa). Why: both follow from declarations, not run-time values, so they are exact. Without the second, find_references on any ToString, Equals, GetHashCode or Dispose override lists every such call in the solution (v1.1.0's behavior). They also match rename_symbol. The multi-target matching inside the second rule (akot, zlrj, jr7f) is decided under area 5.
- **1.4 Sibling search (9ga7)**: drop it from find_callers and find_references. Why: Roslyn already finds the case. Probed with `PoolBase.Dispose` and `Pool : PoolBase, IDisposable`: FindCallersAsync lists the `using (IDisposable r)` caller, FindReferencesAsync lists it under IDisposable.Dispose, and FindImplementedInterfaceMembersAsync returns IDisposable.Dispose for PoolBase.Dispose. DotLens missed it only because its own filtering did not see that link. With no reachability filter (1.1), and with 1.3's metadata-link rule taking implemented members from FindImplementedInterfaceMembersAsync, the case is found without a solution-wide search. (An earlier version of this decision claimed Roslyn misses the case; that was unverified and wrong.)
- **1.5 rename_symbol**: out of scope. Its hiding rule (gyjx) and its refusal for members that override or implement a member from metadata (6ks6) stay as they are. Why: a rename must be exact, since a wrong edit breaks the build. Both rules use the declaration-based code that 1.3 keeps, and neither started a bug chain. 50fn is decided under area 6.

### 2. How inserted calls are listed

- **2.1 Listing rule**: an inserted call is a reference to the member it binds to, exactly as a written call to that member in the same place, and the area 1 rules decide which searches show it. A `using (x)` on `T : IDisposable` appears in find_callers on Resource.Dispose marked "through IDisposable.Dispose", and not in find_references (linked only through metadata, 1.3). Why: one rule for every kind, inserted and written forms agree, and no generic reasoning is needed because the compiler already chose the bound member.
- **2.2 Inserted-call kinds**: keep all ~20 kinds. Why: finding call sites is a fixed list that grows only with C# syntax and did not generate the bug chain; they are built and tested; removing a kind would make find_unused_code report the members it covers as unused. Check during implementation whether a delegate's Invoke can be a search target at all; if not, it matters only for get_outgoing_calls (area 3).

### 3. Forward direction

- **3.1 What get_outgoing_calls lists**: the exact mirror of find_callers. Each call is listed under the member it binds to, every member in source that the bound member overrides or implements, and every override or implementation of it in source; each entry other than the bound member names the member the call goes through. Inserted calls follow the same rule (2.1). Why: Roslyn's FindCallersAsync looks up and down the hierarchy but never sideways (probed: callers of Derived.M include b.M() through Base.M, not o.M() on a sibling Other), so both tools derive from the same declarations and agree by construction. It keeps djym's purpose without the reachability guess, and costs one override/implementation lookup per bound member.
- **3.2 Parity**: get_outgoing_calls on a method lists X exactly when find_callers on X lists that method. It stays a requirement, covered by 3.1.
- **3.3 Call kinds and method groups**: keep the construct-specific call kinds (9tya) and the methodGroup kind (sg6c). Replace the dispatch kind with 3.1's "through X" field. Why: the construct tells an agent why a line that does not name a member calls it, at almost no cost since ImplicitCalls knows it; method groups show how a method gets called later and need no reachability reasoning; dispatch described only the downward half of what the through field now covers.

### 4. find_unused_code

- **4.1 Calls through a base or interface member**: find_unused_code takes exactly find_callers' callers (1.1, 1.2) as the referrers of an override or implementation. Why: the reachability filter goes away, more referrers can only make a member look more used (the safe direction for a tool agents delete code with), and UsageAnalysis identifies implementations with FindImplementedInterfaceMembersAsync, which sees an interface that a derived class maps to a base member (probed), so the PoolBase case needs nothing new.
- **4.2 Record-generated members (reverses dcyg's option B)**: a property or field that a record's generated ToString, Equals or GetHashCode reads counts as used whenever the record type is used (option C). The formatting and equality reach analysis (UsageAnalysis.Formatters, RecordSites, RecordEquality, RecordFormatting, ~2,000 lines) goes; a hand-written ToString falls under the existing rule that an override counts as used when its type is used. Why: B asks whether a value can reach a ToString at run time, which needs the same open-ended type reasoning as the generic constraint search and produced ~10 bugs (3wnq, ou0x, ar54, 3wxk, pmuj, o9vt, qnrh, clef, wrko). C's loss is narrow (non-public records that are used, properties only generated code reads) and in the safe direction: it misses unused code but never reports used code as unused.
- **4.3 Dynamic uses (r1yq)**: keep. A member whose name and argument and type-argument counts match a use on a dynamic value counts as used by that code. Why: it mirrors the runtime binder's lookup by name at its broadest, so it only makes members look more used; without it, members called through dynamic (COM, scripting, JSON) are reported unused; it is 160 lines and started no bug chain.

### 5. Multi-target identity

- **5.1 Target frameworks**: keep one identity rule and drop the per-copy searches. Two members from .NET platform assemblies (signed with the four platform keys) with the same documentation ID are the same member; DotLens uses this wherever it matches an inserted call to the members a search covers, and in 1.3's metadata-link rule. The inserted-call scan covers every kind, including the five that Roslyn finds within one framework (foreach, using, deconstruction, GetAwaiter, collection initializer Add), deduplicated against Roslyn's results, so the per-copy searches, the mixed-framework gate and the interface-gate cache go. Why: probed with a netstandard2.0 library and a .NET app, Roslyn matches the framework copies for written calls (d.Dispose(), o.ToString() found in the app) but its inserted-call finders compare exact symbols and miss using and foreach in the app; the rule gives multi-framework solutions single-framework answers, and the bugs here (akot, zlrj, jr7f) came from the per-copy searches and their cache. Measure the extra scan cost during implementation.

### 6. Release

- **6.1 Release placement**: the simplification lands before the next release, which becomes v1.2.0 (milestone dotlens-nh23 renamed). Why: everything removed is unreleased, so users see one change against v1.1.0 rather than two; shipping first would ship the open bugs this makes moot; the work is bounded (mostly deletion plus a few rules); and the Unreleased CHANGELOG already holds Added and Changed entries (WRONG_SYMBOL_KIND, call kinds, method groups, `Type..ctor` lookup), so it is not a patch. Fallback if timing matters: a v1.1.1 cut from v1.1.0 with only the load race, the 60-second timeout and deconstruction reads.

- **6.2 Open nh23 items**: scrap y4tc, zlrj, 00i5 and m515 (tied to removed code; m515 is covered by 3.1's mirror rule). Re-check jr7f after the simplification (reproduce first). Keep 768s, 50fn, 0p9a, 6xpu, s1cd and m1g6 in v1.2.0 (small and outside the removed code). Of the unfiled open questions in phases/dotlens-nh23-batch/reflection.md, drop "find_callers lists an inserted call through a sibling but not an explicit one" (2.1 makes the forms agree) and "the gate's search of other platform copies has no test" (5.1 removes the search); the rest still need an answer. The Unreleased CHANGELOG entries that describe removed behavior get rewritten as part of the work.

## Open Branches

(none)

## Deferred Areas

(none)
