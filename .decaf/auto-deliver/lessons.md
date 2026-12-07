# auto-deliver lessons

## dotlens-6wmq — Support .NET 11 and C# 15 (2026-11-16)
- The DotLens MCP server in this environment is the installed global tool, not branch code. After a Roslyn upgrade it can be older than the language under test (1.0.1 bundles Roslyn 5.3 and parses `union` as a method). Verify tool behavior on new syntax through tests on branch code, never through the live server.
- `dotnet build` acceptance checks for "0 warnings" must use `--no-incremental`: incremental builds skip the compiler and report 0 warnings for files with real warnings.
- Under SDK 11, MSBuildWorkspace loads `net10.0` fixtures without framework references unless they were restored first; `TestFixtureRestore.EnsureRestoredAsync` handles it. A new fixture loader should call it too.
- Shared-fixture tests (`TestFixtures.sln`) assert counts across projects: put new language-version fixtures in their own solution with a class fixture.
- A fixture file's line numbers are frozen once tests pin them, so warnings in it are fixed in the project file (`NoWarn`) rather than with `#pragma` lines.

## dotlens-fp1m — extension blocks in tool output (2026-11-16)
- xUnit v3 test filters accept wildcards only at the start or end (`*Name*`); a middle wildcard fails with exit 5 before any test runs. Write acceptance filters as `*Prefix_Name*`.
- Run one test process at a time and check machine load first. A heavy job elsewhere (another repo's vitest) made E2E MCP handshakes time out and looked like a regression. Cap with `dotnet test --max-threads 8`.
- Roslyn models an `extension(...)` block as an unnamed `INamedTypeSymbol` with `TypeKind.Extension`. Any symbol-mapping switch without that case misreports it; `RoslynHelpers.GetExtensionBlockName` gives the display name.

## dotlens-3cdx / dotlens-mmtc — references at an indexer (2026-11-16)
- Roslyn reports an indexer reference at the `[` of the argument list, so `FindNode` returns the `BracketedArgumentListSyntax`, not the element access. Code that classifies or resolves a reference must widen to the owning expression first.
- `FindNode(span)` returns the outermost node on a tie; a bare name in a tuple ties with its `ArgumentSyntax`. Use `getInnermostNodeForTie: true` when the identifier is what matters.
- A review orchestrator can end its turn while its own reviewer still runs; resume it with "do not end your turn while the reviewer runs", and stop it once its report is in so no stray test run remains.

## dotlens-rok2 / dotlens-9csy / dotlens-mvyj (2026-11-16)
- A re-review is worth it when a repair round rewrites a message format or a shared path: rok2's second review caught two listed forms that did not round-trip. A test that re-reads every listed candidate turns that claim into a check.
- When a new test would pin a known defect (a delegate declaration without its signature), fix the defect in scope instead of asserting it.
- An `Assert.Skip` on "diagnostic not generated" hid a project that loaded with no framework references. MSBuildWorkspace raises no `WorkspaceFailed` for that; check `MetadataReferences` or the corlib instead.

## dotlens-y9u9 / ur5r / fkf7 / pvb8 (2026-11-16)
- Bug queues grow when each fix files its neighbors. Folding same-tool or same-root findings into the current fix (and grouping the rest by tool) kept the count from 10 to 12 to 11 instead of compounding.
- Rules about "inside vs outside a declaration" need the full span (doc comment, attributes) and file-path matching; multi-targeted projects give each target its own syntax tree for the same file.
- A source symbol can have no syntax of its own (generated accessors); any "is this source?" check must fall back to its locations.

## dotlens-tmdg — null-conditional indexer references (2026-11-17)
- Roslyn 5.12's find-references and find-callers miss or misplace indexers after `?`. `ReferenceSearch` (src/DotLens/Tools/Shared) is now the single entry point for both searches; a new tool that needs references should call it, not `SymbolFinder`.
- Multi-targeted and linked files give one symbol per project. A scan that supplements Roslyn must scope by every project compiling the declaring file, match copies by documentation ID, and compare paths case-insensitively as `GetDocumentIdsWithFilePath` does. Two re-reviews each found a gap here.
- `sync_documents` updates one document per path, so linked copies can be stale; never let position alone identify a symbol across copies.

## dotlens-9zjg — sync_documents linked copies (2026-11-17)
- A stale-copy test must read every copy's text before editing the file: Roslyn loads document text lazily, so an unread copy picks up the new file on first read and the test passes without the fix.

## dotlens-jxhi — sync changes leaking into later writes (2026-11-17)
- DotLens keeps its own Solution beside the MSBuildWorkspace's; TryApplyChanges diffs against the workspace's, so any in-memory-only change (sync, added file) is re-applied by the next write. UpdateSolution now keeps the two in step.
- Reviews keep turning up pre-existing bugs next to the fix (12 to 15 open over three bugs); file them grouped by tool so the queue grows by area, not by symptom.

## dotlens-p6xt — using-directive layout (2026-11-17)
- Rewriting a SyntaxList with WithUsings drops the trivia of removed nodes: file headers, directives and blank lines go with them. A layout helper has to move leading trivia explicitly and treat directives as group boundaries.
- A parse-without-diagnostics guard in the test helpers (input and output) caught directive placement errors that exact-text assertions alone did not frame.
- Filtered test runs slowed from seconds to minutes late in the session; check machine load before reading a slow run as a regression.

## dotlens-c293 — using scope (2026-11-18)
- Removing a whole-document formatter changes the output of tools that leaned on it to clean up trivia (indentation of a using moved off a shared line, line breaks after reordering). Each such cleanup has to be done by the layout code, with a test per indentation style.
- A using inside a namespace binds relative to it; any tool that writes a name into a nested scope has to bind it at the target position, not at file level.
- A reviewer's filtered run can move to the background on a shell timeout and still be running; say so in the review brief, or a second run overlaps it.

## dotlens-4cfl — using sort and name binding (2026-11-18)
- To match an IDE behavior, run Roslyn's own implementation in a test (`Formatter.OrganizeImportsAsync`) and compare against it; reading Roslyn's source got the comparer options wrong twice.
- A culture test proves nothing unless the old comparer orders its inputs differently under that culture; temporarily restore the old code and watch the rows fail.
- An acceptance line about which API a tool calls is not settled by output-equality tests; settle it by inspecting the call site and say so.

## dotlens-zwvv — using grouping (2026-11-18)
- c293, 4cfl and zwvv were one requirement found in three pieces: "order usings as Roslyn's Organize Imports does". When a fix's reviews keep finding the same kind of gap, rewrite the spec to the underlying requirement and its oracle (here Formatter.OrganizeImportsAsync) before filing the next piece.
- Per bug the time split was roughly implementation 11-31 min, review and fix rounds 35-45 min, verification 5 min; the serial one-test-process rule and full-suite runs in every role dominate.

## dotlens-c5qn — workspace document writes (2026-11-18)
- A write that consults MSBuild must decide everything before the workspace writes: two review rounds found regressions where a post-apply evaluation or refusal left disk and the solutions disagreeing. Plan, refuse, then only write.
- `dotnet msbuild -getItem` evaluates the outer build of a multi-targeted project and returns no Compile items; pass -p:TargetFramework per workspace project. Pass -noAutoResponse so a repo's Directory.Build.rsp cannot change the evaluation or drop a binlog.
- Under the operator's new rule, implementers and reviewers ran filtered tests only; the conductor's single full suite (1466) passed first time.

## Reference search group — cr8j, 6nks, piat (2026-11-18)
- First area group: one implementer, one review, one fix round and one full suite closed three bugs in about 25 minutes, against 55-80 minutes per bug before.
- Ref-ness of an argument comes from the parameter (IArgumentOperation.Parameter.RefKind), not the argument's keyword: ref passed to an in or ref readonly parameter reads.

## Symbol lookup group — k6gs, 1mt4 (2026-11-18)
- Identity rules for "same symbol" are the regression magnet: each round fixed one case and broke another (cross-project hiding, BCL duplicates per framework, linked files). Enumerate the identity cases first (same declaration in several projects, same name in different declarations, source vs metadata copy, framework builds) and test all of them before choosing a key.
- A string minimum over "PATH:offset" orders offsets as text; compare structured keys.

## Declaration display group — nvro, b6ue (2026-11-18)
- Folding an implementer's out-of-scope finding into the fix round is cheap only when it is small: the folded type-declaration work (base lists, constructed generics, metadata interfaces) caused every regression the later reviews found. Fold mechanical leftovers; file design-sized ones.
- Metadata lists a base class's interface on a derived type only when the derived type re-implements it; filtering by the base's AllInterfaces hides real declarations.

## WorkspaceManager group — 33p3, 57wx (2026-11-18)
- A "project is broken" heuristic needs a positive signal of the broken state (no assets file naming the project), not only the symptom (no System.Object), or by-design projects get false warnings.
- A single review plus a cheap fix check sufficed when the fix round was narrow predicates and docs; the costly multi-round groups were the ones where the fix round added new behavior.

## Type members group — iqdg, p0yq, ynf5, mh8u (2026-11-19)
- Check a nib's stated premise against the source of truth before briefing it as a decision: the brief repeated the nib's wrong reading of the C# spec, and the implementer rightly refused it.
- When a heuristic keeps producing review findings round after round, replace it with the simplest rule that never loses information and record the trade-off as an open question.

## find_unused_code group — gsy6, uk3e (2026-11-19)
- For a tool whose output users delete code on, state the bias up front ("a false unused report is worse than a missed one") in every brief: two rounds of narrowing a rule for precision each brought back false positives until the brief said so.
- Rules about "is this type handed to a framework" belong to the semantic model, but the syntax walk that finds the owning construct must stop at the reference's own type-name path, or every enclosing generic call matches.

## dotlens-jadz (2026-11-19)
- An end-to-end test through the real server and worker found a startup bug (worker spawn under `dotnet DotLens.dll`) that every in-process test missed; the server/worker boundary needs at least one such test per reply shape.

## dotlens-w6b1 — cognitive complexity (2026-11-19)
- A spec-conformance bug goes fastest when the implementer reads the reference implementation (SonarC# via gh api) beside the spec: it settled two open decisions and exposed where the reference itself departs from the spec. One implementer pass and one approving review, about 20 minutes.

## Type members group — var9, qx4f (2026-11-19)
- Two small same-tool bugs in one implementer pass and one approving review took about 15 minutes; a guard test that scans source for a class of mistake (tool names in strings) costs little and closes the class, not the instance.

## dotlens-2hzp — using options (2026-11-19)
- With Roslyn as the oracle, the first review still found three divergences and the re-review two more, all on input shapes the implementer had not enumerated (global vs plain alone, trivia under extern aliases, directives on the first using). Ask the implementer up front for a table of input shapes run through Roslyn, not only the cases the nib lists.
- UsingDirectiveLayout has drawn correctness findings in 10 reviews since 2026-11-17; treat any change there as re-review-worthy by default.

## dotlens-0zzn — indirect recursion (2026-11-19)
- Fixtures added to a shared fixture project can break tests elsewhere (a first-search-result lookup, a maxResults-truncated scan); have implementers who add fixture files run the classes that scan the whole project before handing back.
- A "compile-time binding" rule needs every compiler-inserted call enumerated up front (accessors, foreach/await/deconstruction patterns, record members, implicit base calls); each review round found another family.
- When Roslyn exposes no binding, writing the call into a copy of the compilation and binding it there beat a hand-written overload rule, but the copy has to keep the original declaration accessibility.

## dotlens-nqd2 (2026-11-19)
- A mechanical async conversion across 49 call sites passed one review with no findings when the brief named the one judgment per call site (which solution the symbol came from).
- Renaming a parameter by sed missed named-argument call sites in tests; use rename_symbol for any rename, even a one-file one.

## dotlens-mudz (2026-11-19)
- A test that asserts current output to document behavior can pin a bug; when a review flags one, file the bug and reference it in the commit so the expectation is not mistaken for intent.

## dotlens-eyrn (2026-11-19)
- A documentation ID is not a declaration identity: same-named local functions and same-assembly-name projects share one. Group "same declaration" by symbol equality or by kind+name+file+span.

## Directive-split usings — zp7k, s5uh (2026-11-19)
- Asking the implementer to run a table of input shapes through Roslyn before coding worked: one review, no correctness findings, against three to five rounds for dotlens-2hzp in the same file.
- Per-case solution reloads in theory tests cost minutes; a class fixture with a before/after state check kept isolation at a fraction of the time.

## dotlens-ljme — Extension kind filter (2026-11-19)
- A one-value enum addition passed review in one pass when the brief named every consumer of the enum to check (find_references) and asked whether the search path even offers the symbol to the filter.
- Adding an enum value mid-list renumbers the integer values System.Text.Json's string-enum converter still accepts; append new values to enums that tools take as parameters.

## dotlens-r1yu — C# 15 unions as unions (2026-11-19)
- A feature whose nib carried a Roslyn probe table and the operator's decisions went through one implementer pass and one approving review with no findings, about 15 minutes end to end; asking the implementer to extend the table (21 shapes) before coding settled every edge the review would otherwise have raised.
- When the compiler forbids a mix (CS0261: partial parts must all be unions or all structs), "any declaring syntax" and "all declaring syntaxes" coincide; probe for such a rule before writing a per-part keyword decision.


## dotlens-lv16 — bounded recursion search (2026-11-19)
- A differential check against the code being replaced (old vs new answers for every declaration, in several query orders, over three real solutions) gave a behavior-preserving rewrite one approving review with no correctness findings; brief it whenever a change claims "same results".
- A timing harness needs its warm-up to run the whole measured sequence, sync path included: tiered JIT made whichever cell ran first look 600 ms slower, which read as a failed acceptance criterion. Check a surprising timing by swapping the cell order before blaming the code.

## Deconstruct reference search — aogb, hmk5 (2026-11-20)
- Roslyn's `ReferenceLocation.IsImplicit` is the oracle for "the compiler inserted this call"; it replaced a syntax guess and fixed seven implicit-call families at once. Roslyn also reports references inside SuppressMessage target strings and crefs, so any rule keyed on the referenced symbol's kind needs an in-code guard.
- Folding the survey's "same fault, different mechanism" cases (operators, constructor initializers) cost one scoped re-review that found one Medium (string-literal references); one approving first review, about 40 minutes for the group.

## dotlens-xs35 — active solution race (2026-11-20)
- An acceptance rule that names only the race it fixes ("the auto-load stays inactive after an explicit request") left the unload path order-dependent; two review rounds each found one more interleaving. For activation/ownership races, brief the implementer to make every outcome independent of completion order and to check each pre-existing fallback (unload, reload) against that, not just the listed interleavings.
- A fake loader the test completes by hand made 29 interleaving tests deterministic and fast; three reruns each stayed 29/29.

## dotlens-3wnq — record ToString reads (2026-11-20)
- A "lean wide" over-approximation still went three review rounds, each finding a family of flows the shape table missed (method groups and delegate variance, generic types in source, inheritance of type-parameter marks). For "can a value reach X" rules, brief the flow families up front: conversions, delegates, generic type and method parameters, inheritance, reflection-created instances.

## Compiler-inserted calls — 56s0, l4ju (2026-11-20)
- Adding references that Roslyn misses also means deciding which of Roslyn's own implicit references to keep: matching new sites against the whole find-references cascade listed every foreach in the solution for any Dispose. Decide the matching rule (the searched member's hierarchy plus receiver dispatch) before the scan, and apply it to Roslyn's implicit results too, or the answers mix two rules.
- Receiver-dispatch rules need generics enumerated on both sides: the implementation's type parameters, the calling code's type parameters, variance, arrays of type parameters. Each side cost one review or verifier round.

## dotlens-ou0x — dispatch-aware override calls (2026-11-20)
- Reusing the receiver-dispatch filter built for 56s0 made this a one-review fix (one Medium, tuple elements); building it once as a shared rule paid off within the same day.

## dotlens-ar54 — record equality reads (2026-11-20)
- An exact-set fixture test can pass for the wrong reason when another rule (formatting) already keeps the member used; a seed-disable pass (turn off each rule once, see which test fails) exposed eight blind records. Ask for it whenever two rules can mark the same member used.
- An operator-refined nib with the rule and the hard trade-off decided went through one review round with fixes and one confirming re-review.

## dotlens-e8cv — no-API implicit calls (2026-11-20)
- Name-based gates for very common member names (Add, Create, ==) cost real time in find_unused_code (~15% on DotLens.slnx); measure on the repo's own solution before and after, and gate on the type's role, then re-check the role gate for inherited and extension members, which the verifier caught.

## Formatters and dynamic — 3wxk, r1yq (2026-11-20)
- "Which method runs" questions (inherited formatters, re-overrides, new-slot ToString, interface implementations overridden in derived classes) took two review rounds to pin; brief the runtime-dispatch table (implementation, nearest override, re-implementation, new slots) up front for any rule about which override a call reaches.

## ot9m, 130f (2026-11-20)
- A reviewer's "not found anywhere" claim filed as a bug was half wrong; brief the implementer to reproduce every form first and report what already works, which kept the change to the real gap.
- Speculative binds over synthesized syntax that copies user code must find their own nodes by annotation; a .Single() over descendants crashed every search the shape covered.

## Record ToString through object, tool description — pmuj, 6a2b (2026-11-21)
- Each review round of a "which formatter does a value reach" rule found a gap that a runtime probe settled in minutes (ValueTuple<object> under `where T : struct`, KeyValuePair.ToString reaching TryFormat). Brief implementers to probe the runtime for every library type shape before deciding a key, and to keep the probes as tests (RuntimeFormattingTests).
- A precision fix in one round (ToString calls skip IFormattable) caused the next round's regression; when a fix narrows a rule, have the implementer list the runtime paths the narrowed case still has before shipping it.
- Key-matching schemes (site keys vs formatter keys) need a pair table: every site shape × formatter shape the runtime can connect must share a key; the High in round three was a missing row.

## dotlens-o9vt — generated equality through object (2026-11-21)
- Classifying library types by an allowlist ("these compare held values") failed the first re-review (ValueTask); inverting to "unknown library overrides reach held values, a pinned list compares references" held. For rules over unknown library code, default to the sound side and pin each exception with a runtime probe.
- Walking base types to find "which Equals runs" must carry the construction along the walk: an override found on a base reaches only what flows into that base (Tuple<int> reaches int, not the derived T), and enums/delegates stop at once.

## dotlens-qnrh — records in library tuples (2026-11-21)
- Every widening of a key ("this static type can hold any record") needs the gate the neighboring path already has: the equality path stopped at "outside code cannot supply the type", the format path did not, and the third review found it. When adding a branch to one of two parallel rules, diff the gates of both.
- Reflection tests that pin a production list against the runtime (holder interfaces, self-implemented generic interfaces) made the "which types" decisions checkable instead of argued.

## dotlens-05su — spread element conversions (2026-11-21)
- A shape table run through Roslyn before coding gave a one-review fix whose only finding was a rebind-from-text limit; any code that writes a type back as source text needs an anonymous-type case in its tests.

## q9bb, rpdo — anonymous collections, spread call graph (2026-11-21)
- A new fixture member named Convert broke tests that enumerate every Convert in the fixture project; brief implementers to search_symbols each new fixture member name before adding it, and reviewers to run SymbolLookupDisambiguationTests when fixtures change.
- A nib's claim about which code path a tool uses (analyze_method via the call graph) was wrong; when filing a follow-up, verify the path with find_callers before writing it into the acceptance.

## Inserted-call targets — y8oe, b2a5 (2026-11-23)
- Each fix round in the constraint checks opened a gap one rule over (Nullable<T> interfaces, then the class+new() bound, then the Enum route). When a fix adds or removes a candidate type argument, brief the full list of reference types a value can box or convert to (object, ValueType, Enum, interfaces, Nullable<T>) and check each against every constraint kind.
- Reading the final diff after an approving review still paid: a call site that skipped a new parameter looked like a regression. It turned out unreachable, but the permissive null default it exposed was worth removing. Default new optional "unknown" parameters to the strict side, or make them required.
- A nib's "what to build" can be too narrow for its own acceptance (b2a5's filter covered only interface members, its named case bound a class member); expect the implementer to widen, and record the widening as a confirm question.

## Inserted-call targets, round 2 — awel, 39sl, pflh (2026-11-23)
- A reviewer's "pre-existing" tag is relative to the fix round, not to main: the Substitute gap was set aside as pre-existing though Substitute was new in the change. Check `git show <base>:file` before accepting the tag.
- Widening a shared predicate (ContainsTypeParameter) changed an early return two callers away; when a fix widens a helper, list its callers' early returns that key on it and test each.
- Filing follow-ups with "[Unverified] reproduce first" paid off: half of 39sl was a wrong premise the compiler settled in one probe.

## Constraint chains — zk42, cyxr (2026-11-23)
- A rewrite of a shared predicate into a solver passed its own new tests but regressed in every review round (variance, arrays, order, overflow). Before letting an implementer replace a rule with a search, have it run a differential check against main over a generated corpus of shapes (old vs new answers, every disagreement checked against the compiler) — the lv16 technique — instead of hand-picked shape tables.
- A capped review that still finds a regression against main leaves the integration branch ahead of main with a known regression; file it first in order so the next lap removes it, and record that the branch must not merge until it closes.
- Dispatching inside a REPL expression whose result field is read wrongly (undefined agentId) led to a duplicate implementer; check ListAgents before retrying a dispatch.

## zk42 cap findings — eg88, a5ee, nprv (2026-11-23)
- The differential check against main over a generated corpus caught nothing the review did not, but it held the fixes to "0 drops, 0 order dependence" across two rounds where hand-picked tables had failed every round. Ask for it up front on any change to a shared decision procedure, and have the implementer keep the generator in the scratchpad for the follow-ups.
- A search with a budget needs a canonical order, or the budget brings back order dependence; brief both together.
- A cancellation test with a pre-cancelled token through the tool can pass without reaching the code under test; test cancellation at the lowest entry point and confirm with a mutation.

## 9q1v, m7tm, chjd (2026-11-23)
- Generated corpora reported 0 drops twice while the reviewer found drops in shapes the generator never produced (receiver declared inside the implementing generic type, tuple names). A differential check is only as good as its shape space; brief the generator's axes from the code's symbol-identity assumptions (same-symbol type parameters, tuple names, nullability annotations), not only from type-system features.
- Implementer contexts passed 500k tokens across three fix rounds on this solver; for the next group in the same area, a fresh implementer with the scratchpad tooling is cheaper than resuming.

## hbf5, f051 (2026-11-23)
- After the operator froze the rule ("no drops vs main, no order dependence, over-reports accepted"), reviews stopped re-litigating over-reports and every finding was a real drop or order split; stating the acceptance rule in each review brief kept the loop convergent.
- dynamic/object, nint/IntPtr and tuple names are the identity-conversion cases a symbol comparison misses; any rewrite of a type-equality helper needs all three in its tests.

## dotlens-clef (2026-11-23)
- In find_unused_code, a test of "counted as used" on a type that the same code also constructs passes for the wrong reason (using the type counts its overrides); assert on the lower-level referrer lookup and confirm each half of a rule with a mutation.

## dotlens-7o4b (2026-11-23)
- The nib guessed the quadratic cost was in dispatch; measuring first found a weak GetHashCode (kind + name) in a shared comparer. For "make X linear" tasks, brief "profile before designing" — it turned a feared rewrite into a 13-line change.

## cxsy (2026-11-24)
- A full-suite run piped through tail lost the name of a failing test; always save the full run output to a file and grep it, so a flaky failure can be identified.

## dotlens-sg6c — method groups in outgoing calls (2026-11-24)
- A feature that reused an existing rule path (_namedCallTargets for Explicit) and shipped a two-way comparison test against the reference tool over every fixture member passed review with no findings in one round; for parity features, ask for the all-members two-way test up front.

## nh23 batch — implement all, then one review (2026-11-24)
- Implementing five nibs serially and reviewing once found 1 Medium + 1 Low over five commits, all in the one nib that added a search to a hot path (9ga7). Per-nib review would have spent four empty review rounds; a single pass over the range was enough for the rest.
- A performance fix that replaces a Roslyn search with local reasoning needs a differential check against the replaced code that includes metadata-library shapes: fixture corpora had siblings for 4 of 592 targets, and the regression (metadata subclasses) lived only in library shapes.
- Implementers should time a new search on a widely overridden member (object.ToString) before handing back; the 50x slowdown passed every filtered test.

## dotlens-9atc — find_callers as Roslyn's callers plus inserted calls (2026-11-25)
- A plan decision resting on a probe ("Roslyn finds the PoolBase case") held only for the probed shape; the implementer found the override-and-reimplement shape Roslyn misses. When a plan removes code because "the library already does it", brief the implementer to list which shapes the removed code covered and check each against the library, not just the probed one.
- A test that pins one tool to the library it wraps (RoslynCallerParityTests over 107 fixture members) found a `through` bug the targeted tests missed; for "answers like X" phases, build the parity test first in the group, not last.
- Removing a reachability filter grows answers far more than it costs time (43 -> 786 sites, same latency); measure answer size, not just latency, when a change widens a search.

## dotlens-m1g6 — event accessor callers (2026-11-25)
- A review orchestrator reported two confident findings from a premature completion notice, before its reviewer ran; the implementer's "cannot reproduce" was right. When an implementer disputes a confidence-100 finding, ask the orchestrator for the reviewer's evidence (probe and output) before dispatching a fresh fixer.
- `git stash push -- .decaf/auto-deliver` with staged code also records the staged index, so popping it after the commit conflicts. Commit the run state before a review instead of stashing it, or stash only when the index is clean.
- A "wait for quiet" check must gate the command (loop until pgrep is empty); printing pgrep output first and running anyway overlapped another repo's coverage run.
- Acceptance filters with a wildcard in the middle (`*AccessorOf*Event*`) match nothing under xUnit v3; write filters with wildcards only at the ends.

## dotlens-nt9s — find_references as Roslyn's references plus inserted calls (2026-11-25)
- A plan example can contradict the plan's own rule (2.1's "not in find_references" vs "inserted = written" and the metadata-link rule as built). Check each example against the code it names before briefing; the 5euc implementer caught it only because the brief asked for doubts.
- Fresh implementers per task (each predecessor near 450k tokens) with a shared scratch differential in the scratchpad kept every task to one pass; the parity task then needed no production fix because the differential had already run against Roslyn twice.
- Stashing run state works only while the index is clean: commit the last task first, stash `.decaf/auto-deliver`, then `reset --soft` to the group tag.

## dotlens-tqra — get_outgoing_calls mirrors find_callers (2026-11-25)
- Unifying two paths (written and inserted calls) into one rule exposed an order dependence the separate paths hid: first-entry-wins de-duplication let an override entry take a direct call's slot. When merging paths that feed one de-duplicated list, decide the precedence explicitly (direct before override before base) instead of relying on discovery order.
- A fix-verifier with an explicit baseline commit (the tree before the fix round) is enough for a single Medium fix; the baseline must be stated, since HEAD sits at the group tag during the review.

## dotlens-dswb, dotlens-jmmq — through for usings and delegate Invoke (2026-11-25)
- A skip rule phrased as "X never counts" (a type is never called) needs a search over every kind of target that Roslyn reports X for, not only the one in the bug: the delegate's constructor reports its creations under the type too, and the review caught the drop. Brief "run the rule over every searched-member kind in the fixtures, before and after" for any new skip.
- Choosing a binding rule for inserted calls (static type vs the compiler's interface call) trades answer size against re-implementation callers; record the trade as a decision and link it to any earlier question of the same shape rather than filing a second one.

## dotlens-dvjb — analyze_method on a delegate's constructor (2026-12-05)
- Briefing the implementer to run a before/after differential over every callable member in all fixture solutions (6060 methods) turned up a second affected kind (a delegate's BeginInvoke/EndInvoke) the spec did not name, and let a one-round `bugs` review approve with no findings. Keep asking for the all-targets differential whenever a rule moves into a shared helper.
- `nibs body --replace-old` needs a unique match; to tick several identical acceptance prefixes, rewrite the `## Acceptance` section with `--section --set @file`.

## dotlens-ruy9 — find_unused_code on find_callers' callers and record reads (2026-12-05)
- Briefing implementers with an explicit stop rule ("if a test change would report as unused a member v1.1.0 did not, stop and report") turned a silent behavior change into a one-question operator decision; the implementer stopped at exactly six rows with a v1.1.0 differential behind each.
- Deleting an analysis removes everything it covered, not just what the spec names: the record-equality analysis also kept plain struct fields used, which the spec never mentioned. Ask the implementer for a differential against main as well as against the release baseline, so a regression against main is visible before review.
- A filter that re-admits references by syntax (nameof, cref) over a search that walks the hierarchy both ways also admits siblings; key such a filter to the member's own base members from the start.
- Three `bugs` iterations converged with each round's findings narrower than the last; the review-group pattern (stash the trail, soft-reset to the group tag, then reset --soft to the last task commit) kept one commit per task plus one review-fix commit.

## dotlens-lhi6 — mixed target frameworks (2026-12-05)
- Deleting a search that "the identity rule makes redundant" lost sites the differential caught at once (17 cross-framework implementations): the rule covered symbol matching but not SymbolFinder's hierarchy searches. Run the differential after a pure deletion before writing the replacement, so the gap is measured, not guessed.
- A scan that adds sites Roslyn also reports must place each site at Roslyn's exact span; a whole-element span against Roslyn's first token defeated the exact-span de-duplication only for multi-token elements, which single-token fixtures never exercise. Ask for multi-token fixtures whenever sites are merged by span.
- Narrowing a lookup key to the new identity rule (GetPlatformId) silently dropped source polyfills in an unrelated consumer (dynamic uses); when a shared identity helper replaces local comparisons, check each consumer's old key for cases the new one excludes.

## dotlens-ha84 — remove the reachability code, release text (2026-12-06)
- The DotLens MCP server in an agent's session is the installed release, not the branch. It is a clean v1.1.0 reference for CHANGELOG contrasts, but any "DotLens tool bug" seen through it must be re-checked at HEAD before filing.
- A CHANGELOG written during a plan drifts silently: the plan never touched it, so every entry described pre-plan rules. Rewrite it from probes on both the release and HEAD, not from commit messages.
- A pure deletion of ~2300 lines passed a six-tool differential with zero changes; instrumenting the removed gate (does it ever disagree with the check that stays?) was the cheapest proof it was redundant.

## 2026-12-06 — dotlens-jbwx group (jbwx, j1dn, tdph)
- A declaration-only rule that walks every override of a member (Rule 1) must be timed on the most-overridden member in the solution (object.ToString on DotLens): the first version cost 30x there and gained nothing. Ask for timings on that member in the implementer brief, not after.
- A name pre-filter on "which interface members does this override implement" is unsound: Roslyn's FindImplementedInterfaceMembersAsync also maps through classes derived from the containing type. Cache per query instead.
- Widening a shared rule changes expectations in tests the spec never named. Brief the implementer to stop and list them; approve gains that follow the rule directly and route anything that looks like a rule choice to open questions.
- A test run's `--no-build` wrapper silently reuses a stale build; ask for a rebuild before the run that counts.
- The review coordinator can hand back before its own solo reviewer finishes; resume it with "wait for your reviewer" instead of dispatching again.

## 2026-12-06 — dotlens-5jbi
- A small single-file bug with a precise spec went red→green→approved in one pass; the spec naming the exact formula and the case list (relative, `./`, `..`, outside, unknown) left the implementer nothing to decide.
- A backgrounded `&` inside a Bash call gives no completion signal; use the harness's background mode, or wait on the PID with `tail --pid` and a deadline.

## 2026-12-06 — follow-up triage after the second dotlens-bomn run
- Apply the permissive rule (rare over-reports accepted, missing callers fixed) when filing follow-ups, not afterwards: this run filed 5 drafts for 4 items delivered, and triage then scrapped 2 (a rare over-report and a pre-existing column quirk), merged 2 that were one gap, and narrowed 1 to a test's wording. A deferred review finding that is an over-report gets filed only when it is common or misleading.

## 2026-12-06 — dotlens-y1pv group (y1pv, 07u9, ld65)
- A test-only item that pins a promised behavior in both directions is a cheap bug detector: 07u9's get_outgoing_calls half found a source-only filter that broke Rule 1's parity. Brief "stop and report if a half fails" so the conductor, not the implementer, decides whether the fix is in scope.
- Check a brief's claims about which tool uses which search before dispatch: analyze_method's incoming callers follow find_references, and find_unused_code skips every override, so "a test through each tool" can be vacuous for some tools. Ask the implementer to name which tools the shared helper actually reaches.
- An acceptance diff against `main` fails by construction for a file the branch added; write such checks against the group base tag.
- Applying the permissive rule at filing time worked: the review's one over-report was skipped, and only a missing-callee gap was filed (dotlens-5fo8).

## 2026-12-06 — dotlens-5fo8
- Before recommending that a behavior change stay, check it against the plan's spec, not only the CHANGELOG sentence nearest to it: 74347ca matched the Rule 1 sentence but broke the plan's source-only outgoing rule, and was reverted one run later.
- The review coordinator handed back before its reviewer finished a second time; the "wait for your reviewer" resume works, so brief it up front.

## 2026-12-06 — dotlens-jr7f
- A shortcut over "which projects did Roslyn already search" is unsound for links Roslyn discovers late: it walks projects in dependency order and finds a sideways link only when it reaches the linking type, after it has searched earlier dependents. Classify each linked member (below the searched member or sideways) instead of tracking projects.
- A restricted `SymbolFinder.FindReferencesAsync(documents: …)` built from `project.Documents` silently drops generated documents; build the set with `GetSourceGeneratedDocumentsAsync` too, and remember `solution.GetDocument(id)` is null for a generated document.
- A test-only generator loads through an `AnalyzerFileReference` on the test assembly; Roslyn's workspace rejects a custom `AnalyzerReference` subclass.

## 2026-12-06 — dotlens-50fn
- A spec that states a rule ("whenever rename_symbol would refuse before running") and then lists cases: build to the rule, not the list. The implementer found a fourth case (a symbol from metadata) that the list missed.
- Verify a review coordinator's "tree unchanged" claim against your own pre-review `git stash create` snapshot; this round a coordinator reported a forged-looking reviewer notice, and the snapshot diff settled that nothing had changed.

## 2026-12-06 — group dotlens-nlxu + dotlens-ic89
- A shared test file split cleanly between two items when the implementer kept hunks apart and wrote per-item patches; `git reset && git apply --cached <first>.patch` then committing the rest reproduced the staged tree exactly.
- A rename-only test task should be specified by "every name that describes the removed rule", not a line list: the list had 18, the true set was 24.

## 2026-12-06 — dotlens-n48n
- A change to find_references needs RoslynReferenceParityTests in the implementer's filtered list, next to RoslynCallerParityTests: the two pin the same inserted-call sites, and only the full suite caught the second.
- xUnit v3 `--filter-method` takes a wildcard only at the start or end; an acceptance filter like `*A*B*` matches nothing. Check that each acceptance filter selects at least one test.
- Binding many synthesized calls: one compilation copy per project, not per declaration. When batching, write a synthesized member with its real accessibility, or a later declaration in the same batch cannot bind to it.

## 2026-12-07 — dotlens-8g07
- Before dispatch, check every acceptance filter for a mid-pattern wildcard (xUnit v3 matches `*` only at the ends); rewording it in the item first saved a round.
- A rule keyed on a framework type by name or metadata name also matches a source polyfill; decide by what the compiler requires (members, ref kinds), and test a polyfill both ways.
- Semantic checks repeated per reference site should use the document's cached semantic model; a fresh compilation model per site made warm find_callers 3–4x slower.

## 2026-12-07 — group dotlens-nu10 + j5vb + z8tp
- `git stash push -- <path>` still records the whole index; popping it after the soft-reset round trip conflicted on every staged file. To set the trail aside during a review, copy it out of the tree instead of stashing it.
- A refusal ordered before the metadata-result check also fires for metadata symbols of the same shape (an indexer from metadata), so the two tools disagreed. When adding a shape check ahead of a "from metadata" branch, ask for a metadata instance of the same shape as a test case.
- Three exploration agents for three small items in one function overlapped heavily; one explorer over the shared function would have done.

## 2026-12-07 — dotlens-ra4w
- A rename check keyed on "the symbol the lookup returns" misses lookups whose rename renames another symbol: a constructor or destructor position renames the type. Brief rename checks with "which symbol does the rename actually rename?" and test by position on constructors.
- Limiting a check to the kinds the spec names can drop a correct refusal the broader version made (namespace renames that split a partly generated type). When narrowing after a false positive, ask the implementer for one case on each side of the new boundary.
- Asking the implementer to close the edge it reported, before the review, cost one short turn and kept the review on new ground.

## 2026-12-07 — dotlens-wtfc
- A spec that calls a change "one line" because a sibling call site already does it can hide a presentation step: the sibling (edit merging) needed only correct text, the preview needs correct spans. Ask what each call site's consumer reads before calling the change mechanical.
- An implementer's deviation that reuses a helper built for another purpose needs the reviewer pointed at it explicitly; both of this item's first findings were in that reuse.

## 2026-12-07 — group dotlens-9vb3 + 7nvn + b31b
- A refusal rule stated as "X still exists after the change" refuses too much; comparing what source reaches before and after the change kept working renames allowed and needed few exceptions. The one rule that only tested existence was the one the review faulted.
- Copy a guard's comparison only after checking the symbol's `Name`: an explicit implementation's carries its interface. An existing guard can become reachable with such a symbol when a new check widens its gate.
- An APPROVED review can still carry regressions (a working rename now refused); the project's scope rule, not the verdict, decides what is fixed in the branch.

## 2026-12-07 — group dotlens-25bs + m7q5 + k3zv
- A test failure that comes and goes is a finding: asking for the cause instead of a retry turned a flake into a product bug (any MSBuild warning broke every evaluation of that project).
- A helper process's stdout and stderr must be read apart when one of them is parsed; merge them only for error messages.
- Deciding "was this file edited?" by comparing texts after another tool saved it is fragile; the plan already knows which edits it needs. The first fix of that comparison made it looser, and the review broke it at once.
- For a change that deletes or overwrites files, ask the reviewer to say per finding whether it loses a user's file; it sorted the findings better than severity did.
