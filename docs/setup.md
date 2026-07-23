# Setup

Student and developer setup for **Mass of Money** / `VL.NBody.CUDA`.

**Credits / seminar sources:** [`CREDITS.md`](../CREDITS.md) · [`references.md`](references.md)

---

## What you need

| Requirement | Detail |
|-------------|--------|
| **OS** | Windows x64 |
| **GPU** | NVIDIA CUDA-capable GPU (verified: RTX 4080 Laptop) |
| **Driver** | Current NVIDIA Studio / Game Ready driver with CUDA runtime |
| **vvvv gamma** | **7.3** validated (also works on **7.2**) |
| **This repo** | Clone or zip from tutor — includes `lib\` DLLs after build |

You do **not** need the CUDA Toolkit or Visual Studio for day-to-day patch work (only to rebuild the DLL yourself).

### Verified environment (dev machine)

| Component | Version |
|-----------|---------|
| GPU | NVIDIA GeForce RTX 4080 Laptop (12 GB) |
| Driver | Studio 610.62 |
| CUDA | 13.3 |
| Gamma | **7.3** (also **7.2**) |
| VL.Nvidia.CUDA | 0.2.3 (reference patterns only — not a substitute for this library) |

---

## Packages in Gamma

| Package | How to get it | Required? |
|---------|---------------|-----------|
| **VL.Stride** | Gamma VL Nugets | Yes (graphics) |
| **VL.Fuse** | Gamma VL Nugets | Yes (particle rendering in demos) |
| **VL.NBody.CUDA** | **File reference** to `lib\VL.NBody.CUDA.dll` | Yes |

**Public NuGet for `VL.NBody.CUDA` is not ready.** Do **not** install an untested NuGet from nuget.org / VL Nugets. Use Dependencies → **Files** → `…\mass-of-money-nbod\lib\VL.NBody.CUDA.dll`. Also keep `lib\bh_cub_sort.dll` next to that DLL (Barnes–Hut at larger counts).

Quit Gamma before any `build_deploy` / DLL overwrite (file lock).

---

## Which patch to open (best results)

From File → Open in Gamma:

| Priority | Patch | Why |
|----------|-------|-----|
| **Start here (spreads)** | [`gamma/tests/GPU_NBodyGridFiled_StrideFuseTest.vl`](../gamma/tests/GPU_NBodyGridFiled_StrideFuseTest.vl) | Fastest physics (GridField) + Fuse viz — best general demo |
| **Start here (Forbes CSV)** | [`gamma/tests/GPU_NBodyGridFiled_LoadCSV.vl`](../gamma/tests/GPU_NBodyGridFiled_LoadCSV.vl) | Same GridField path + `NBodyCsvBufferLoader` on the tracked Forbes CSV |
| Also useful | [`gamma/tests/GPU_NBodyDirectPair_StrideFuseTest.vl`](../gamma/tests/GPU_NBodyDirectPair_StrideFuseTest.vl) | All-pairs (accurate, heavier) |
| Also useful | [`gamma/tests/GPU_NBodybarneshut_StrideFuseTest.vl`](../gamma/tests/GPU_NBodybarneshut_StrideFuseTest.vl) | Barnes–Hut |

Full list: [`gamma/tests/README.md`](../gamma/tests/README.md). Node reference: [`src/VL.NBody.CUDA/README.md`](../src/VL.NBody.CUDA/README.md).

If purple errors: check the **Files** path to `lib\VL.NBody.CUDA.dll`, and that **VL.Stride** / **VL.Fuse** are installed.

---

## Which CSV / where it lives

| File | Role |
|------|------|
| [`data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv`](../data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv) | **Demo dataset** (~19 MB, ~200k bodies + velocities) — wired by `GPU_NBodyGridFiled_LoadCSV.vl` |
| [`data/custom/200kPosbasedOnForbesGeoSimulated.csv`](../data/custom/200kPosbasedOnForbesGeoSimulated.csv) | Same layout without velocity columns |
| [`data/presets/`](../data/presets/) | Stabilization **pin value** tables (not particle data) |
| Other `data/custom/*` | Private / gitignored — drop your own CSVs here |

Schema: [`dataset-schema.md`](dataset-schema.md). Loader node: **`NBodyCsvBufferLoader`**.

Patch-relative path from `gamma/tests/`:

```text
..\..\data\custom\200kPosbasedOnForbesGeoSimulated_Velocities.csv
```

---

## Stabilization pins (optional)

Expansion Model, Expansion H0, Velocity Damping, Center Pull, Max Speed, Virial Scale On Load — **identity defaults** (0 / off) = classic Newtonian. Presets: [`data/presets/`](../data/presets/). Background: [`research-student-collapse-avoidance.md`](research-student-collapse-avoidance.md). Attribution: [`CREDITS.md`](../CREDITS.md).

---

## Developers — rebuild toolchain

Only if you change kernels / C# and need a new DLL:

1. CUDA Toolkit on PATH (`nvcc --version`) — e.g. `C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.3\bin`
2. Visual Studio **Desktop development with C++** (`where cl`)
3. Quit Gamma, then:

```powershell
.\scripts\build_deploy.ps1
```

Optional headless physics regression (not required for student patches):

```powershell
.\scripts\validate_physics.ps1
```

See [`scripts/README-validate.md`](../scripts/README-validate.md).

### VL.Nvidia.CUDA (optional reference)

```
nuget install VL.Nvidia.CUDA
```

Help: F1 → search `Nvidia.CUDA`. This is interop reference, not the Mass of Money physics package.

### Packaging (open milestone)

Layout exists under `deployment/`; public install is **not** acceptance-tested. See [`NUGET-PACKAGE.md`](NUGET-PACKAGE.md).
