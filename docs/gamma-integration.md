# Gamma integration (GPU)

**Gamma:** 7.3 validated (also 7.2). **Install:** file reference to `lib\VL.NBody.CUDA.dll` — not public NuGet yet.  
**Setup for students:** [`setup.md`](setup.md) · **Credits:** [`CREDITS.md`](../CREDITS.md)

## Build

```powershell
.\scripts\build_deploy.ps1
```

Deploys `lib\VL.NBody.CUDA.dll` and `lib\bh_cub_sort.dll` (CUB Morton sort for Barnes–Hut). Quit Gamma before building (DLL lock).

Lower-level (same outcome):

```powershell
scripts\build_nbody_ptx.ps1
dotnet build src\VL.NBody.CUDA\VL.NBody.CUDA.csproj -c Release
```

**Benchmark (headless):**

```powershell
scripts\benchmark_bh.ps1 50000 100000
```

## Register library

Dependencies → **Files** → `lib\VL.NBody.CUDA.dll` (do **not** use an untested VL NuGet package).

## Dependencies

| Package | Notes |
|---------|-------|
| `VL.Stride` | GraphicsDevice + scene |
| `VL.Fuse` | GPU particle rendering |
| `VL.NBody.CUDA.dll` | file reference (+ `bh_cub_sort.dll` beside it) |

## Nodes (`NBody`)

Prefer the dedicated process nodes (Jul 2026):

| Node | Notes |
|------|-------|
| `NBodyGridFieldSimulation` | Fastest for large N — **start here** |
| `NBodyAllPairsSimulation` | Direct O(N²) |
| `NBodyBarnesHutSimulation` | LBVH tree |
| `NBodyCsvBufferLoader` | CSV → GPU buffers + Count |
| `MassToDiameter` | Masses Buffer → Diameters Buffer (`Scale` = one overall float) |
| `ClosestToViewCenter` | Top-N nearest in-view → Ids + 2D view positions (0..1) |
| `SphereSpread` / `TorusSpread` | Simple ICs |
| `NBodySimulation` | Legacy alias → all-pairs |

### Shared pins

| Pin | Type | Notes |
|-----|------|-------|
| `Graphics Device` | Stride GraphicsDevice | **required** |
| `Positions Buffer` | Stride Buffer (Vector3) | **one consumer** — Fuse `BufferIn` only |
| `Load Bodies` | bang | After spreads or CSV buffers ready |
| `Add Positions` / `Add Masses` | spreads | Bodies to inject while running |
| `Add Objects` | bang | Append those bodies; **does not** reset live positions |
| `Load Body Count` | int | From `NBodyCsvBufferLoader.Count` when using buffers |
| `Debug Readback` | bool | optional CPU spread (default off) |
| `Is Gpu Ready` | bool | |
| `Device Info` | string | GPU name + mode |
| `Init Error` | string | empty = OK |

Optional **stabilization** pins (identity = Newtonian): Expansion Model, Expansion H0, Velocity Damping, Center Pull, Max Speed, Virial Scale On Load. Presets: `data/presets/`.

## Preferred patches

| Patch | Use |
|-------|-----|
| `gamma/tests/GPU_NBodyGridFiled_StrideFuseTest.vl` | GridField + Fuse |
| `gamma/tests/GPU_NBodyGridFiled_LoadCSV.vl` | GridField + Forbes CSV |
| `gamma/tests/GPU_NBodyDirectPair_StrideFuseTest.vl` | All-pairs + Fuse |
| `gamma/tests/GPU_NBodybarneshut_StrideFuseTest.vl` | Barnes–Hut + Fuse |

Demo CSV: `data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv`.

## Wiring

```
[GraphicsDevice] ──► [NBody*Simulation / Graphics Device]
[NBody*Simulation / Positions Buffer] ──► [Fuse BufferIn]   (single link only)
```

CSV path:

```
[NBodyCsvBufferLoader buffers + Count]
        ──► Body * Buffer pins + Load Body Count
        ──► bang Load Bodies on sim
```

Compute stage: `DispatchThreadId` + `Mod` + `GetItem` → `Set Position` → `Sprite` → `BufferToRenderEntity`.

| Check | OK |
|-------|-----|
| `Init Error` | empty |
| `Is Gpu Ready` | true |
| `Body Count` | > 0 |
| `Time Scale` | > 0 |
| Fuse `Mod` / element count | matches body count (> 0) |

Keep **`Debug Readback` false** in production.

## Patch pitfalls (learned)

| Mistake | Result |
|---------|--------|
| **Two links into `Positions Buffer`** | Invalid / fragile wiring (e.g. Fuse + `ReadBackVec3`) |
| **`Body Count` → `ReadBackVec3` element count** | `IndexOutOfRangeException` at startup (count is 0 before bodies load) |
| Fuse `Mod` divisor = 0 | Divide-by-zero in patch |
| `Time Scale` = 0 | Physics skipped |

For GPU buffer inspection, either use **`Debug Readback`** on the node or connect `ReadBackVec3` only after sim runs with a **fixed** element count — not live `Body Count` on frame 0.

## GPU data path

1. Physics: CUDA `float4` — GridField / all-pairs / Barnes–Hut per node
2. Render: `pack_positions` → CommandList `SetData` → `Positions Buffer`
3. Fuse reads buffer on GPU

Stride 12-byte stride is correct for Vector3.

## Performance (reference)

See [`PERFORMANCE-OUTCOMES.md`](PERFORMANCE-OUTCOMES.md). O(N²) baseline on RTX 4080: ~60 fps @ 50k, ~30 fps @ 100k. GridField is fastest at large N; Barnes–Hut is currently slowest in Gamma patches.

## Troubleshooting

| Error | Fix |
|-------|-----|
| `Graphics Device not connected` | Wire Stride `GraphicsDevice` |
| `Positions Buffer` null | Graphics device not wired or no bodies loaded |
| Fuse `Mod` divide by zero | Wire divisor to body count (> 0) |
| Simulation frozen | `Time Scale` > 0 |
| `ReadBackVec3` index error | Do not wire `Body Count` to element count at startup |
| Purple nodes | Re-check file reference to `lib\VL.NBody.CUDA.dll` |

Wire **`Init Error`** to a string IOBox to see runtime failures.

## Physics validation

**Headless (recommended before Gamma after kernel changes):**

```powershell
.\scripts\validate_physics.ps1 4096 8192
```

**In patch:** `Debug Readback` / `Position Average` — if the average drifts toward a corner under Barnes–Hut, physics is still wrong. Agents must not edit the patch unless asked.
