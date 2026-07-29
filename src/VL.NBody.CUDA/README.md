# VL.NBody.CUDA

GPU N-body simulation nodes for **Mass of Money** (Schaufler). Gamma **7.3** / **7.2**. Install via **file reference** to `lib\VL.NBody.CUDA.dll` until public NuGet is ready. Credits: [`CREDITS.md`](../../CREDITS.md).

## Nodes (`NBody.CUDA`)

| Node | Physics | Key pins |
|------|---------|----------|
| `NBodyAllPairsSimulation` | O(N²) direct forces | `Body Velocities`, `Softening` |
| `NBodyBarnesHutSimulation` | LBVH Barnes–Hut | `Barnes Hut Theta`, `Barnes Hut Rebuild Interval` |
| `NBodyGridFieldSimulation` | Uniform grid monopole + near-field | `Grid Resolution` (4–32 per axis) |
| `NBodyGridFieldBufferSimulation` | Same physics; **MoM primary** — GPU positions, spread vel/mass | `Body Positions Buffer`, `Load Body Count` |

**Help (F1):** `HowTo_GridFieldBufferPins` — full pin guide + student presets. `HowTo_InitialConditions`, `Explanation_PhysicsAlgorithms`.
| `NBodySimulation` | Legacy alias → all-pairs | Existing patches |

### Initial conditions

| Node | Description |
|------|-------------|
| `SphereSpread` | Uniform random positions inside a sphere |
| `TorusSpread` | Uniform random positions inside a torus (donut) |
| `NBodyCsvLoader` | Load CSV → spreads (legacy) |
| `NBodyCsvBufferLoader` | Load CSV → GPU buffers (positions, velocities, colors, masses) |

Shared pins: `Graphics Device`, `Body Positions`, `Body Velocities`, `Body Masses`, `Load Bodies`, `Delta Time`, `Gravity`, `Time Scale`, `Positions Buffer`, `Debug Readback`.

Buffer load (preferred for large CSV): wire `NBodyCsvBufferLoader` outputs → **`NBodyGridFieldSimulation`** **`Body Positions Buffer`**, **`Body Velocities Buffer`**, **`Body Masses Buffer`**, and **`Load Body Count`** (from loader `Count`). Bang **`Load Bodies`**. Wire **`Colors Buffer`** to Fuse for rendering.

Hybrid: use **`NBodyGridFieldBufferSimulation`** when only positions stay on GPU (e.g. loader **Positions Buffer** + **Count**); keep **`Body Velocities`** / **`Body Masses`** as spreads (or partial spreads — missing velocity slots default to zero).

**Demo CSV:** `data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv` (see `gamma/tests/GPU_NBodyGridFiled_LoadCSV.vl`).

### Stabilization (optional)

Expansion Model, Expansion H0, Velocity Damping, Center Pull, Max Speed, Virial Scale On Load — **identity defaults** (0 / off) = classic Newtonian. Presets: `data/presets/`. Research: `docs/research-student-collapse-avoidance.md`.

### Barnes Hut Theta
Opening angle θ for tree traversal (0.5 = accurate, 1.0+ = faster, coarser approximations). Larger θ accepts bigger tree nodes as point masses → fewer interactions, less accurate forces. Does **not** change tree build resolution.

### Barnes Hut Rebuild Interval
Rebuild Morton/LBVH tree every N frames (1 = every frame). Skipped frames reuse the previous tree → much faster, positions can drift from optimal tree layout.

### Grid Resolution
Cells per axis (total = res³). Default 12 → 1728 cells. Lower = faster, more artifacts; higher = smoother, slower.

## Removed (kept in CUDA for later)
`ApplyImpulses` kernel (`apply_impulses` in `nbody_kernels.cu`) — per-body velocity kicks via spread + strength multiplier. Re-add as optional node when needed.

Build: `scripts/build_deploy.ps1` → `lib/VL.NBody.CUDA.dll` (quit Gamma first)

Sandbox: `NBodyValidate --bench`, `--grid-stability`, `--motion`
