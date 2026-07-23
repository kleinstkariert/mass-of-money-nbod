# Gamma test patches

See **`docs/setup.md`**, **`docs/gamma-integration.md`**, and **`docs/PERFORMANCE-OUTCOMES.md`**.

**Install:** Dependencies → Files → `lib\VL.NBody.CUDA.dll` (not public NuGet yet). Also need **VL.Stride** + **VL.Fuse**. Quit Gamma before `scripts\build_deploy.ps1`.

## Physics node patches (Jul 2026)

| Patch | Node | Max bodies / data |
|-------|------|-------------------|
| `GPU_NBodyGridFiled_StrideFuseTest.vl` | `NBodyGridFieldSimulation` | 66³ = 287 496 — **best general demo** |
| `GPU_NBodyGridFiled_LoadCSV.vl` | GridField + `NBodyCsvBufferLoader` | ~200k Forbes CSV — **best CSV demo** |
| `GPU_NBodyDirectPair_StrideFuseTest.vl` | `NBodyAllPairsSimulation` | 45³ = 91 125 |
| `GPU_NBodybarneshut_StrideFuseTest.vl` | `NBodyBarnesHutSimulation` | 36³ = 46 656 |

**Demo CSV (LoadCSV):** `data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv`  
(patch-relative: `..\..\data\custom\200kPosbasedOnForbesGeoSimulated_Velocities.csv`)

Wire `Graphics Device` → simulation node → Fuse `BufferIn` for positions. One link only — no ReadBack fan-out on that buffer.

Legacy: `GPU_StrideFuseTest.vl` (original combined workflow).

Credits / seminar sources: [`CREDITS.md`](../../CREDITS.md).
