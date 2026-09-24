# VL.NBody.CUDA

GPU N-body simulation nodes for **Mass of Money** (Schaufler). Gamma **7.3** / **7.2**. Install via **file reference** to `lib\VL.NBody.CUDA.dll` until public NuGet is ready. Credits: [`CREDITS.md`](../../CREDITS.md).

## Nodes (`NBody.CUDA`)

| Node | Physics | Key pins |
|------|---------|----------|
| `NBodyAllPairsSimulation` | O(N²) direct forces | `Body Velocities`, `Softening` |
| `NBodyBarnesHutSimulation` | LBVH Barnes–Hut | `Barnes Hut Theta`, `Barnes Hut Rebuild Interval` |
| `NBodyGridFieldSimulation` | Uniform grid monopole + near-field | `Grid Resolution` (4–32 per axis) |
| `NBodyGridFieldBufferSimulation` | Same physics; **MoM primary** — all ICs from GPU buffers | Positions / Masses / Velocities Buffer + Count |
| `NBodySimulation` | Legacy alias → all-pairs | Existing patches |

**Help (F1):** `HowTo_GridFieldBufferPins` — full pin guide + student presets. `HowTo_InitialConditions`, `Explanation_PhysicsAlgorithms`.

### Initial conditions

| Node | Description |
|------|-------------|
| `SphereSpread` | Uniform random positions inside a sphere |
| `TorusSpread` | Uniform random positions inside a torus (donut) |
| `NBodyCsvLoader` | Load CSV → spreads (legacy) |
| `NBodyCsvBufferLoader` | Load CSV → GPU buffers (positions, velocities, colors, masses) |
| `MassToDiameter` | Masses Buffer → Diameters Buffer (sphere ∛volume × overall `Scale`) |
| `ClosestToViewCenter` | Positions Buffer + ViewProjection → top-N IDs + Vector3 spread nearest screen center |

Shared pins: `Graphics Device`, `Load Bodies`, `Delta Time`, `Gravity`, `Time Scale`, `Positions Buffer` (out), `Debug Readback`.

**`MassToDiameter`:** wire loader/sim `Masses Buffer` + `Count` + one float `Scale` (overall draw size, not a spread). Output `Diameters Buffer` → Fuse `BufferIn` / `GetItem` → particle Size. Rebuilds when mass buffer, count, or Scale changes.

**`ClosestToViewCenter`:** wire `Positions Buffer` + `Body Count` + `Camera Component → ViewProjectionMatrix`. Only the first **Candidate Count** (~3400) are read back. Score blends **camera depth** and **screen-center** (`Center Weight` 0.5 = average). Outputs `Ids` + **`View Positions`** (0..1; optional `Output Size` → pixels). **`Update Every`** default 2 skips every other frame to cut readback cost; raise it if still heavy. `Enabled` false keeps the last result.

**`NBodyGridFieldBufferSimulation` pin order (left → right):** Graphics Device → Positions Buffer → Masses Buffer → Velocities Buffer → Delta Time → … → Add Positions → Add Masses → Add Objects → Load Bodies → Enabled.

Buffer load: wire `NBodyCsvBufferLoader` **Positions / Masses / Velocities** buffers + **Count** → bang **Load Bodies**. Wire **Colors Buffer** to Fuse for rendering.

**Add Objects (runtime):** bang **Add Objects** while the sim is running. **Add Positions** + **Add Masses** (spreads) are appended; existing GPU positions/velocities are kept. New bodies start at velocity 0. One mass is reused for every added position. Does **not** reset simulation time or trigger Virial Scale On Load.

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
