# Mass of Money — N-Body CUDA (Schaufler 2026)

GPU N-body simulation for the **Mass of Money** project, built on CUDA and [vvvv gamma 7.2](https://visualprogramming.net/).

## Stack

- **Reference CUDA:** [themathgeek13/N-Body-Simulations-CUDA](https://github.com/themathgeek13/N-Body-Simulations-CUDA) + [GPU Gems Ch. 31](https://developer.nvidia.com/gpugems/gpugems3/part-v-physics-simulation/chapter-31-fast-n-body-simulation-cuda)
- **Gamma integration:** [VL.Nvidia.CUDA](https://www.nuget.org/packages/VL.Nvidia.CUDA) (CUDA ↔ Stride `ComputeBuffer` interop)
- **Hardware:** RTX 4080 Laptop, Studio Driver 610.62, CUDA 13.3

## Repository layout

```
cuda/           Standalone CUDA reference + benchmarks
src/            Future VL.NBody.CUDA package (Gamma nodes + kernels)
gamma/          vvvv workspace patches (tests + design)
data/           Sample CSVs in-repo; custom datasets stay local
docs/           Setup, references, dataset schema
scripts/        Build and validation helpers
```

## Status

- [x] Project scaffold
- [ ] Standalone CUDA N-body validation
- [x] Gamma VL library (`VL.NBody.CUDA`, GPU N-body + real-time pins)
- [ ] Gamma test patch with visualization
- [ ] Custom CSV dataset loader
- [ ] Design exploration patches

## Custom datasets

Place Schaufler CSV files in `data/custom/` (gitignored). See `docs/dataset-schema.md`.

Stabilization pin presets (student research value sets, not particle data): [`data/presets/`](data/presets/). Identity defaults keep current motion/FPS; Forbes anti-collapse set uses Expansion Model=1, H0≈0.027, Softening=30, Virial On Load. Details: [`docs/research-student-collapse-avoidance.md`](docs/research-student-collapse-avoidance.md).
