# Barnes–Hut (Karras LBVH)

**Status (Jul 2026):** Implemented as dedicated node `NBodyBarnesHutSimulation`; headless regression via `scripts\validate_physics.ps1`. In Gamma, BH is currently the **slowest** of the three algorithms at the body counts in `gamma/tests/` — prefer **GridField** for large demos ([`PERFORMANCE-OUTCOMES.md`](PERFORMANCE-OUTCOMES.md)).  
**Reference:** `cuda/reference/DynamicPar_NlogN/` (octree, dynamic parallelism — do not port DP verbatim)  
**All-pairs kernels:** `kernels/nbody_kernels.cu` — tiled O(N²), BLOCK=256

### External references (no third-party BH library)

| Project | Approach | Libraries |
|---------|----------|-----------|
| [Hsin-Hung/N-body-simulation](https://github.com/Hsin-Hung/N-body-simulation) | 2D quad-tree, mutex build | Custom CUDA only (+ OpenCV viz) |
| [Patistar/Nbody-Barnes-Hut-CUDA](https://github.com/Patistar/Nbody-Barnes-Hut-CUDA) | Burtscher-style flat tree | Custom CUDA (from bneukom/gpu-nbody) |
| NVIDIA SDK `nbody` / [3DGEP case study](https://www.3dgep.com/cuda-case-study-n-body-simulation/) | Tiled all-pairs | CUDA SDK sample |
| [Burtscher & Pingali 2011](https://iss.oden.utexas.edu/Publications/Papers/burtscher11.pdf) | Flat arrays, warp cooperation | Custom CUDA |
| [NVIDIA forum BH perf](https://forums.developer.nvidia.com/t/barnes-hut-cuda-simulation-performance/344140) | Karras LBVH + CUB sort; warp stack for traversal | CUB + custom kernels |

None use an off-the-shelf Barnes–Hut package — all are hand-written CUDA kernels. Fast traversal needs Morton sort + warp-cooperative tree walk (forum post; Burtscher §6.3).

---

## Why

User benchmark on RTX 4080 (O(N²)):

| Bodies | FPS |
|--------|-----|
| 50k | ~60 |
| 100k | ~30 |

Barnes–Hut (θ ≈ 0.5–0.75) should improve scaling toward 500k+ for Mass of Money datasets — **not yet realized in Gamma FPS** vs GridField; treat BH as accuracy/algorithm option, not the speed path today.

---

## Approach (shipped)

Avoid CUDA **dynamic parallelism** from the reference. Current design:

1. **Morton-ordered linear BVH** (Karras-style)
2. GPU kernels: bounds → morton → sort → build tree → traverse per body
3. Reuse `float4` pos/vel/acc buffers and `update` / `pack_positions`
4. Dedicated **`NBodyBarnesHutSimulation`** node (pins: Barnes Hut Theta, Rebuild Interval)

---

## Reference mapping

| Reference (`DynamicPar_NlogN`) | Our port |
|-------------------------------|----------|
| `MAX_DISTANCE` (θ) | Pin `Barnes Hut Theta` (~0.75; student research often used 0.5) |
| `Bhtree` octree + `recinsert` | Flat `BhNode[]` on device |
| `interactInTree` | `bh_calculate_forces` / warp variant |
| `body` double precision | Keep `float4` + softening pin |

---

## Files

| File | Role |
|------|------|
| `kernels/barnes_hut_kernels.cu` | BH build + force kernels (Karras LBVH) |
| `kernels/nbody_kernels.cu` | All-pairs + update + pack |
| `BarnesHutSolver.cs` | Morton sort (CPU tie-break), tree build, BH dispatch |
| `NBodyPhysicsValidation.cs` | Headless BH vs all-pairs test API |
| `scripts/validate_physics.ps1` | Automated regression (no Gamma) |
| `CudaNBodySolver.cs` | Solver orchestration |
| `scripts/build_nbody_ptx.ps1` / `build_deploy.ps1` | Build cubin + deploy DLLs |

Native: `lib/bh_cub_sort.dll` (CUB radix sort) — required for reasonable BH sort at 40k+.

---

## Phases

### Phase 1
- [x] Plan doc
- [x] Bounds / Morton / bitonic + Karras LBVH / force kernels
- [x] Fix Karras `determine_range` / `find_split` (see error report)
- [x] Morton tie-break via CPU sort (grid datasets)
- [x] Automated validation `scripts/validate_physics.ps1`
- [x] Dedicated Gamma node + `GPU_NBodybarneshut_StrideFuseTest.vl`
- [ ] Further Gamma FPS / quality tuning at 50k–200k

### Phase 2
- [x] CUB radix Morton sort (`bh_cub_sort.dll`)
- [x] Parallel `bh_aggregate_pass`
- [x] Warp-stack `bh_calculate_forces_warp`
- [x] Headless benchmark: `NBodyValidate --bench`
- [ ] CUDA Graph capture (deferred)
- [ ] Tune θ / leaf size for 100k–500k in Gamma

---

## Validation

1. `.\scripts\validate_physics.ps1` — COM / corner-collapse gate
2. Gamma: `GPU_NBodybarneshut_StrideFuseTest.vl` — Fuse cloud, empty `Init Error`
3. Corner-collapse history: [`error-reports/barnes-hut-corner-collapse.md`](error-reports/barnes-hut-corner-collapse.md)

**Jul 2026 product note:** Do not prioritize BH performance fixes until GridField and all-pairs paths are settled for the artwork.
