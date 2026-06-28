# Gamma integration (GPU)

## Build

```powershell
scripts\build_nbody_ptx.ps1
dotnet build src\VL.NBody.CUDA\VL.NBody.CUDA.csproj -c Release
```

`build_nbody_ptx.ps1` also builds `lib/bh_cub_sort.dll` (CUB Morton sort).

**Deploy both DLLs** next to your Gamma package copy of `VL.NBody.CUDA.dll`:
- `VL.NBody.CUDA.dll`
- `bh_cub_sort.dll` (required for Barnes–Hut at 40k+; without it you get slow bitonic sort or BH fallback)

After rebuild, quit Gamma and copy from `lib\`.

**Benchmark (headless):**

```powershell
scripts\benchmark_bh.ps1 50000 100000
```

Quit Gamma before building (DLL lock).

## Register library

Dependencies → Files → `lib\VL.NBody.CUDA.dll` (do **not** use the VL NuGet package).

## Dependencies

| Package | Notes |
|---------|-------|
| `VL.Stride` | GraphicsDevice + scene |
| `VL.Fuse` | GPU particle rendering |
| `VL.NBody.CUDA.dll` | file reference |

## Nodes (`NBody`)

| Pin | Type | Notes |
|-----|------|-------|
| `Graphics Device` | Stride GraphicsDevice | **required** |
| `Positions Buffer` | Stride Buffer (Vector3) | **one consumer** — wire to Fuse `BufferIn` only |
| `Load Bodies` | bang | + position / velocity / mass spreads |
| `Debug Readback` | bool | optional CPU spread (default off) — use instead of `ReadBackVec3` on the buffer |
| `Positions` | Spread Vector3 | only when `Debug Readback` true |
| `Is Gpu Ready` | bool | |
| `Use Barnes Hut` | bool | default **false** — all-pairs O(N²). Set true for Barnes–Hut tree forces |
| `Device Info` | string | GPU name + `\| all-pairs` or `\| barnes-hut` |
| `Init Error` | string | empty = OK |

## Wiring

```
[GraphicsDevice] ──► [NBodySimulation / Graphics Device]
[NBodySimulation / Positions Buffer] ──► [Fuse BufferIn]   (single link only)
```

Compute stage: `DispatchThreadId` + `Mod` + `GetItem` → `Set Position` → `Sprite` → `BufferToRenderEntity`.

| Check | OK |
|-------|-----|
| `Init Error` | empty |
| `Is Gpu Ready` | true |
| `Body Count` | > 0 |
| `Time Scale` | > 0 |
| Fuse `Mod` / element count | matches `Body Count` (> 0) |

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

1. Physics: CUDA `float4` — **all-pairs** by default; **Barnes–Hut** when `Use Barnes Hut` = true
2. Render: `pack_positions` → CommandList `SetData` → `Positions Buffer`
3. Fuse reads buffer on GPU

Stride 12-byte stride is correct for Vector3.

## Performance (reference)

RTX 4080 Laptop, O(N²) kernel: ~60 fps @ 50k, ~30 fps @ 100k when `Use Barnes Hut` is false.

Barnes–Hut is opt-in and still slower than all-pairs at ≤100k on this GPU until traversal is optimized (see `docs/barnes-hut.md`).

## Troubleshooting

| Error | Fix |
|-------|-----|
| `Graphics Device not connected` | Wire Stride `GraphicsDevice` |
| `Positions Buffer` null | Graphics device not wired or no bodies loaded |
| Fuse `Mod` divide by zero | Wire divisor to `Body Count` (> 0) |
| Simulation frozen | `Time Scale` > 0 |
| `ReadBackVec3` index error | Do not wire `Body Count` to element count at startup |

Wire **`Init Error`** to a string IOBox to see runtime failures.

## Physics validation

**Headless (recommended before Gamma):**

```powershell
scripts\validate_physics.ps1 4096 8192
```

**In patch (`GPU_StrideFuseTest.vl`):** `Debug Readback` → `Average` → IOBox. On open / count change the sim bangs. If the average position drifts toward a corner while `Device Info` shows `barnes-hut`, BH is still wrong. Agents must not edit the patch unless asked — cannot read IOBox values from disk.
