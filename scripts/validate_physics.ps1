$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent

Write-Host "Repo root: $root"
Write-Host "Quit Gamma first if DLL build fails (file lock on lib\VL.NBody.CUDA.dll)."
Write-Host ""

Write-Host "Building CUDA + validation..."
& (Join-Path $root "scripts\build_nbody_ptx.ps1")
if ($LASTEXITCODE -ne 0) { throw "PTX build failed" }

dotnet build (Join-Path $root "src\VL.NBody.CUDA\VL.NBody.CUDA.csproj") -c Release
if ($LASTEXITCODE -ne 0) { throw "VL.NBody.CUDA build failed" }

dotnet build (Join-Path $root "src\NBodyValidate\NBodyValidate.csproj") -c Release
if ($LASTEXITCODE -ne 0) { throw "NBodyValidate build failed" }

$exe = Join-Path $root "src\NBodyValidate\bin\Release\net8.0-windows\NBodyValidate.exe"
if (-not (Test-Path $exe)) { throw "NBodyValidate.exe not found at $exe" }

Write-Host ""
Write-Host "Running validation (grid + gamma profiles)..."
& $exe @args
exit $LASTEXITCODE
