# VL.NBody.CUDA

Gamma nodes for **Mass of Money** N-body simulation.

## Nodes (`NBody.CUDA` category)

| Node | Description |
|------|-------------|
| `NBodySimulation` | Holds 2-body state |
| `ResetTwoBody` | Initial conditions from `data/samples/two-body.csv` |
| `Step` | Advance simulation by `timeStep` |
| `GetPositions` / `GetVelocities` | Spread outputs for rendering |
| `Separation` | Distance between bodies (debug) |
| `UsesCuda` | GPU path active (future) |

Build: `dotnet build -c Release` → `lib/VL.NBody.CUDA.dll`

See `docs/gamma-integration.md` for Gamma setup.
