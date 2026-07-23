# Performance outcomes (Jul 2026)

Headless sandbox and Gamma patches on RTX 4080-class GPU, **Gamma 7.3** (also 7.2), `scripts\build_deploy.ps1` deploy.

## Three physics nodes — separate patches

Each algorithm has its own test patch under `gamma/tests/`:

| Patch | Node | GridSpread count | Bodies (N) | Notes |
|-------|------|------------------|------------|-------|
| `GPU_NBodyDirectPair_StrideFuseTest.vl` | `NBodyAllPairsSimulation` | 45×45×45 | **91 125** | Highest accuracy; best for moderate N |
| `GPU_NBodyGridFiled_StrideFuseTest.vl` | `NBodyGridFieldSimulation` | 66×66×66 | **287 496** | Fastest of the three; default `Grid Resolution` = 12 — **recommend for demos** |
| `GPU_NBodybarneshut_StrideFuseTest.vl` | `NBodyBarnesHutSimulation` | 36×36×36 | **46 656** | Slowest by far at comparable visual quality |
| `GPU_NBodyGridFiled_LoadCSV.vl` | `NBodyGridFieldSimulation` + `NBodyCsvBufferLoader` | CSV | **~200k** | Forbes demo: `data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv` |

Legacy combined patch: `GPU_StrideFuseTest.vl` (older single-node workflow).

## Relative speed (user observation, Gamma)

1. **GridField** — fastest; still below hoped-for FPS at ~287k bodies; `Grid Resolution` not yet profiled for FPS vs quality.
2. **All-pairs** — middle ground; practical up to ~91k in current patch.
3. **Barnes–Hut** — slowest by a large margin despite lower body count in patch.

**Do not prioritize BH performance fixes until Grid and direct paths are settled** (Jul 2026 decision).

## Known issues

### Barnes–Hut LBVH

- Full Morton sort + tree rebuild pipeline is heavy per frame (many kernel launches).
- `Barnes Hut Rebuild Interval` > 1 reduces rebuild cost; `Barnes Hut Theta` trades accuracy for speed.
- CUB radix sort (`bh_cub_sort.dll`) required for reasonable sort; falls back to GPU bitonic if missing.
- Headless COM / corner-collapse gate: `scripts\validate_physics.ps1` (see `docs/barnes-hut.md`).

### Grid monopole

- Near-field: direct forces in 27-cell neighborhood (up to 64 particles/cell stored).
- Far-field: cell monopoles.
- Approximate — can diverge from all-pairs under aggressive gravity/time scale; sandbox `--grid-stability` compares expansion vs all-pairs.
- Higher `Grid Resolution` → smoother field, more work per frame (not yet benchmarked in Gamma).
- Optional stabilization pins (Expansion H0, damping, …) default to identity — see `data/presets/` and `docs/research-student-collapse-avoidance.md`.

### All-pairs

- O(N²) — scales to ~100k in patch; collapses beyond that on consumer GPUs.

### CSV load

- Prefer `NBodyCsvBufferLoader` for large Forbes-style files.
- Tracked demo: `data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv` via `GPU_NBodyGridFiled_LoadCSV.vl`.

## CUDA / deploy

- Requires NVIDIA GPU + CUDA driver; cubin embedded in `VL.NBody.CUDA.dll`.
- Deploy: `scripts\build_deploy.ps1` → `lib\VL.NBody.CUDA.dll` + `lib\bh_cub_sort.dll`.
- Quit Gamma before deploy (DLL file lock).

## References

- [Barnes–Hut notes](barnes-hut.md)
- [Gamma integration](gamma-integration.md)
- [Gray Book — creating packages](https://thegraybook.vvvv.org/reference/extending/creating.html)
