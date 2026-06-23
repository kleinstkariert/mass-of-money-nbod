# VL.NBody.CUDA

GPU N-body simulation nodes for **Mass of Money** (Schaufler).

## Nodes (`NBody.CUDA`)

| Node | Description |
|------|-------------|
| `NBodySimulation` | GPU simulation state |
| `SetRingTest` | Ring layout for sanity (default N=512) |
| `SetBodies` | Upload pos / vel / mass spreads |
| `Step` | `deltaTime`, `gravity`, `timeScale` |
| `ApplyImpulses` | Velocity kicks + `impulseStrength` |
| `GetPositions` | Readback spread (Fuse render bridge) |
| `IsGpuReady` | CUDA + PTX initialized |

Build: `scripts/build_nbody_ptx.ps1` then `dotnet build -c Release` → `lib/VL.NBody.CUDA.dll`

See `docs/gamma-integration.md` and `docs/PROJECT-BRIEF.md`.
