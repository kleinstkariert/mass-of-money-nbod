# Mass of Money — project brief

**Repo:** `mass-of-money-nbod` (private)  
**Gamma:** 7.2 — `C:\Program Files\vvvv\vvvv_gamma_7.2-win-x64`  
**GPU:** RTX 4080 Laptop, CUDA 13.3, Studio 610.62  

## End goal

GPU N-body simulation fed by **large CSV datasets** (xyz, mass, velocity, impulses on data change).  
**Gamma** controls look (Fuse/Stride) and animation (gravity, speed, impulse strength).  
**Physics** on CUDA → Barnes–Hut later (`cuda/reference/DynamicPar_NlogN/`).

## Do NOT build

- CPU N-body in Gamma (discard old CPU-only approach)
- Tutorial / simple wiring patches

## Stack

| Layer | Package |
|-------|---------|
| CUDA interop reference | `VL.Nvidia.CUDA` (RadixSort pattern) |
| N-body nodes | `VL.NBody.CUDA` (this repo, `lib/`) |
| Rendering | `VL.Fuse` + `VL.Stride` — `BufferToRenderEntity` |

## Build

```powershell
scripts\build_nbody_ptx.ps1
cd src\VL.NBody.CUDA && dotnet build -c Release
```

## Current milestone

GPU `NBodySimulation` with pins: `SetRingTest`, `SetBodies`, `Step(dt, gravity, timeScale)`, `ApplyImpulses`, `GetPositions`, `IsGpuReady`.

## Next

1. Gamma patch: ring test N=512 + Fuse render  
2. CSV → `SetBodies`  
3. Stride GPU buffer (zero-copy) via `RenderingUtils` pattern  
4. Barnes–Hut
