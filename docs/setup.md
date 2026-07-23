# Setup

## Verified environment

| Component | Version |
|-----------|---------|
| GPU | NVIDIA GeForce RTX 4080 Laptop (12 GB) |
| Driver | Studio 610.62 |
| CUDA | 13.3 |
| Gamma | 7.2 / 7.3 |
| VL.Nvidia.CUDA | 0.2.3 |

## CUDA Toolkit PATH

After installing CUDA, `nvcc` may not be on PATH until you restart the terminal or add:

```
C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.3\bin
```

Verify: `nvcc --version`

## Visual Studio C++ (required to compile CUDA)

CUDA on Windows uses Microsoft's `cl.exe` host compiler. Your VS install must include:

**Desktop development with C++**

Verify in a new terminal:

```powershell
where cl
```

If missing, open **Visual Studio Installer** → Modify → check **Desktop development with C++** → Install.

Then build the two-body sanity test:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build_two_body_sanity.ps1
```

## Gamma NuGet

From the Gamma command line:

```
nuget install VL.Nvidia.CUDA
```

Help patches: press **F1** → search `Nvidia.CUDA`.

## Build order (developers)

1. `scripts\build_deploy.ps1` → `lib\VL.NBody.CUDA.dll` (quit Gamma first)
2. Optional regression: `scripts\validate_physics.ps1` (headless GPU check; not required for student patches)
3. Test with patches in `gamma/tests/`

Students: see the main [README](../README.md) — use the file reference to `lib\`, not NuGet, until the public package milestone is done.
