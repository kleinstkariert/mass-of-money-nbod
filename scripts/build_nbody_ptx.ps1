$ErrorActionPreference = "Stop"
$nvcc = "C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.3\bin\nvcc.exe"
$src = Join-Path $PSScriptRoot "..\src\VL.NBody.CUDA\kernels"
$ptx = Join-Path $src "nbody_kernels.ptx"

if (-not (Test-Path $nvcc)) { throw "nvcc not found at $nvcc" }

$vcvars = "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat"
if (-not (Test-Path $vcvars)) { throw "vcvars64.bat not found" }

Push-Location $src
try {
    cmd /c "`"$vcvars`" && `"$nvcc`" --ptx nbody_kernels.cu -o nbody_kernels.ptx -arch=sm_89"
    if ($LASTEXITCODE -ne 0) { throw "nvcc failed" }
    Write-Host "Built: $ptx"
}
finally {
    Pop-Location
}
