# Agent handoff — GPU N-body / Gamma integration

**Last updated:** 2026-07-23  
**Branch:** `feature/nuget-package` (NuGet packaging WIP; day-to-day use is still file reference)  
**Gamma:** **7.3** validated (also 7.2)  
**User GPU:** RTX 4080 Laptop, CUDA 13.3, driver 610.62  
**Credits:** [`CREDITS.md`](../CREDITS.md)

---

## Current state (Jul 2026)

| Item | State |
|------|--------|
| Library via **file reference** `lib\VL.NBody.CUDA.dll` | **Done** |
| Three physics nodes + Fuse test patches | **Done** — `gamma/tests/` |
| Design patches | **Done** — `gamma/design/` |
| CSV → GPU buffers (`NBodyCsvBufferLoader`) | **Done** |
| Tracked Forbes demo CSV | **Done** — `data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv` |
| Stabilization pins (identity defaults) | **Done** — see `data/presets/` |
| Headless `validate_physics.ps1` | **Done** (optional regression) |
| **Public NuGet** (`VL.NBody.CUDA` on nuget.org / VL Nugets) | **Open** — not acceptance-tested |

**Preferred student / demo patches:**

| Patch | Node |
|-------|------|
| `gamma/tests/GPU_NBodyGridFiled_StrideFuseTest.vl` | `NBodyGridFieldSimulation` |
| `gamma/tests/GPU_NBodyGridFiled_LoadCSV.vl` | GridField + CSV loader |
| `gamma/tests/GPU_NBodyDirectPair_StrideFuseTest.vl` | `NBodyAllPairsSimulation` |
| `gamma/tests/GPU_NBodybarneshut_StrideFuseTest.vl` | `NBodyBarnesHutSimulation` |

Legacy combined patch: `GPU_StrideFuseTest.vl`.

### Build (quit Gamma first)

```powershell
.\scripts\build_deploy.ps1
```

Deploys `lib\VL.NBody.CUDA.dll` + `lib\bh_cub_sort.dll`. Do **not** recommend NuGet install until packaging is acceptance-tested ([`NUGET-PACKAGE.md`](NUGET-PACKAGE.md)).

Optional:

```powershell
.\scripts\validate_physics.ps1
```

---

## Nodes (current API)

| Node | Role |
|------|------|
| `NBodyGridFieldSimulation` | Fastest for large clouds — **default recommend** |
| `NBodyAllPairsSimulation` | Direct O(N²) |
| `NBodyBarnesHutSimulation` | LBVH Barnes–Hut (validated on grid; slower in Gamma at current patch sizes) |
| `NBodySimulation` | Legacy alias → all-pairs |
| `NBodyCsvBufferLoader` | CSV → position/velocity/mass/color **buffers** + Count |
| `NBodyCsvLoader` | Legacy CSV → spreads |
| `SphereSpread` / `TorusSpread` | Simple ICs |

Shared pins: `Graphics Device`, `Load Bodies`, `Gravity`, `Time Scale`, `Softening`, `Positions Buffer`, `Is Gpu Ready`, `Init Error`, `Debug Readback`.

Buffer load: wire loader buffers + **`Load Body Count`** → bang **`Load Bodies`**.

Stabilization (identity = off): Expansion Model, Expansion H0, Velocity Damping, Center Pull, Max Speed, Virial Scale On Load. Research: [`research-student-collapse-avoidance.md`](research-student-collapse-avoidance.md).

---

## Architecture

```
Spreads or NBodyCsvBufferLoader
        │  bang Load Bodies
        ▼
 CUDA physics (GridField / AllPairs / BarnesHut)
        │
        pack_positions → Positions Buffer (Vector3)
        │
        Fuse BufferIn  (single link — no ReadBack fan-out)
```

| Component | File | Role |
|-----------|------|------|
| Process nodes | `NBodySimulation.cs` (+ GridField / BarnesHut classes) | Pins, orchestration |
| CUDA solver | `CudaNBodySolver.cs` | Context, stepping, sync |
| Render buffer | `StrideRenderBuffer.cs` | Stride Vector3 + upload |
| Upload fallback | `StrideBufferUpload.cs` | SharpDX if `SetData` fails |
| Kernels | `kernels/*.cu` | Forces, update, pack, BH, grid |

**Not in use:** CUDA–D3D11 zero-copy as primary path — map/register failures on CUDA 13; CommandList `SetData` fallback is the working path.

---

## Patch rules (still hold)

1. **One link** from `Positions Buffer` → Fuse `BufferIn` only.
2. Do **not** wire `Body Count` → `ReadBackVec3` element count (startup `IndexOutOfRangeException`).
3. Use **`Debug Readback`** on the node for CPU inspection; if using `ReadBackVec3`, only with a **fixed** count after bodies are loaded.
4. Fuse `Mod` divisor must match body count (> 0).
5. Quit Gamma before `build_deploy`.
6. Do **not** edit `gamma/**/*.vl` unless the user asks.
7. CUDA 13: do **not** re-add `cuD3D11SetDirect3DDevice`.

---

## Performance (see also PERFORMANCE-OUTCOMES)

| Mode | Typical patch N | Relative speed |
|------|-----------------|----------------|
| GridField | ~287k | Fastest |
| All-pairs | ~91k | Middle; ~60 fps @ 50k / ~30 fps @ 100k (O(N²) baseline) |
| Barnes–Hut | ~47k in patch | Slowest in Gamma today — do not prioritize BH perf until Grid/direct settled |

---

## Demo CSV

[`data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv`](../data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv) — wired by `GPU_NBodyGridFiled_LoadCSV.vl`. Schema: [`dataset-schema.md`](dataset-schema.md).

---

## Open work

1. **Public NuGet** — pack/publish + Gamma install acceptance test ([`NUGET-PACKAGE.md`](NUGET-PACKAGE.md)).
2. Zero-copy interop (low priority — upload path works).
3. BH / Grid FPS tuning after product priorities settle.

---

## Docs map

| File | Audience |
|------|----------|
| [`../README.md`](../README.md) | Students + status |
| [`setup.md`](setup.md) | Hardware, packages, which patch/CSV |
| [`gamma-integration.md`](gamma-integration.md) | Wiring + pitfalls |
| [`PERFORMANCE-OUTCOMES.md`](PERFORMANCE-OUTCOMES.md) | Node/patch benchmarks |
| [`agent-interaction-guide.md`](agent-interaction-guide.md) | Agent rules |
| [`session-review-2026-06.md`](session-review-2026-06.md) | Jun history + Jul 2026 update |
| [`CREDITS.md`](../CREDITS.md) | Seminar / student attribution |
| [`error-reports/`](error-reports/) | Failure log |
