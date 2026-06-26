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

**This does not read your Gamma Average IOBox.** It computes the same mass-weighted centroid on GPU and compares BH vs all-pairs trajectories.

**Corner collapse signal:** `cornerBias` in the report — large **delta** between BH and pairs means corner collapse. Small drift on both is normal.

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
