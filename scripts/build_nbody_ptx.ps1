$ErrorActionPreference = "Stop"
$nvcc = "C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.3\bin\nvcc.exe"
$src = Join-Path $PSScriptRoot "..\src\VL.NBody.CUDA\kernels"
$fatbin = Join-Path $src "nbody_kernels.fatbin"
$ptx = Join-Path $src "nbody_kernels.ptx"

if (-not (Test-Path $nvcc)) { throw "nvcc not found at $nvcc" }

$vcvars = "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat"
if (-not (Test-Path $vcvars)) { throw "vcvars64.bat not found" }

# Turing (2080 Ti) through Ada (4080). PTX compute_75 JITs forward for newer GPUs.
$gencode = @(
    "-gencode=arch=compute_75,code=sm_75",
    "-gencode=arch=compute_86,code=sm_86",
    "-gencode=arch=compute_89,code=sm_89",
    "-gencode=arch=compute_75,code=compute_75"
) -join " "

Push-Location $src
try {
    # Fatbin: multi-arch cubin + forward PTX (preferred at runtime)
    cmd /c "`"$vcvars`" && `"$nvcc`" --fatbin nbody_kernels.cu -o nbody_kernels.fatbin $gencode"
    if ($LASTEXITCODE -ne 0) { throw "nvcc fatbin failed" }
    Write-Host "Built: $fatbin"

    # PTX-only fallback image (compute_75) if fatbin missing from embed
    cmd /c "`"$vcvars`" && `"$nvcc`" --ptx nbody_kernels.cu -o nbody_kernels.ptx -arch=compute_75"
    if ($LASTEXITCODE -ne 0) { throw "nvcc ptx failed" }
    Write-Host "Built: $ptx"

    # Drop legacy sm_89-only cubin so it cannot be preferred over fatbin
    $legacyCubin = Join-Path $src "nbody_kernels.cubin"
    if (Test-Path $legacyCubin) {
        Remove-Item -Force $legacyCubin
        Write-Host "Removed legacy sm_89-only cubin: $legacyCubin"
    }

    $cubScript = Join-Path $PSScriptRoot "build_bh_cub_sort.ps1"
    if (Test-Path $cubScript) {
        & $cubScript
    }
}
finally {
    Pop-Location
}
