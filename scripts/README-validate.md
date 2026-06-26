# Physics validation (no Gamma)

Run from **repository root** (`mass-of-money-nbod`):

```powershell
.\scripts\validate_physics.ps1
```

Optional body counts:

```powershell
.\scripts\validate_physics.ps1 4096 8192 16384
```

**What it does**

1. Builds `src\NBodyValidate\NBodyValidate.exe`
2. Runs Barnes–Hut vs all-pairs on GPU with:
   - `grid` profile (regular lattice)
   - `gamma` profile (matches `GPU_StrideFuseTest.vl`: RandomSpread box 10³, seed 5, gravity 3, time scale 3, dt 0.0016, softening 1)
3. Writes `artifacts\validation-report.txt`
4. Exit **0** = pass, **1** = fail

**Pass criteria (10 seconds, ~2084 steps at gamma dt×timeScale):**

- Mass-weighted **COM drift** from start must stay **&lt; 0.1** for **both** BH and all-pairs
- BH and all-pairs COM must agree within **0.05**
- All three COM components drifting strongly negative (or positive) together = **corner collapse**

**This does not read your Gamma Average IOBox.** It computes mass-weighted COM on GPU.

**Corner collapse signal in Gamma:** `Position Average` or readback average with **all three components** far below zero (e.g. −12, −11, −9) while the cloud started near the origin.

**Before running:** quit Gamma (unlocks `lib\VL.NBody.CUDA.dll`). After code changes also run:

```powershell
.\scripts\build_nbody_ptx.ps1
dotnet build src\VL.NBody.CUDA\VL.NBody.CUDA.csproj -c Release
```

## Gamma trace (optional)

Set env var before starting Gamma:

```
NBODY_TRACE_PATH=C:\path\to\artifacts\gamma-trace.tsv
```

`NBodySimulation` appends centroid + corner bias each frame (new pins: `Position Average`, `Corner Bias` — optional, no patch edit required for trace).
