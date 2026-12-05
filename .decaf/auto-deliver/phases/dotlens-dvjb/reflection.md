# dotlens-dvjb — analyze_method on a delegate's constructor counts type references as callers

## Acceptance results

- [run] `--filter-class '*.AnalyzeMethodToolTests'` — passed, 14/14. The run includes AnalyzeMethod_DelegateConstructor_ListsTheCreationsThatNameTheTypeLikeAClassConstructor (CreatedCallback: callerCount 3, callers exactly 22:25, 24:24, 26:24; CreatedThing: exactly 34:23, 35:28).
- [run] `--filter-class '*.WrongSymbolKindTests'` — passed, 20/20, including AnalyzeMethod_DelegateInvoke_ReportsWrongSymbolKind with the exact spec message.
- [run] `just check` — passed on 7b29399: format check clean, full suite 3556 total, 0 failed, 2 skipped. The only removed test lines are the two test classes' constructor signatures (they now also take ReferenceSearchFixtureWorkspace); no existing expectation changed.

## Execution

- One series nib, tdd. The implementer moved find_callers' type rule into one shared helper, `ReferenceSearch.CountsAsCallAsync`, which both `FindCallersAsync` and `AnalyzeMethodTool.GetCallersAsync` call. analyze_method filters before the count and before the `maxIncomingCalls` cut, so Summary verbosity reports the filtered count.
- The implementer ran a before/after differential over 6060 callable methods in all 10 fixture solutions. 51 entries changed, all delegate members (constructors, BeginInvoke, EndInvoke), and each only lost type sites. No other kind of target had a type-definition reference.
- The spec's rule also drops type sites from a delegate's BeginInvoke and EndInvoke (they are ordinary methods that analyze_method accepts). That follows the spec's rule as written and matches find_callers. The new AnalyzeMethod_DelegateAsyncInvoke_ListsNoCodeThatNamesTheType test covers it.
- Review (`bugs`, one round): APPROVED, no findings. The reviewer disabled the filter and confirmed 4 new tests fail with callerCount 7. The conductor fixed two comment wording nits (the helper's remarks now name BeginInvoke and EndInvoke; the theory summary names the class-constructor case). Commit 7b29399.

## Follow-ups filed

None.
