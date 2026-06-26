# Barnes–Hut: corner collapse / asymmetric gravity

**Date:** 2026-06-26  
**Status:** fixed (pending Gamma retest)  
**Last broken commit:** Barnes–Hut wired without Karras validation  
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

## Root cause

**Broken Karras LBVH tree construction** in `kernels/barnes_hut_kernels.cu`:

1. **`determine_range`** used wrong `delta_node`:
   - Wrong: `delta_node = (dd > 0) ? delta_max : delta_min`
   - Correct (Karras 2012 / NVIDIA LBVH): `delta_node = delta(idx, idx + d)` where `d = sign(delta(i,i+1) - delta(i,i-1))`

2. **`find_split`** passed `last + 1` as array bound instead of `numBodies`, and used a non-standard binary search variant.

Malformed tree → wrong child links → incorrect internal COM/mass during CPU aggregation → asymmetric multipole forces pulling toward bbox corner / tree artifact.

Secondary issues worsening MAC behavior:

- Internal nodes initialized with `size = rootSize` (entire scene extent) before aggregation
- Aggregation used `size = max(child) * 2` (exponential growth)
- Force kernel used `size * 2` again in opening criterion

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
