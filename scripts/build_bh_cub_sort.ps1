$ErrorActionPreference = "Stop"
$nvcc = "C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.3\bin\nvcc.exe"
$cccl = "C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.3\include\cccl"
$srcDir = Join-Path $PSScriptRoot "..\src\VL.NBody.CUDA\kernels"
$libDir = Join-Path $PSScriptRoot "..\lib"
$src = Join-Path $srcDir "bh_cub_sort.cu"
$dll = Join-Path $libDir "bh_cub_sort.dll"

if (-not (Test-Path $nvcc)) { throw "nvcc not found at $nvcc" }
$vcvars = "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat"
if (-not (Test-Path $vcvars)) { throw "vcvars64.bat not found" }

New-Item -ItemType Directory -Force -Path $libDir | Out-Null

$cmd = "`"$vcvars`" && `"$nvcc`" --shared `"$src`" -o `"$dll`" -arch=sm_89 -std=c++17 -I`"$cccl`" -Xcompiler /Zc:preprocessor"
cmd /c $cmd
if ($LASTEXITCODE -ne 0) { throw "bh_cub_sort.dll build failed" }
Write-Host "Built: $dll"
