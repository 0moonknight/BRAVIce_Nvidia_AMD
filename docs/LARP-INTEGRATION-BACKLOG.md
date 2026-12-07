# Larp-family integration: performance backlog

Date: 2026-12-07. Target: Ryzen 5 3600, 32 GB RAM, GeForce RTX 5060 8 GB.

This ledger separates optimizations added by this PR, features already present in BRAVIce,
and candidates deferred for a follow-up. The three source repositories overlap heavily;
repeated strategies are consolidated rather than counted three times.

## Included in this PR
- Null descriptor memo for equivalent constant-buffer, buffer-SRV and buffer-UAV nulls.
  Texture descriptors are deliberately excluded because view dimensions and subresources vary.
  Rollback: `BRAVICE_OPT_VIEW_MIRROR=0`.
- CPU shadow for the mapped write-combined stride table; unchanged dwords are not written
  again. Rollback: `BRAVICE_OPT_VIEW_MIRROR=0`.
- Stride-table GPU address cache keyed by host-list address, list epoch and bound heap pair.
  Invalidated on heap changes and replay. Rollback: `BRAVICE_FAST_HEAP_TABLES=0`.
- Pure regression tests for the changed-word helper and the restricted null descriptor classes.

## Already present in BRAVIce: not duplicated
- AVX2 changed-dword scanning: `shadow.rs::word_runs_avx2`.
- Submission-owned uploads, short-dword scatter sends and reused upload memory: `host/send.rs`,
  `BRAVICE_SEND_OWN`.
- Hundreds of striped per-slot descriptor locks: `descriptor/host.rs::Made`.
- Lock-free descriptor membership bitsets: `descriptor/host.rs::Slots`.
- Page journal, page generations and batched no-op refresh filtering: `watch.rs`, PR #59.
- Best-fit 64 MiB texture/staging block pool: `pool.rs`.
- Windows physical-memory and commit-aware upload admission/prefetch throttling: `residency.rs`.
- Incremental descriptor sweeps, batched release and submit-time heap synchronization.
- Pooled/recycled command lists after fence completion: `list.rs`.
- Persistent PSO library, used-pipeline bookkeeping and `bravice warm`.
- Placed descriptor padding normalization: `descriptor.rs::normal_placed`.
- Device-local shadows for large buffers, GPU-side compare and selective readback: `shadow.rs`.
- Dynamic idle texture eviction based on VRAM usage: `host.rs::vram_idle_ms`.
- Batched Windows working-set queries for texture residency: PR #59, `texture.rs`.

## Deferred Larp-family techniques: next implementation queue

| Candidate | Why deferred | Required next step |
|---|---|---|
| Larp #99 copy-run planner / CopyRef | Its copy-queue planner differs from BRAVIce's submission-owned snapshot/send path; mechanical port risks overlap ordering and last-writer semantics. | Build a BRAVIce range planner and property-test overlapping, adjacent, disjoint and interleaved copies before benchmarking sparse/mixed/dense patterns. |
| Larp #248 large heap dedup outside the feed lock | The Larp heapfeed reservation/journal architecture is not present as-is; BRAVIce's pending GPU writes need different ownership rules. | Design reservations against the page journal and pending GPU writes; prove snapshots are post-announcement and compare the 39–44 MB/frame transfer workload. |
| Background upload/staging reaper | COM resource release must respect fence order, allocator ownership, OOM and device-loss paths. | Add a bounded low-priority worker only for fence-safe resources; stress 60-minute sessions, OOM and device removal. |
| Recording/frame-thread priority raising | Larp's published result used RX 7700 XT/Ryzen 7 7700X. Wrong priorities can starve the game thread. | Capture CSwitch/ReadyThread traces on the target PC, identify exact recording/relay/lander/texture workers and test behind an off switch. |
| D3D12MA 16/32/64 MiB segregated allocator | BRAVIce has a custom texture/staging pool and residency policy. Two allocator systems may worsen fragmentation. | Measure allocation-size histograms and fragmentation before considering replacement in a separate branch. |
| 93.75% VRAM target | The proposal is for 10 GB+ adapters; the RTX 5060 has 8 GB and the log left 62 MiB budget headroom. | Do not raise the target on this PC. Revisit only with per-adapter budget tests and real margin. |
| Two-second shadow eviction under pressure | BRAVIce already shortens idle texture retention to one second at high VRAM pressure; host shadows need separate accounting. | Separate host shadow bytes from GPU texture bytes and validate reloads/streaming on a long route. |
| AVX-512 Zen 5 paths | Ryzen 5 3600 has no AVX-512. | Only add a separately feature-detected path if a matching CPU is later tested. |
| RDNA3 Wave32 Relax, dual-issue VALU, native FP16, FTZ and fast-math transforms | Architecture/compiler-specific; may change lane behavior or numerical results and do not apply to NVIDIA. | Build separate AMD-only shader variants with validator and image-equivalence tests on RDNA3. |
| BMI2/PEXT BC7 and AMD descriptor workarounds | AMD-specific texture/shader compiler behavior. | Port only architecture-neutral algorithms or keep them in a separately gated AMD backend. |
| Per-worker DirectStorage handles (Larp #134) | BRAVIce scheduler has different queue/file-handle lifetimes. | Map worker ownership and profile file-open/decompression contention before changing handles. |
| Extra ReVictory DXIL rewrites/root-signature reuse | BRAVIce already has shader cleanup and a persistent PSO library; remaining transforms need individual proofs. | Diff each transform, run shader validation and compare image captures before enabling. |
| Further CPU affinity tuning | Published results were from a different CPU generation and core count. | Measure per-thread runnable time and migrations on the Ryzen 5 3600 before changing affinity. |

## A/B gameplay protocol
A 12-frame log sample is diagnostic only. Compare the same save/route/resolution/profile/driver/DLSS
and graphics settings. Disable Frame Generation on both runs, warm shader/pipeline caches on both,
and collect at least 60 seconds of gameplay per pass, preferably three passes. Record median,
p95, p99, 1% low, frames over 50 ms, submit preparation, list steps, descriptor-record time,
GPU idle behind the submitter, texture refresh, VRAM budget/used/free and Windows commit headroom.

### December 7 baseline from the user's log
| Metric | Sample A | Sample B |
|---|---:|---:|
| Frame median | 76.4 ms | 91.1 ms |
| Frame p95 | 125.8 ms | 126.1 ms |
| Submission preparation | 50.6 ms | 68.5 ms |
| List steps | 24.1 ms | 26.6 ms |
| Descriptor records | 15.51 ms | 16.82 ms |
| GPU idle while submitter worked | 21.1 ms | 12.4 ms |
| Texture refresh, all threads | 9.5 ms | 7.7 ms |

The samples contain only 12 frames each and are not a stable benchmark. The VRAM warning reported
a 6,890 MiB budget, 6,828 MiB used and 62 MiB of budget headroom. Do not raise the RTX 5060's
VRAM budget blindly.

## Decision rule
If the A/B test has no repeatable gain without visual regressions, start the next PR with
BRAVIce-specific copy-run planning and safe heap-send dedup, then measured worker scheduling
and allocator experiments. Keep AMD-only shader code off the NVIDIA path and never trade
rendering correctness for an isolated FPS result.
