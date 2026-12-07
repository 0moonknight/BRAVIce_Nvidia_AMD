# Larp-family: ten-front integration PR

Base: `main` after PR #60 (commit `391eef9e`).
Target hardware for the first A/B pass: Ryzen 5 3600, 32 GiB RAM, GeForce RTX 5060 8 GiB.

This PR is the integration vehicle for the ten requested fronts. It must remain a draft
until every runtime change has its tests and the Windows CI matrix is green. A heading
in this document is not a claim that the optimization is already implemented.

## Scope and implementation status

| # | Front | Current PR status | Acceptance gate |
|---|---|---|---|
| 1 | CPU/frame preparation | Phase 1: adjacent long dirty upload ranges are coalesced without sorting, bridging gaps or changing short scatter-word ranges. | Unit tests for coverage, gaps, short runs and empty/reversed ranges; compare dirty-run and copy-command counts in gameplay. |
| 2 | D3D12 submission | Not yet implemented. Existing direct/compute queue planner remains analysis-only; command-list type and resource-state restrictions must be respected. | D3D12 debug layer clean; no invalid Close/Execute; GPU timeline shows less CPU-side submission idle. |
| 3 | Descriptor/heaps | PR #60's null-descriptor memo, stride shadow and heap-table cache are the baseline; no second cache is added here until profiling proves another hot path. | No descriptor exhaustion, stale heap/table bindings or duplicate release under stress. |
| 4 | Memory/VRAM | Existing residency admission remains authoritative; no blanket budget increase or allocator replacement. | Per-adapter budget/usage telemetry, bounded staging retention and no OOM regression on 8 GiB adapters. |
| 5 | Texture streaming | Existing upload-ahead path remains gated by `BRAVICE_UPLOAD_AHEAD`; no queue-order or texture-state changes in phase 1. | No black/missing textures, stale descriptors, upload waits or resource-state validation errors. |
| 6 | Pipelines/shaders | Existing persistent PSO library and warmup remain baseline. No speculative DXIL rewrite is enabled by this PR's first phase. | PSO cache identity/driver validation, shader validation and image-equivalence captures. |
| 7 | Thread scheduling | Existing affinity/priority controls remain opt-in; no forced affinity or priority changes. | ETW CSwitch/ReadyThread evidence on target CPU and no starvation of title workers. |
| 8 | DirectStorage | Existing worker pool remains unchanged in phase 1. Per-worker handles require explicit ownership and I/O profiling first. | Queue-order completion semantics, file lifetime tests and parallel decompression benchmark. |
| 9 | NVIDIA/AMD specialization | Existing backend split is preserved; RDNA-specific shader/compiler transformations must never run on NVIDIA. | Adapter/driver feature detection plus per-vendor shader and image tests. |
| 10 | Stability/diagnostics | Existing diagnostics remain available; DRED/breadcrumb and invalid-command investigation is a required gate before enabling more aggressive submission changes. | D3D12 debug layer, DRED breadcrumbs, device-removal dump and 60-minute route test. |

## Phase 1 implementation

`host/send.rs` now coalesces only exactly adjacent non-short dirty ranges for the same
shadow before assigning upload-buffer offsets. It does not sort ranges, cross gaps,
merge short aligned ranges used by the scatter-word dispatch, or combine ranges from
different shadows. This is intentionally conservative: it can reduce CopyBufferRegion
calls when the dirty scanner emits adjacent long runs, while preserving the bytes sent.

The helper has regression tests for adjacent ranges, gaps, short scatter ranges and
empty/reversed ranges. No FPS gain is claimed until measured on the same route and
settings before and after this branch.

## Required next implementation passes

1. Finish the copy planner with property tests for overlap, adjacency, interleaved
   writers, last-writer ordering and sparse/mixed/dense patterns.
2. Add submission/list preparation improvements only after validating list ownership,
   queue type, barriers and fence dependencies.
3. Profile descriptor and heap contention; extend PR #60's caches only where counters
   show remaining duplicate work.
4. Add a fence-safe bounded staging reaper and adapter-aware memory admission.
5. Improve texture prefetch and work distribution with explicit upload-state tracking.
6. Validate selective PSO warmup and shader variants independently.
7. Use measured scheduler traces before changing worker priorities or affinity.
8. Profile DirectStorage file opens, decompression and worker contention before changing
   handle ownership.
9. Keep vendor-specific paths isolated behind reliable adapter capability checks.
10. Add DRED/breadcrumb diagnostics and long-run stress coverage before enabling risky
    paths by default.

## Benchmark protocol

Use the same save, route, resolution, graphics profile, driver, upscaler and shader-cache
state. Disable Frame Generation in both runs. Warm the pipeline cache in both runs and
capture at least 60 seconds per pass, preferably three passes. Record median, p95, p99,
1% low, frames above 50 ms, submission preparation, list-step time, descriptor time,
GPU idle while the submitter works, texture refresh time, VRAM budget/used/free and
system commit headroom.

A 12-frame diagnostic sample is useful for finding hotspots, not for claiming a stable
FPS improvement. Reject any change that introduces invalid command-list closes,
resource-state errors, black textures, stale descriptors or device removal.
