# Gamma integration (GPU)

## Build

```powershell
scripts\build_nbody_ptx.ps1
cd src\VL.NBody.CUDA
dotnet build -c Release
```

## Register library

Document dependency → folder `src\VL.NBody.CUDA` (or local nupkg).

## Nodes (`NBody.CUDA`)

| Pin | Type | Notes |
|-----|------|-------|
| `IsGpuReady` | bool | needs PTX + CUDA driver |
| `SetRingTest` | int bodyCount (default 512) | GPU sanity layout |
| `SetBodies` | Spread pos/vel/mass | from CSV parser in patch |
| `Step` | deltaTime, **gravity**, **timeScale** | real-time sliders |
| `ApplyImpulses` | Spread Vector3, **impulseStrength** | on dataset change |
| `GetPositions` | Spread Vector3 | debug; later Fuse buffer |

## Suggested patch

1. `OnOpen` → `SetRingTest` (512) or `SetBodies` from CSV  
2. Each frame: `Step(1/60, gravity, timeScale)`  
3. On data bang: `ApplyImpulses`  
4. **Fuse:** `GetPositions` → upload to `StructuredBuffer` → `BufferToRenderEntity`  
   (next: direct GPU buffer, skip readback)

## Fuse

- `Fuse.Compute.Attribute.Buffer.BufferToRenderEntity`  
- `Fuse.Particles` for size/color attributes  
- Help: `VL.Fuse` → Particles / Indirect Renderer

## Dependencies

`VL.CoreLib`, `VL.Stride`, `VL.Fuse`, `VL.NBody.CUDA`, `VL.Nvidia.CUDA` (future buffer interop)
