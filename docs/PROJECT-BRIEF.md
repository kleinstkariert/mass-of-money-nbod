# Project brief — Mass of Money N-body

**Repo:** `mass-of-money-nbod`  
**Branch (packaging):** `feature/nuget-package`  
**Gamma:** **7.3** validated (also **7.2**)  
**GPU:** RTX 4080 Laptop, CUDA 13.3, Studio 610.62  
**Credits:** [`CREDITS.md`](../CREDITS.md)

## End goal

GPU N-body simulation fed by **large datasets** (xyz, mass, velocity; optional impulses later).  
**Gamma** controls look (Fuse/Stride) and animation (gravity, speed, softening, optional stabilization).  
**Physics** on CUDA — GridField for large clouds; all-pairs for accuracy; Barnes–Hut available.

## Do NOT build

- CPU N-body in Gamma (discard old CPU-only approach)
- Tutorial-only “hello world” patches that replace the real Fuse demos

## Stack

| Layer | Package |
|-------|---------|
| CUDA interop reference | `VL.Nvidia.CUDA` (RadixSort pattern) |
| N-body nodes | `VL.NBody.CUDA` (this repo, **file ref** to `lib/`) |
| Rendering | `VL.Fuse` + `VL.Stride` |

## Build

```powershell
.\scripts\build_deploy.ps1
```

Quit Gamma before rebuilding (DLL file lock).

## Status (Jul 2026)

| Feature | Status |
|---------|--------|
| Three physics nodes (GridField / AllPairs / BarnesHut) | Done |
| Fuse + Stride test patches | Done — `gamma/tests/` |
| Design patches | Done — `gamma/design/` |
| `NBodyCsvBufferLoader` + tracked Forbes CSV | Done |
| Stabilization pins (identity defaults) + presets | Done |
| `validate_physics.ps1` | Done (optional) |
| **Public NuGet package** | **Open** — not acceptance-tested |

**Demo CSV:** [`data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv`](../data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv)  
**Best patches:** `GPU_NBodyGridFiled_StrideFuseTest.vl` / `GPU_NBodyGridFiled_LoadCSV.vl`

**Measured (user, O(N²) tiled):** ~60 fps @ 50k, ~30 fps @ 100k. GridField carries ~287k in its test patch (fastest of the three). See [`PERFORMANCE-OUTCOMES.md`](PERFORMANCE-OUTCOMES.md).

## Next (priority)

1. **Public NuGet** — pack, publish, Gamma VL Nugets install test ([`NUGET-PACKAGE.md`](NUGET-PACKAGE.md))
2. Performance tuning (Grid resolution / BH) as product needs dictate
3. CUDA–D3D11 zero-copy — low priority (CommandList upload works)

## Reference paths

| Path | Purpose |
|------|---------|
| `gamma/tests/` | Working Fuse demos |
| `data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv` | Forbes demo dataset |
| `data/presets/` | Stabilization pin tables |
| `docs/setup.md` | Student/dev setup |
| `docs/barnes-hut.md` | BH notes |
| `docs/research-student-collapse-avoidance.md` | Anti-collapse research → pins |
