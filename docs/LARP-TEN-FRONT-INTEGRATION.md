# Larp-family: ten-front integration PR

Base: `main` after PR #60 (commit `391eef9e`).
Target A/B hardware: Ryzen 5 3600, 32 GiB RAM, GeForce RTX 5060 8 GiB.

This is one umbrella PR. The repository already contained several Larp-family
optimizations before this branch; those are treated as the baseline, not falsely
reported as new changes. This PR adds measured-path improvements where the current
implementation still had avoidable work and records the safety gates for risky work.

## Ten fronts: implementation map

| # | Front | Existing implementation in base | Change in this PR / status |
|---|---|---|---|
| 1 | CPU/frame preparation | Write-watch, shadow memoization and per-submission copy ownership. | **Implemented:** coalesce exactly adjacent long dirty ranges per shadow before assigning upload offsets. Short scatter-word ranges and gaps remain untouched. Regression tests added. Batch the per-flush unchanged-copy journal lookup by default, with `BRAVICE_NEW_BATCH=0` as a rollback/A-B switch. |
| 2 | D3D12 submission | Host command-list/allocator reuse pool, batched descriptor release, submission queue and fence ordering. | **Implemented:** replace repeated linear membership scans of completed list indices during recycling with one bounded O(n) membership map. Two-queue execution remains a plan only because command-list types and resource-state constraints are not yet fully split. |
| 3 | Descriptors/heaps | PR #60: null-descriptor memo, stride shadow and heap-table cache; per-slot tracking and batched dynamic release. | **Integrated baseline:** no duplicate cache added. Validate cache hit/miss and stale-binding counters during A/B. |
| 4 | Memory/VRAM | DXGI local/non-local budget queries, texture admission, best-fit size-class pools, staging pool reclamation, host commit pressure and bounded spare retention. | **Integrated baseline:** preserve the 8 GiB adapter cap and pressure-aware reaper. Do not raise budgets or evict resources still referenced by flights. |
| 5 | Texture streaming | Asynchronous copy-queue upload-ahead, two workers, bounded in-flight bytes/batches, per-texture state and normal-upload fallback. | **Integrated baseline:** preserve ordering and state transitions. No speculative texture queue change until the black-texture/device-removal tests pass. |
| 6 | Pipelines/shaders | Persistent D3D12 pipeline library, mapped-file lifetime protection, throttled saves, warmup and shader validation paths. | **Integrated baseline:** no speculative DXIL rewrite. Keep driver/adapter identity and pipeline-cache validation. |
| 7 | Thread scheduling | Fast-core preference and helper priorities; DirectStorage workers run below normal by default. | **Implemented:** DirectStorage defaults to half the logical processors, capped at eight, and honors an explicit override (1..32). The same count sizes per-file handle fan-out, avoiding idle handles for workers that do not exist. Tests cover 1, 4, 6, 12, 32 and 128 logical processors. |
| 8 | DirectStorage | Weighted round-robin lanes, bounded staging, parallel read/decompression workers and per-worker file handles. | **Implemented:** worker count and per-file handle fan-out now share one cached policy; default concurrency leaves CPU capacity for the title's submission/translation threads. Explicit override remains available for measured storage/CPU combinations. |
| 9 | NVIDIA/AMD specialization | Adapter vendor detection and capability-gated shader paths; AMD-only wave behavior is not selected on NVIDIA. | **Integrated baseline:** preserve strict vendor/capability gates; no RDNA-specific optimization is enabled on RTX. |
| 10 | Stability/diagnostics | Runtime DRED settings, auto-breadcrumbs/page-fault data, D3D12 debug/GBV switches, TDR reporting and device-removal diagnostics. | **Integrated baseline:** DRED is configured before device creation when `BRAVICE_D3D12_DRED` is enabled. Keep risky queue/state changes gated until debug-layer and long-run validation are clean. |

## Changes actually made in this PR

1. `crates/bravice-gpu/src/host/send.rs`: adjacent long dirty ranges are coalesced
   without sorting, crossing gaps, merging short scatter-word runs, or crossing
   shadow boundaries. Three regression tests cover adjacency, gaps/short runs and
   empty/reversed ranges.
2. `crates/bravice-gpu/src/list.rs`: completed-list membership is built once in a
   bounded boolean map, replacing repeated `ran.contains(index)` scans during
   recycling. Tests cover duplicates and out-of-range indices.
3. `crates/bravice-hle/src/modules/dstorage.rs`: default worker count is half the
   logical processor count, clamped to 1..8; explicit `BRAVICE_DSTORAGE_WORKERS`
   is clamped to 1..32. File handle fan-out uses the exact same cached worker count.
   A regression test covers small and large CPU counts.
4. `crates/bravice-gpu/src/shadow.rs`: enable the existing batch path for
   `nothing_new_all_how` by default, so a flush reads the shared write journal once
   for its batch rather than once per copy. `BRAVICE_NEW_BATCH=0` restores the old
   per-copy path for regression isolation and A/B comparison.

## Deliberately not enabled

- A real second compute queue: the current host lists are direct lists and contain
  operations/resource states that a compute list cannot legally record. The
  existing `BRAVICE_ASYNC_QUEUE=plan` telemetry is retained until recording is split
  safely and D3D12 validation proves queue/fence/barrier correctness.
- Forced CPU affinity or priority changes for title threads.
- A blanket increase to VRAM budgets or unbounded staging retention.
- Vendor-specific shader transformations without verified adapter capabilities.
- Aggressive pipeline warmup/DXIL rewrites without image-equivalence and driver tests.

## Validation and benchmark protocol

- [ ] Windows CI, Clippy and unit tests pass on the final head commit.
- [ ] D3D12 debug layer/GBV reports no invalid command-list closes or resource-state errors.
- [ ] DRED breadcrumbs are captured on device removal.
- [ ] Same save/route/resolution/profile/driver/cache state for A/B; Frame Generation off.
- [ ] At least three 60-second passes after pipeline-cache warmup.
- [ ] Record median, p95, p99, 1% low, >50 ms frames, list preparation, descriptor time,
      GPU idle while submitter works, texture refresh, DXGI budget/usage and commit headroom.
- [ ] 60-minute route without black textures, stale descriptors or device removal.

A short diagnostic sample locates hotspots but does not prove a stable FPS gain. No
percentage improvement is claimed before an A/B run on the target machine.
