# Shared-file renames — dotlens-9v5l, dotlens-q09p (2026-11-24)

## Acceptance results

- [run] 9v5l and q09p as in the closure summaries; full suite 3183/3183.

Commit f98c29f. Reviews: bugs (1 High — merge wrote base.MNN() silently) → fixed (token widening, touching = conflict); bugs re-review (1 High — merge applied an edit a copy deliberately skipped; 1 Low) → fixed (per-copy edits, disabled-text acceptance); bugs roster=3 at the cap: APPROVED, 1 Medium (false refusal at column 0 of an #if branch, fails safe) → filed dotlens-c80p.

## Notes

- On-disk behavior was established with temporary multi-targeted projects in the scratchpad; the suite has no permanent on-disk multi-target rename test (needs restore and two builds).
