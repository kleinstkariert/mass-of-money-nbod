# Build CUDA kernels + VL.NBody.CUDA and deploy to lib\ (Gamma file reference).
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$libDir = Join-Path $root "lib"
$libDll = Join-Path $libDir "VL.NBody.CUDA.dll"
$libPdb = Join-Path $libDir "VL.NBody.CUDA.pdb"
$cubDll = Join-Path $libDir "bh_cub_sort.dll"
$objDll = Join-Path $root "src\VL.NBody.CUDA\obj\Release\VL.NBody.CUDA.dll"
$objPdb = Join-Path $root "src\VL.NBody.CUDA\obj\Release\VL.NBody.CUDA.pdb"

Write-Host "Quit vvvv Gamma before building (unlocks lib\VL.NBody.CUDA.dll)."
Write-Host ""

& (Join-Path $root "scripts\build_nbody_ptx.ps1")
if ($LASTEXITCODE -ne 0) { throw "CUDA kernel build failed" }

# Remove stale/corrupt deploy artifact (Nextcloud or file-lock can leave an 8 KB stub).
if (Test-Path $libDll) {
    $existing = (Get-Item $libDll).Length
    if ($existing -lt 100000) {
        Write-Host "Removing stale lib\VL.NBody.CUDA.dll ($existing bytes)..."
        Remove-Item -Force $libDll
    }
}

dotnet build (Join-Path $root "src\VL.NBody.CUDA\VL.NBody.CUDA.csproj") -c Release --no-incremental
if ($LASTEXITCODE -ne 0) { throw "VL.NBody.CUDA build failed" }

# Ensure lib\ has the real assembly (OutputPath should write here; force-copy if needed).
if (-not (Test-Path $libDll) -or (Get-Item $libDll).Length -lt 100000) {
    if (-not (Test-Path $objDll)) { throw "Built DLL missing at $objDll" }
    Write-Host "Copying Release build to lib\..."
    Copy-Item -Force $objDll $libDll
    if (Test-Path $objPdb) { Copy-Item -Force $objPdb $libPdb }
}

# Rebuild CUB sort after dotnet (Nextcloud sync can remove bh_cub_sort.dll mid-build).
& (Join-Path $root "scripts\build_bh_cub_sort.ps1")
if ($LASTEXITCODE -ne 0) { throw "bh_cub_sort.dll build failed" }

Start-Sleep -Milliseconds 300
if (-not (Test-Path $cubDll) -or (Get-Item $cubDll).Length -lt 100000) {
    throw "Deploy failed: lib\bh_cub_sort.dll missing or too small. Check Nextcloud sync / antivirus."
}

$final = Get-Item $libDll
if ($final.Length -lt 100000) {
    throw "Deploy failed: lib\VL.NBody.CUDA.dll is only $($final.Length) bytes (expected >100 KB)."
}

$cub = Get-Item $cubDll
Write-Host ""
Write-Host "Deployed: lib\VL.NBody.CUDA.dll ($($final.Length) bytes, $($final.LastWriteTime))"
Write-Host "Deployed: lib\bh_cub_sort.dll ($($cub.Length) bytes, $($cub.LastWriteTime))"
