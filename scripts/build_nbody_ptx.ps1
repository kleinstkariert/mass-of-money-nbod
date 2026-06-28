$ErrorActionPreference = "Stop"
$nvcc = "C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.3\bin\nvcc.exe"
$src = Join-Path $PSScriptRoot "..\src\VL.NBody.CUDA\kernels"
$cubin = Join-Path $src "nbody_kernels.cubin"
$ptx = Join-Path $src "nbody_kernels.ptx"

if (-not (Test-Path $nvcc)) { throw "nvcc not found at $nvcc" }

$vcvars = "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat"
if (-not (Test-Path $vcvars)) { throw "vcvars64.bat not found" }

Push-Location $src
try {
    # CUBIN: native sm_89 machine code — no driver JIT (preferred for Gamma)
    cmd /c "`"$vcvars`" && `"$nvcc`" --cubin nbody_kernels.cu -o nbody_kernels.cubin -arch=sm_89"
    if ($LASTEXITCODE -ne 0) { throw "nvcc cubin failed" }
    Write-Host "Built: $cubin"

    # PTX fallback: virtual arch for driver JIT if cubin missing at runtime
    cmd /c "`"$vcvars`" && `"$nvcc`" --ptx nbody_kernels.cu -o nbody_kernels.ptx -arch=compute_89"
    if ($LASTEXITCODE -ne 0) { throw "nvcc ptx failed" }
    Write-Host "Built: $ptx"

    $cubScript = Join-Path $PSScriptRoot "build_bh_cub_sort.ps1"
    if (Test-Path $cubScript) {
        & $cubScript
    }
}
finally {
    Pop-Location
}
