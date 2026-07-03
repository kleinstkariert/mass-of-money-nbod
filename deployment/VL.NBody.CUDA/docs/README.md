# VL.NBody.CUDA

GPU N-body simulation for **vvvv Gamma 7.2** (Mass of Money / Schaufler).

## Requirements

- vvvv **gamma 7.2** (VL.Core **2025.7.2**)
- NVIDIA GPU with CUDA driver
- Windows x64

## Physics nodes

| Node | Algorithm | Typical use |
|------|-----------|-------------|
| `NBodyAllPairsSimulation` | Direct O(N²) CUDA | Accurate, up to ~100k bodies |
| `NBodyGridFieldSimulation` | Uniform grid + near-field | Fastest; large counts (~300k+ tested) |
| `NBodyBarnesHutSimulation` | LBVH Barnes–Hut | Work in progress; currently slowest |

`NBodySimulation` is a legacy alias for all-pairs.

See [PERFORMANCE-OUTCOMES.md](https://github.com/kleinstkariert/mass-of-money-nbod/blob/master/docs/PERFORMANCE-OUTCOMES.md) for Jul 2026 benchmarks and known issues.

## Initial conditions

| Node | Description |
|------|-------------|
| `SphereSpread` | Uniform points in a sphere |
| `TorusSpread` | Uniform points in a torus (donut) |
| `NBodyCsvLoader` | Load CSV position/velocity/mass |

## Barnes–Hut pins

- **Barnes Hut Theta** — Opening angle (0.5 accurate, 1.0+ faster/coarser). Controls traversal approximation, not tree resolution.
- **Barnes Hut Rebuild Interval** — Rebuild tree every N frames (1 = every frame). Higher = faster, staler tree.

## Grid pins

- **Grid Resolution** — Cells per axis (4–32, default 12). Total cells = res³. Higher = smoother, slower.

## CUDA approach

- Embedded `nbody_kernels.cubin` in the managed DLL
- Optional `bh_cub_sort.dll` (CUB radix sort) shipped in `runtimes/win-x64/native/`
- D3D11 CUDA interop for zero-copy Stride render buffers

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
