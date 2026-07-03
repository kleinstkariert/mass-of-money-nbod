# Gamma test patches

See **`docs/gamma-integration.md`** and **`docs/PERFORMANCE-OUTCOMES.md`**.

## Physics node patches (Jul 2026)

| Patch | Node | Max bodies (GridSpread) |
|-------|------|-------------------------|
| `GPU_NBodyDirectPair_StrideFuseTest.vl` | `NBodyAllPairsSimulation` | 45³ = 91 125 |
| `GPU_NBodyGridFiled_StrideFuseTest.vl` | `NBodyGridFieldSimulation` | 66³ = 287 496 |
| `GPU_NBodybarneshut_StrideFuseTest.vl` | `NBodyBarnesHutSimulation` | 36³ = 46 656 |

Wire `Graphics Device` → simulation node → Fuse `BufferIn` for positions.

Legacy: `GPU_StrideFuseTest.vl` (original combined workflow).

Deploy DLLs first: `scripts\build_deploy.ps1` from repo root (quit Gamma).
