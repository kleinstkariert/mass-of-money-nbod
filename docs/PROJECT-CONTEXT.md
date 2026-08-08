# Project context — forward to new agents

Single entry point for **Mass of Money N-body**. Read this + linked docs before coding.

---

## What this is

GPU CUDA N-body simulation as `lib/VL.NBody.CUDA.dll` for **vvvv Gamma 7.3** (also 7.2) + **Fuse** rendering. Schaufler artwork — large CSV/spread datasets (10k–500k bodies). Seminar / student attribution: [`CREDITS.md`](../CREDITS.md).

---

## Read next

| Doc | When |
|-----|------|
| [`agent-handoff.md`](agent-handoff.md) | Architecture, build, **current** state |
| [`setup.md`](setup.md) | Hardware, packages, which patch/CSV |
| [`gamma-integration.md`](gamma-integration.md) | Patch wiring, pitfalls |
| [`agent-interaction-guide.md`](agent-interaction-guide.md) | User rules, skills, commit policy |
| [`session-review-2026-06.md`](session-review-2026-06.md) | Jun arc + Jul 2026 update |
| [`PERFORMANCE-OUTCOMES.md`](PERFORMANCE-OUTCOMES.md) | GridField vs BH vs all-pairs |
| [`barnes-hut.md`](barnes-hut.md) | BH implementation status |
| [`research-student-collapse-avoidance.md`](research-student-collapse-avoidance.md) | Stabilization pins |
| [`error-reports/`](error-reports/) | Known bugs and fixes |
| [`NUGET-PACKAGE.md`](NUGET-PACKAGE.md) | Packaging (not public-ready) |

**Preferred test patches (read-only unless user asks):**

- `gamma/tests/GPU_NBodyGridFiled_StrideFuseTest.vl`
- `gamma/tests/GPU_NBodyGridFiled_LoadCSV.vl` (Forbes CSV)

**Demo dataset:** `data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv`

---

## Build

```powershell
.\scripts\build_deploy.ps1
```

Quit Gamma before DLL rebuild. Supported install path: **file reference**, not NuGet (yet).

---

## Physics nodes

| Node | Algorithm | Notes |
|------|-----------|-------|
| `NBodyGridFieldSimulation` | Grid monopole + near-field | Fastest — recommend for large N |
| `NBodyAllPairsSimulation` | Tiled O(N²) | Accurate; ~100k practical |
| `NBodyBarnesHutSimulation` | Karras LBVH | Validated headless; slower in Gamma today |

Optional stabilization pins default to **identity** (Newtonian). CSV load: `NBodyCsvBufferLoader`.

**Regression test (no Gamma):**

```powershell
.\scripts\validate_physics.ps1 4096 8192
```

---

## Hard rules

1. **Do not edit** `gamma/**/*.vl` unless user asks.
2. **Do not commit** unless user asks (then update handoff if state changed).
3. **No CPU-only** N-body unless user asks.
4. **CUDA 13:** no `cuD3D11SetDirect3DDevice`.
5. Barnes–Hut kernel changes → run `validate_physics.ps1` before done.
6. Do not recommend public NuGet until acceptance-tested.
7. Do not overwrite [`CREDITS.md`](../CREDITS.md) content from parallel credit work — reference only.

---

## Hardware

RTX 4080 Laptop / RTX 2080 Ti (and similar). Kernels ship as multi-arch fatbin (`sm_75`+`sm_86`+`sm_89` + `compute_75` PTX). Rebuild: `scripts\build_nbody_ptx.ps1`.

---

## Repo

`https://github.com/kleinstkariert/mass-of-money-nbod` — working branch often `feature/nuget-package` until NuGet ships.
