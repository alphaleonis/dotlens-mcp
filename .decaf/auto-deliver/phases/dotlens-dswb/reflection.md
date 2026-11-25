# dotlens-dswb (with dotlens-jmmq) — through for usings and delegate Invoke

## Open questions

### Which member a using on a class or struct counts as calling
- **Kind:** confirm
- **From:** dotlens-dswb; `ImplicitCalls.GetUsingDisposeCalls`, `OutgoingCalls.AddDisposeCalls`, find_callers / find_references using sites
- **What happened:** The compiler binds every `using` (except a ref struct's pattern Dispose) to `IDisposable.Dispose`. Roslyn's searches report a `using (res)` on a class under the class's own Dispose, and an interface-typed `using (IDisposable d = …)` under the class as well, with no `through`. The run gives all three tools one rule: a using binds to the static resource type's implementation of IDisposable.Dispose when that type is a class or struct (so `using (res)` is a direct call of `Res.Dispose`, and a type with an explicit `IDisposable.Dispose` is found), and to IDisposable.Dispose when the type is an interface or type parameter (listed with `through IDisposable.Dispose`).
- **Options:**
  - A. The static-type rule above — matches Roslyn and Visual Studio for class receivers, gives interface receivers their `through`, and keeps a concrete using out of every other Dispose's callers.
  - B. The compiler's binding for every using (IDisposable.Dispose) — literal to plan decision 2.1, but `using (res)` on a concrete class would then be listed under every Dispose implementation in the solution, through IDisposable.Dispose.
- **Recommendation:** A. Not checked: foreach's Dispose follows the same question; the implementer is briefed to apply the same rule to it.
