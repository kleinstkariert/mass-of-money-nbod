# Barnes–Hut implementation plan

**Status:** in progress (scaffold + kernels)  
**Reference:** `cuda/reference/DynamicPar_NlogN/` (octree, dynamic parallelism — do not port DP verbatim)  
**Current physics:** `kernels/nbody_kernels.cu` — tiled O(N²), BLOCK=256  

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
4. Solver selects algorithm: `N ≤ 4096` → all-pairs, `N > 4096` → Barnes–Hut (threshold TBD)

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
| `kernels/barnes_hut_kernels.cu` | BH build + force kernels |
| `kernels/nbody_kernels.cu` | All-pairs + update + pack (unchanged) |
| `CudaNBodySolver.cs` | Kernel dispatch, BH buffers |
| `scripts/build_nbody_ptx.ps1` | Build all `.cu` → cubin/ptx |

---

## Phases

### Phase 1 (current)
- [x] Plan doc
- [ ] `compute_bounds` — device min/max over positions
- [ ] `bh_build_leaves` — morton codes + sort (CUB or custom)
- [ ] `bh_build_tree` — parallel hierarchy
- [ ] `bh_calculate_forces` — stack traversal, θ criterion
- [ ] Solver switch by body count
- [ ] Validate vs all-pairs on small N

### Phase 2
- Impulses + softening in BH path
- Tune θ / leaf size for 100k–500k
- Optional: fuse tree build with render sync

---

## Validation

1. N=1024 ring: BH vs all-pairs — max position drift < ε per 100 steps
2. N=50k: FPS ≥ current O(N²) path
3. Gamma: same `Positions Buffer` / Fuse wiring unchanged
