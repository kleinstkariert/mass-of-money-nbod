# Barnes–Hut: corner collapse / asymmetric gravity

**Date:** 2026-06-26  
**Status:** fixed — MAC node sizing + Morton tie-break; run `scripts\validate_physics.ps1`  
**Commits:** `10fa514` (Karras range fix), *pending* (Morton tie-break + CPU sort)  
**Screenshots:** `assets/c__Users_sebas_AppData_Roaming_Cursor_User_workspaceStorage_empty-window_images_image-107a7d82-fede-4556-b093-8aba701e1f9b.png`, `image-97b3d2f1-69a9-4bbd-b455-9ffe644f0feb.png`

---

## Symptom

| Observation | Detail |
|-------------|--------|
| `Device Info` | `NVIDIA GeForce RTX 4080 Laptop GPU \| barnes-hut` |
| Physics | Particles collapse toward one corner / focal point |
| Visual | Sharp geometric edges (vertical/horizontal lines, diagonal fan) |
| Before BH | All-pairs O(N²) — correct central gravity clustering |
| Render | Fuse path still OK (separate from physics bug) |

---

## Root cause (two bugs)

### 1. Wrong Karras `determine_range` (fixed in `10fa514`)

Malformed LBVH child links → wrong internal COM.

### 2. Duplicate Morton codes on grid datasets (fixed 2026-06-26)

Mass of Money spreads are often **regular grids**. Many bodies share identical 30-bit Morton codes. Karras LCP tree construction **requires unique sorted keys**; duplicates break `determine_range` / `find_split` → asymmetric forces → **corner collapse** for N ≥ 4096.

GPU bitonic sort did not add index tie-breaking.

**Fix:** CPU sort of `(morton, bodyIndex)` pairs after `bh_morton_codes`, then upload sorted keys + permutation to GPU before `bh_build_links`.

### 3. MAC opening criterion / node `size` (fixed 2026-06-26)

Premature multipole approximation (internal `size` too small) pulled bodies toward wrong COM → corner collapse while all-pairs contracted correctly.

**Fix:** leaf `size` from mean cell spacing; internal `size` = max(child sizes) × 1.25 and COM extent; θ = 0.5.

Automated check: `scripts\validate_physics.ps1` — `gamma` profile matches patch RandomSpread (box 10, seed 5, gravity 3, time scale 3).

---

## Fix applied

| File | Change |
|------|--------|
| `barnes_hut_kernels.cu` | Standard Karras `determine_range` + `find_split` |
| `barnes_hut_kernels.cu` | Leaf/internal `size` from spatial extent, not `rootSize` |
| `barnes_hut_kernels.cu` | MAC uses node `size` directly (no extra `* 2`) |
| `BarnesHutSolver.cs` | Internal `Size` = max distance from COM to child COM + child radius |

Rebuild: `scripts\build_nbody_ptx.ps1` + `dotnet build -c Release`

---

## Validation in Gamma

1. Quit Gamma, rebuild DLL, reopen patch.
2. Load ≥4096 bodies (50k test spread).
3. `Device Info` → `barnes-hut`.
4. **Expect:** cloud contracts toward collective center (similar to all-pairs), no corner pinching.
5. Optional: temporarily set `BarnesHutSolver.MinBodies = 1024` in code to compare BH vs all-pairs on same dataset.
6. `Debug Readback` — positions should evolve smoothly, not drift to one corner.

---

## Lessons for future agents

- **Never ship Barnes–Hut without N=1024..8192 comparison vs all-pairs** (max position error per 100 steps).
- Karras code must match reference (`delta_node` is the most common copy-paste bug).
- Visual corner collapse + straight edges = tree topology bug, not Fuse/render.
- Auto-switch at 4096 hides bugs on small test patches — document minimum test body count.
