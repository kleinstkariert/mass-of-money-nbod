# VL.NBody.CUDA

C# library for GPU N-body gravity. CUDA kernels move many bodies when each body attracts the others. [vvvv gamma](https://visualprogramming.net/) nodes expose that simulation, so a patch can run it and draw the positions with Stride and Fuse.

The library was built for the LED piece **Cosmology of Capital**, in the exhibition **Mass of Money** (Quadrature, Schaufler 2026).

**Runs on:** Windows, an NVIDIA GPU from Turing onward (for example RTX 2080 Ti or RTX 4080), a driver whose `nvidia-smi` reports **CUDA Version ≥ 13.3**, and **vvvv gamma 7.3** (also 7.2). You do not need the CUDA Toolkit to run the shipped DLL. You need the Toolkit only to rebuild the kernels.

If Init Error says `unsupported toolchain` or `device kernel image is invalid`, update the GPU driver first.

## What you get

| Solver | Node | Behavior |
|--------|------|----------|
| All-pairs | `NBodyAllPairsSimulation` | Direct forces. Accurate. Cost grows with N². |
| Barnes–Hut | `NBodyBarnesHutSimulation` | LBVH tree approximation. |
| Grid field | `NBodyGridFieldSimulation`, `NBodyGridFieldBufferSimulation` | Uniform-grid monopole plus near field. Fastest path for large clouds. |

Also included: CSV load into GPU buffers, sphere and torus start positions, mass-to-diameter, and closest-to-view-center.

**Install today:** file reference to `lib\VL.NBody.CUDA.dll`. A public NuGet package is not ready.

## Credits

Stabilization research in this library comes from work with **[Axel Voigt](https://www.digs-ils.phd/research/research-groups/axel-voigt)** (DIGS-ILS).

| Team | People | Source used here |
|------|--------|------------------|
| **Group #1** (Forbes / cosmology) | Mehmet Emir Karasar · Burak Kaan Ozalp · Sinan Cavusoglu | [SinanCavusoglu/nBodyModelingSeminar](https://github.com/SinanCavusoglu/nBodyModelingSeminar) |
| **Group #2** (FMM / Bitcoin particle study) | Alexander Benedix Robles ([@alexanderbenedix](https://github.com/alexanderbenedix)) | Presentation + `money_fmm_playground` |

Full names and how to cite: **[`CREDITS.md`](CREDITS.md)**.

---

## Status

| Item | State |
|------|--------|
| Project scaffold | Done |
| Gamma VL library (`VL.NBody.CUDA`) | Done — use **file reference** to `lib\VL.NBody.CUDA.dll` |
| Gamma test patches with visualization | Done — see `gamma/tests/` |
| Design exploration patches | Done — see `gamma/design/` |
| Custom CSV dataset loader | Done — `NBodyCsvBufferLoader` (+ legacy `NBodyCsvLoader`) |
| Standalone CUDA N-body validation | Done as **dev tooling** (optional) — see below |
| **Public NuGet package** (`VL.NBody.CUDA` on nuget.org / VL Nugets) | **Not ready** — main open milestone |

### What “standalone CUDA validation” means

It is a **command-line GPU check outside Gamma** (`scripts\validate_physics.ps1` → `NBodyValidate`) that compares Barnes–Hut with all-pairs and catches bugs like “corner collapse.” We also keep a small CUDA sanity build under `cuda/`.

**Do you need it?** Only if you change physics kernels / C# solver and want a regression gate before opening Gamma. Day-to-day patches already prove CUDA works on this machine. Details: [`scripts/README-validate.md`](scripts/README-validate.md).

### What is still missing

Ship a **working public NuGet** so anyone can add `VL.NBody.CUDA` from Gamma’s **VL Nugets** without cloning this repo. Packaging exists under `deployment/` but binary NuGet install is **not** acceptance-tested yet (file reference remains the supported path). See [`docs/NUGET-PACKAGE.md`](docs/NUGET-PACKAGE.md).

---

## Use in vvvv gamma

### What you need

1. **Windows** PC with an **NVIDIA** GPU (Turing or newer — e.g. 20-series / 30 / 40).
2. **NVIDIA driver** with `nvidia-smi` → **CUDA Version ≥ 13.3** (update Game Ready / Studio driver if lower).
3. **vvvv gamma** 7.2 or 7.3 installed.
4. This repository cloned.
5. In Gamma, packages you will typically use with the demos:
   - **VL.Stride** (graphics)
   - **VL.Fuse** (particle rendering)
   - This library via **file**, not NuGet (next section)

You do **not** need to install the CUDA Toolkit or Visual Studio unless you rebuild the DLL yourself. The shipped kernels were built with Toolkit **13.3**, so the **driver** on every PC must be new enough for that CUDA version.

### Add the library (file reference — current supported way)

1. Quit Gamma if it is open (rebuilds lock the DLL).
2. Confirm these files exist (a normal clone already contains them in `lib\`):
   - `lib\VL.NBody.CUDA.dll`
   - `lib\bh_cub_sort.dll` (needed for Barnes–Hut at larger counts)
3. Open Gamma → create or open a `.vl` document.
4. **Dependencies** (double-click the gray Dependencies area, or document menu) → **Files** → add:
   - `…\mass-of-money-nbod\lib\VL.NBody.CUDA.dll`
5. In the node browser, search **`NBody`**. You should see nodes such as:
   - `NBodyGridFieldSimulation` (fastest for large clouds — start here)
   - `NBodyAllPairsSimulation` (direct forces, accurate, heavier)
   - `NBodyBarnesHutSimulation` (tree approximation)
   - `NBodyCsvBufferLoader` (CSV → GPU buffers)
   - `SphereSpread` / `TorusSpread` (simple initial positions)

**Do not** install a broken / untested `VL.NBody.CUDA` from NuGet until the status above says NuGet is done. Prefer the DLL file reference.

### Open a ready-made demo patch

From the repo (File → Open):

| Patch | What it shows |
|-------|----------------|
| [`gamma/tests/GPU_NBodyGridFiled_StrideFuseTest.vl`](gamma/tests/GPU_NBodyGridFiled_StrideFuseTest.vl) | Grid-field physics + Fuse visualization |
| [`gamma/tests/GPU_NBodyDirectPair_StrideFuseTest.vl`](gamma/tests/GPU_NBodyDirectPair_StrideFuseTest.vl) | All-pairs physics + Fuse |
| [`gamma/tests/GPU_NBodybarneshut_StrideFuseTest.vl`](gamma/tests/GPU_NBodybarneshut_StrideFuseTest.vl) | Barnes–Hut + Fuse |
| [`gamma/tests/GPU_NBodyGridFiled_LoadCSV.vl`](gamma/tests/GPU_NBodyGridFiled_LoadCSV.vl) | Load a CSV into the sim |

If the patch shows purple errors: check the **Dependencies → Files** path still points at your `lib\VL.NBody.CUDA.dll`, and that **VL.Stride** / **VL.Fuse** are installed.

### Minimal mental model

```text
Initial bodies (spreads or CSV loader)
        │
        ▼  bang Load Bodies
 Physics node (GridField / AllPairs / BarnesHut)
        │
        ▼  Positions Buffer
 Fuse / Stride renderer  →  you see the particle cloud
```

Important pins on every simulation node:

| Pin | Role |
|-----|------|
| **Graphics Device** | From your Stride/Fuse setup — required |
| **Load Bodies** | Bang once when positions/velocities/masses are ready |
| **Gravity**, **Time Scale**, **Softening** | How strong / fast / “soft” gravity is |
| **Positions Buffer** | Wire to Fuse for drawing |
| **Is Gpu Ready** / **Init Error** | Health check if nothing moves |

CSV (large Forbes-style data): use **`NBodyCsvBufferLoader`** → wire its buffer outputs + **Count** into the sim’s **Body * Buffer** pins and **Load Body Count**, then bang **Load Bodies**. Schema: [`docs/dataset-schema.md`](docs/dataset-schema.md).

Optional **stabilization** pins (anti-collapse research): Expansion Model, Expansion H0, Velocity Damping, etc. Leave them at **0 / off** for classic Newtonian motion. Preset value tables: [`data/presets/`](data/presets/). Background: [`docs/research-student-collapse-avoidance.md`](docs/research-student-collapse-avoidance.md).

### More help inside Gamma

After the DLL is referenced, press **F1** and search **NBody** / **GridBuffer**, or open help patches under `src/VL.NBody.CUDA/help/`:

- **`HowTo_GridFieldBufferPins`** — full pin reference (MoM uses `NBodyGridFieldBufferSimulation`)
- `HowTo_InitialConditions`, `Explanation_PhysicsAlgorithms`

Node reference: [`src/VL.NBody.CUDA/README.md`](src/VL.NBody.CUDA/README.md).

---

## Repository layout

```
lib/            Built VL.NBody.CUDA.dll + bh_cub_sort.dll (what Gamma loads)
src/            C# + CUDA kernels for the library
gamma/tests/    Working demo patches (visualization)
gamma/design/   Design / look exploration
data/           Sample & preset CSVs; Forbes demo in data/custom/ (other custom/* gitignored)
docs/           Setup, schema, NuGet notes, research
deployment/     NuGet packaging work-in-progress
scripts/        Build, deploy, optional physics validation
cuda/           Older standalone CUDA reference / sanity (dev)
```

## Custom datasets

Tracked Forbes demo (LoadCSV patches): [`data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv`](data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv) (~19 MB). Place additional private CSVs in `data/custom/` (gitignored). Column rules: [`docs/dataset-schema.md`](docs/dataset-schema.md).

## Stack (technical)

- CUDA N-body kernels (all-pairs, Barnes–Hut, grid field)
- Gamma process nodes in `VL.NBody.CUDA`
- Related: [VL.Nvidia.CUDA](https://www.nuget.org/packages/VL.Nvidia.CUDA) (interop patterns; not a substitute for this library)

## For developers (rebuild)

Quit Gamma, then from repo root:

```powershell
.\scripts\build_deploy.ps1
```

Optional physics regression (no Gamma UI):

```powershell
.\scripts\validate_physics.ps1
```

Packaging notes (not yet public-ready): [`docs/NUGET-PACKAGE.md`](docs/NUGET-PACKAGE.md).
