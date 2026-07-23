# VL.NBody.CUDA

GPU N-body simulation for **vvvv Gamma 7.2 / 7.3** (Mass of Money / Schaufler).

**Package status:** binary NuGet layout exists; **public / VL Nugets install is not acceptance-tested yet.** Until then, prefer a **file reference** to a built `VL.NBody.CUDA.dll` from the repo `lib\` folder. See repo [`docs/NUGET-PACKAGE.md`](https://github.com/kleinstkariert/mass-of-money-nbod/blob/feature/nuget-package/docs/NUGET-PACKAGE.md) and [`docs/setup.md`](https://github.com/kleinstkariert/mass-of-money-nbod/blob/feature/nuget-package/docs/setup.md).

## Requirements

- vvvv **gamma 7.2 or 7.3** (VL.Core **2025.7.2** lineage)
- NVIDIA GPU with CUDA driver
- Windows x64

## Physics nodes

| Node | Algorithm | Typical use |
|------|-----------|-------------|
| `NBodyAllPairsSimulation` | Direct O(N²) CUDA | Accurate, up to ~100k bodies |
| `NBodyGridFieldSimulation` | Uniform grid + near-field | Fastest; large counts (~300k+ tested) |
| `NBodyBarnesHutSimulation` | LBVH Barnes–Hut | Available; currently slowest in Gamma demos |

`NBodySimulation` is a legacy alias for all-pairs.

See [PERFORMANCE-OUTCOMES.md](https://github.com/kleinstkariert/mass-of-money-nbod/blob/feature/nuget-package/docs/PERFORMANCE-OUTCOMES.md) for Jul 2026 benchmarks and known issues.

## Initial conditions

| Node | Description |
|------|-------------|
| `SphereSpread` | Uniform points in a sphere |
| `TorusSpread` | Uniform points in a torus (donut) |
| `NBodyCsvBufferLoader` | Load CSV → GPU buffers (preferred for large data) |
| `NBodyCsvLoader` | Load CSV → spreads (legacy) |

Demo dataset in repo: `data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv`. Credits: [`CREDITS.md`](https://github.com/kleinstkariert/mass-of-money-nbod/blob/feature/nuget-package/CREDITS.md).

## Stabilization pins (optional)

Expansion Model / H0, Velocity Damping, Center Pull, Max Speed, Virial Scale On Load — **identity defaults** leave classic Newtonian behavior. Presets: `data/presets/`.

## Barnes–Hut pins

- **Barnes Hut Theta** — Opening angle (0.5 accurate, 1.0+ faster/coarser).
- **Barnes Hut Rebuild Interval** — Rebuild tree every N frames (1 = every frame).

## Grid pins

- **Grid Resolution** — Cells per axis (4–32, default 12). Total cells = res³.

## CUDA approach

- Embedded `nbody_kernels.cubin` in the managed DLL
- Optional `bh_cub_sort.dll` (CUB radix sort) shipped in `runtimes/win-x64/native/`
- Render path: pack + CommandList upload (CUDA–D3D11 zero-copy attempted with fallback)

## Links

- [Creating VL packages](https://thegraybook.vvvv.org/reference/extending/creating.html)
- [Publishing](https://thegraybook.vvvv.org/reference/extending/publishing.html)
- [Providing help](https://thegraybook.vvvv.org/reference/extending/providing-help.html)
- [Repo](https://github.com/kleinstkariert/mass-of-money-nbod)

## Build from source

```powershell
scripts\build_deploy.ps1
scripts\pack_vl_nbody.ps1
```
