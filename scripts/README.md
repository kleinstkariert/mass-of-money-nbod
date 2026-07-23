# Scripts

| Script | Purpose |
|--------|---------|
| `build_deploy.ps1` | Preferred: PTX/cubin + Release DLL → `lib\` (quit Gamma first) |
| `build_nbody_ptx.ps1` | Compile CUDA kernels only |
| `validate_physics.ps1` | Optional headless BH vs all-pairs regression — [README-validate.md](README-validate.md) |
| `pack_vl_nbody.ps1` | Pack NuGet under `deployment/` (public install not ready) |
| `benchmark_bh.ps1` | Headless BH timing |

Students normally only need a prebuilt `lib\` and Gamma — see [`docs/setup.md`](../docs/setup.md).
