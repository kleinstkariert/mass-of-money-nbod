# Barnes–Hut implementation plan

**Status:** wired (Karras LBVH, opt-in via `Use Barnes Hut` pin)  
**Reference:** `cuda/reference/DynamicPar_NlogN/` (octree, dynamic parallelism — do not port DP verbatim)  
**Current physics:** `kernels/nbody_kernels.cu` — tiled O(N²), BLOCK=256  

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

Barnes–Hut (θ ≈ 0.5–0.75) should improve scaling toward 500k+ for Mass of Money datasets.

---

## Approach (target)

Avoid CUDA **dynamic parallelism** from the reference (fragile, hard to debug). Prefer:

1. **Morton-ordered linear BVH** (Karras-style) or **flat octree array**
2. GPU kernels: bounds → morton → sort → build tree → traverse per body
3. Reuse existing `float4` pos/vel/acc buffers and `update` / `pack_positions` kernels
4. Solver selects algorithm via **`Use Barnes Hut`** pin (default off → all-pairs)

---

## Reference mapping

| Reference (`DynamicPar_NlogN`) | Our port |
|-------------------------------|----------|
| `MAX_DISTANCE` (θ) | Pin or constant `theta` (~0.75) |
| `Bhtree` octree + `recinsert` | Flat `BhNode[]` on device |
| `interactInTree` | `bh_calculate_forces` per thread |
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
| `CudaNBodySolver.cs` | Auto-switch by body count |
| `scripts/build_nbody_ptx.ps1` | Build all `.cu` → cubin/ptx |

---

## Phases

### Phase 1
- [x] Plan doc
- [x] `bh_reduce_bounds` — per-block AABB reduction
- [x] `bh_morton_codes` — 30-bit morton per body
- [x] `bh_bitonic_step` + `bh_build_links` — sort morton + Karras LBVH
- [x] `bh_calculate_forces` — stack traversal over binary tree
- [x] Solver switch by body count (≥4096 → Barnes–Hut)
- [x] Fix Karras `determine_range` / `find_split` (see error report)
- [x] Morton tie-break via CPU sort (grid datasets)
- [x] Automated validation `scripts/validate_physics.ps1`
- [ ] User Gamma retest @ 50k + patch Average centroid

### Phase 2 (Phase A — fast BH)
- [x] CUB radix Morton sort (`bh_cub_sort.dll` + static temp buffer)
- [x] Parallel `bh_aggregate_pass` (log N GPU passes)
- [x] Warp-stack `bh_calculate_forces_warp`
- [x] Headless benchmark: `NBodyValidate --bench 50000 100000`
- [ ] CUDA Graph capture for BH pipeline (deferred)
- [ ] Tune θ / leaf size for 100k–500k

---

## Validation

1. N=1024 ring: BH vs all-pairs — max position drift < ε per 100 steps
2. N=50k: FPS ≥ current O(N²) path
3. Gamma: same `Positions Buffer` / Fuse wiring unchanged
