# Mass of Money — project brief

**Repo:** `mass-of-money-nbod` (private)  
**Gamma:** 7.2 — `C:\Program Files\vvvv\vvvv_gamma_7.2-win-x64`  
**GPU:** RTX 4080 Laptop, CUDA 13.3, Studio 610.62  

## End goal

GPU N-body simulation fed by **large datasets** (xyz, mass, velocity, impulses on data change).  
**Gamma** controls look (Fuse/Stride) and animation (gravity, speed, impulse strength).  
**Physics** on CUDA; Barnes–Hut for sustained 100k+ bodies.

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
dotnet build src\VL.NBody.CUDA\VL.NBody.CUDA.csproj -c Release
```

Quit Gamma before rebuilding (DLL file lock).

## Current milestone (done)

GPU `NBodySimulation` in Gamma — verified on RTX 4080:

| Feature | Status |
|---------|--------|
| `Load Bodies` (pos / vel / mass spreads) | Done |
| Physics step (`deltaTime`, `gravity`, `timeScale`, `softening`) | Done |
| `ApplyImpulses` | Done |
| Fuse render via `Positions Buffer` (Vector3) | Done |
| Optional `Debug Readback` CPU spread | Done |
| `Is Gpu Ready`, `Init Error`, `Device Info` | Done |

**Measured (user, O(N²) tiled):** ~60 fps @ 50k bodies, ~30 fps @ 100k bodies.

**Physics:** tiled all-pairs **O(N²)** (`kernels/nbody_kernels.cu`, BLOCK=256).

**Render:** `pack_positions` → CommandList `SetData` upload (primary path). CUDA–D3D11 interop is attempted first but falls back; `Init Error` stays empty when fallback succeeds.

**CSV:** skipped for now — load spreads manually in patch.

## Next (priority)

1. **Barnes–Hut** — O(N log N) forces (`cuda/reference/DynamicPar_NlogN/`, new `barnes_hut_kernels.cu`)
2. **CUDA–D3D11 zero-copy** — interop map still fails; CommandList path is good enough for now
3. **CSV → spreads** — optional later (`docs/dataset-schema.md`)

## Reference code

| Path | Purpose |
|------|---------|
| `cuda/reference/AllPairs_N2/` | Tiled O(N²) kernels (current) |
| `cuda/reference/DynamicPar_NlogN/` | Barnes–Hut octree (reference) |
| `gamma/tests/GPU_StrideFuseTest.vl` | Fuse + Stride test patch |
| `docs/barnes-hut.md` | BH implementation plan |
