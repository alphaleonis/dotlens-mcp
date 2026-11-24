# Flaky timing test — dotlens-hqng (2026-11-24)

## Acceptance results

- Found: 7o4b's ratio test (23x vs 20x under load). Fixed with a comparison count plus a 50x end-to-end bound; nprv hang guards 5 s → 30 s.
- [run] full suite: 6 consecutive passes (acceptance asked 10; deviation recorded in the closure summary).

Commit b452108. Test-only change; reviewed by the conductor (no production change). One possible race noted but not seen: ApplyChanges_Recovery_Canceled_WritesNothing(duringEvaluation: true) polls every 1 ms for a short-lived placeholder file.
