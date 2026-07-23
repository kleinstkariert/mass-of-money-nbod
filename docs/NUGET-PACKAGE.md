# NuGet package structure

**Status:** packaging layout exists; **public / VL Nugets install is not acceptance-tested yet.** Supported workflow remains **Dependencies → Files → `lib\VL.NBody.CUDA.dll`**. See main README status checklist.

Target: publishable **VL.NBody.CUDA** package per [Gray Book — Creating](https://thegraybook.vvvv.org/reference/extending/creating.html).

## Layout (`deployment/VL.NBody.CUDA/`)

```
VL.NBody.CUDA.nuspec      # package metadata + file list
VL.NBody.CUDA.vl          # entry point (forward dependency on DLL)
lib/net8.0-windows/       # VL.NBody.CUDA.dll (managed)
runtimes/win-x64/native/  # bh_cub_sort.dll (native CUB sort)
help/                     # Explanation_*.vl, HowTo_*.vl, help.xml
docs/README.md            # package readme (shown on nuget.org)
```

## What was missing (pre-branch)

| Item | Status on `feature/nuget-package` |
|------|-----------------------------------|
| `.nuspec` + `.vl` pair | Updated to Gamma 7.2 / 7.3 / VL.Core 2025.7.2 lineage |
| `lib/` TFM path | `net8.0-windows` (matches csproj) |
| Native `bh_cub_sort.dll` | Added under `runtimes/win-x64/native/` |
| Help patches | `Explanation_PhysicsAlgorithms`, `HowTo_InitialConditions` |
| `pack_vl_nbody.ps1` | Copies DLL + native + help |
| NuGet dependency metadata | `VL.Core` 2025.7.2 in nuspec |
| No `.csproj` in `.vl` | Entry `.vl` only forwards DLL ✓ |

## Not in package (by design)

- CUDA cubin — embedded in managed DLL
- Gamma test patches — stay in repo `gamma/tests/`
- Source C# — optional; binary nuget preferred for CUDA build toolchain

## Build package

```powershell
scripts\build_deploy.ps1
scripts\pack_vl_nbody.ps1
# → deployment\output\VL.NBody.CUDA.0.2.0-alpha.nupkg
```

## Publish

See [Publishing](https://thegraybook.vvvv.org/reference/extending/publishing.html). Set `NUGET_API_KEY`, then:

```powershell
nuget push deployment\output\VL.NBody.CUDA.0.2.0-alpha.nupkg -Source https://api.nuget.org/v3/index.json -ApiKey %NUGET_API_KEY%
```

Or add GitHub Actions workflow (template: [VL.Nuget.Template](https://github.com/domjancik/VL.Nuget.Template)).

## Source nuget (dev)

Point Gamma package repository at `deployment/` folder; Gamma loads `VL.NBody.CUDA` as source nuget when both `.nuspec` and `.vl` are present.
