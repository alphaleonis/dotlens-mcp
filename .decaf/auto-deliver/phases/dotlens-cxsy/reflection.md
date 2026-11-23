# Framework interfaces across target frameworks — dotlens-cxsy (2026-11-24)

## Acceptance results

- [run] using / await using / foreach / interface calls cross target frameworks in both directions; find_unused_code counts them used.
- [run] full suite: one run 3089/3090 (unidentified failure), then 3090/3090 twice. Filed dotlens-hqng.

Commit f4e323d. Review: bugs APPROVED, 1 Medium (doc-ID merge of distinct runtime types) + 1 Low (cost) → fixed; fix-verifier ADDRESSED, 2 Low awareness items: protected nested platform types are never merged; the copy-search gate looks only at System.Object's assembly, so a single-framework solution with a polyfill package (e.g. Microsoft.Bcl.AsyncInterfaces on a netstandard2.0-only project) skips the copy search.
