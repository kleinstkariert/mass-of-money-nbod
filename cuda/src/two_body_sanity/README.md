# Two-body CUDA sanity test

Minimal GPU test based on the **tiled shared-memory kernel** pattern from `cuda/reference/AllPairs_N2/BarnzNhutt_tiled.cu` (GPU Gems Ch. 31).

Uses the same initial conditions as `data/samples/two-body.csv` in normalized units (G=1, mass=1).

## Why not build the reference file directly?

`BarnzNhutt_tiled.cu` assumes **32k+ bodies** with 1024-thread tiles. With `NUM_BODIES=2` it reads out-of-bounds GPU memory. This test uses the same kernel structure with bounds-safe block sizing.

## Build (Windows)

Requires **Visual Studio C++ workload** (`cl.exe` must be on PATH).

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build_two_body_sanity.ps1
```

Or from a **x64 Native Tools Command Prompt for VS**:

```powershell
cd cuda\src\two_body_sanity
nvcc two_body_tiled.cu -std=c++11 -O2 -o two_body_sanity.exe
.\two_body_sanity.exe
```

## Expected output

- Initial/final positions and velocities printed
- Separation distance after 100 steps
- `Sanity test PASSED (no CUDA errors, state evolved)`
