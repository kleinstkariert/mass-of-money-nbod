# Gamma integration (GPU)

## Build

```powershell
scripts\build_nbody_ptx.ps1
dotnet build src\VL.NBody.CUDA\VL.NBody.CUDA.csproj -c Release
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
| `Positions Buffer` | Stride Buffer (Vector3) | wire to Fuse `BufferIn` |
| `Load Bodies` | bang | + position / velocity / mass spreads |
| `Debug Readback` | bool | optional CPU spread (default off) |
| `Positions` | Spread Vector3 | only when `Debug Readback` true |
| `Is Gpu Ready` | bool | |
| `Device Info` | string | CUDA GPU name |
| `Init Error` | string | empty = OK |

Ring setup pins were removed — load bodies explicitly via spreads.

## Wiring

```
[GraphicsDevice] ──► [NBodySimulation / Graphics Device]
[NBodySimulation / Positions Buffer] ──► [Fuse BufferIn]
```

Compute stage: `DispatchThreadId` + `Mod` + `GetItem` → `Set Position` → `Sprite` → `BufferToRenderEntity`.

| Check | OK |
|-------|-----|
| `Init Error` | empty |
| `Is Gpu Ready` | true |
| `Body Count` | > 0 |
| `Time Scale` | > 0 |
| Fuse element count | matches `Body Count` |

Keep **`Debug Readback` false** in production.

## GPU data path

1. Physics: CUDA `float4` (xyz + mass in `.w`), tiled **O(N²)** forces
2. Render sync: `pack_positions` kernel → staging buffer → **CPU upload** to Stride buffer
3. Fuse reads `Positions Buffer` on GPU

Stride 12-byte stride is correct for Vector3. Use **`ReadBackVec3`**, not `ReadBackVec4`.

> **Planned:** eliminate the CPU readback/upload step (GPU-only path into D3D11 buffer).

## Troubleshooting

| Error | Fix |
|-------|-----|
| `Graphics Device not connected` | Wire Stride `GraphicsDevice` |
| `Positions Buffer` null | Graphics device not wired or no bodies loaded |
| Fuse `Mod` divide by zero | Wire divisor to `Body Count` (> 0) |
| Simulation frozen | `Time Scale` > 0 |
| Poor performance at 100k | Expected — O(N²) physics; Barnes–Hut not implemented yet |
| `invalid device ordinal` | Rebuild, wire graphics device, restart Gamma |

Wire **`Init Error`** to a string IOBox to see runtime failures.
