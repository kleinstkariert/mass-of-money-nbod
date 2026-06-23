# VL.NBody.CUDA

GPU N-body simulation nodes for **Mass of Money** (Schaufler).

## Nodes (`NBody.CUDA`)

| Node | Description |
|------|-------------|
| `NBodySimulation` | GPU simulation + `Positions Buffer` for Fuse |
| `Positions Buffer` | Stride structured float4 buffer (zero-copy render) |
| `Debug Readback` | Optional CPU spread (off by default) |
| `SetBodies` | Upload pos / vel / mass spreads |
| `Step` | `deltaTime`, `gravity`, `timeScale` |
| `ApplyImpulses` | Velocity kicks + `impulseStrength` |
| `GetPositions` | Readback spread (Fuse render bridge) |
| `IsGpuReady` | CUDA + PTX initialized |

Build: `scripts/build_nbody_ptx.ps1` then `dotnet build -c Release` → `lib/VL.NBody.CUDA.dll`

See `docs/gamma-integration.md` and `docs/PROJECT-BRIEF.md`.
