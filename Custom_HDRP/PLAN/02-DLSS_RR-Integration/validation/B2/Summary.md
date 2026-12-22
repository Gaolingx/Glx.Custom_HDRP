# Barrier B2 — DLSS-RR

**NOT PASSED — W2a in progress.** Starting point: [B1 PASS](../B1/Summary.md), `d8291e5`. [DESIGN](../../docs/DESIGN.md) is authoritative. B3/B4 not started.

- [W2a run evidence](RunSummary.md): N2 offline only; R2b capability subset, R4a/R6a policies and C3 fake tested. No production backend. G2/G3b/G4–G6 diagnostic taps are not complete producers. V3 measured branch hooks and V4a per-guide masks remain missing. The initial successful Classic readback had all-miss distance and cannot certify coverage.
- Environment: see [B0](../B0/Environment.md) and [N0](../B1/N0/Report.md). No authorization for production App ID or redistribution. The approved local no-evaluate diagnostic is not authorization for a first RR evaluation. No change to N0 inputs or rerun.
- N3 synthetic command-stream smoke: NOT RUN. Without explicit evaluation authorization and the required smoke evidence, no sign-off for N3, N4/N5 or C3 real. No production configuration, no `slEvaluateFeature(kFeatureDLSS_RR)`.
- V4a/V4b and G8 production-guide gate: OPEN. No complete same-frame production capture or proof of full coverage. No C5, R5b or B2 full MVP evaluate. D9 preset and D10 runtime brightness remain open. No developer overlay, moving-object comparison or RR quality/performance claims.
- [B6 screen-space audit](WP-B/B6-Audit.md) and [B7a sampling audit](WP-B/B7-Sampling.md): raster SSR disabled for RR, SSGI full-resolution bypass still has prior-frame irradiance input. Periodic noise and area-light filter remain unverified. Do not infer production eligibility from source tests.
- Raw evidence root `E:\DLSSRR-Evidence\B2-W2a-01`; XML and per-run results are distinct from this decision. B2 evaluate XML: N/A, unauthorized and prerequisite gates open.
