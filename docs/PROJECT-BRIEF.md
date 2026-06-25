# Mass of Money — project brief

**Repo:** `mass-of-money-nbod` (private)  
**Gamma:** 7.2 — `C:\Program Files\vvvv\vvvv_gamma_7.2-win-x64`  
**GPU:** RTX 4080 Laptop, CUDA 13.3, Studio 610.62  

## End goal

GPU N-body simulation fed by **large datasets** (xyz, mass, velocity, impulses on data change).  
**Gamma** controls look (Fuse/Stride) and animation (gravity, speed, impulse strength).  
**Physics** on CUDA; scale to 100k+ bodies via Barnes–Hut later.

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

GPU `NBodySimulation` in Gamma with:

| Feature | Status |
|---------|--------|
| `Load Bodies` (pos / vel / mass spreads) | Done |
| Physics step (`deltaTime`, `gravity`, `timeScale`, `softening`) | Done |
| `ApplyImpulses` | Done |
| Fuse render via `Positions Buffer` (Vector3) | Done |
| Optional `Debug Readback` CPU spread | Done |
| `Is Gpu Ready`, `Init Error`, `Device Info` | Done |

**Algorithm:** tiled all-pairs **O(N²)** (`kernels/nbody_kernels.cu`, BLOCK=256).  
Practical limit today: ~1k–4k bodies at interactive rates.

**Render path:** CUDA physics (`float4` pos+mass) → `pack_positions` kernel → **DtoH** → Stride `SetData` upload.  
Works but not zero-copy; per-frame CPU roundtrip is the next GPU optimisation target.

## Next (priority order)

1. **Remove DtoH render upload** — GPU pack → D3D11 buffer without CPU readback (CUDA–D3D11 interop or equivalent)
2. **Barnes–Hut** — O(N log N) forces for 100k+ bodies (`cuda/reference/DynamicPar_NlogN/`)
3. **CSV → spreads** — straightforward; schema in `docs/dataset-schema.md` (low priority)

## Reference code

| Path | Purpose |
|------|---------|
| `cuda/reference/AllPairs_N2/` | Tiled O(N²) kernels (current approach) |
| `cuda/reference/DynamicPar_NlogN/` | Barnes–Hut octree (future) |
| `gamma/tests/GPU_StrideFuseTest.vl` | Fuse + Stride integration test patch |
