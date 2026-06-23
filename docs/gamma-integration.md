# Gamma integration (GPU)

## Build

```powershell
scripts\build_nbody_ptx.ps1
cd src\VL.NBody.CUDA
dotnet build -c Release
```

## Register library

Dependencies → Files → `lib\VL.NBody.CUDA.dll` (do **not** use the VL NuGet package).

## Nodes (`NBody`)

| Pin | Type | Notes |
|-----|------|-------|
| `Graphics Device` | Stride GraphicsDevice | required for GPU render buffer |
| `Positions Buffer` | Stride Buffer | float4 `(x,y,z,mass)` — wire to Fuse |
| `Debug Readback` | bool | optional CPU spread for debugging |
| `Positions` | Spread Vector3 | only filled when `Debug Readback` is true |
| `IsGpuReady` | bool | needs PTX + CUDA driver |
| `Step` | deltaTime, gravity, timeScale, softening | per-frame |
| `Load Bodies` | bang + pos/vel/mass spreads | from patch |
| `Force Ring Setup` | bang | ring test layout |

## Fuse render (no readback)

1. Add dependencies: `VL.Fuse`, `VL.Fuse_HDE_Plugin`, `VL.Stride`
2. `NBodySimulation` → `Graphics Device` from Stride `GraphicsDevice` node
3. `Positions Buffer` → Fuse `BufferToRenderEntity` → `Position Buffer` input
4. Element type: **Vector4** (mass in `.W`, ignored by renderer)
5. Add sprite/material + `RootScene` as usual for Fuse particles
6. Leave `Debug Readback` false — do not use the `Positions` spread for rendering

Help: F1 → search `BufferToRenderEntity` or `Indirect Renderer`.

## Dependencies

`VL.CoreLib`, `VL.Stride`, `VL.Fuse`, `VL.NBody.CUDA.dll`
