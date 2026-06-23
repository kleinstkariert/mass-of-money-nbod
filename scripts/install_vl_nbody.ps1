$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$packScript = Join-Path $PSScriptRoot "pack_vl_nbody.ps1"
$dll = Join-Path $root "lib\VL.NBody.CUDA.dll"

& $packScript

if (-not (Test-Path $dll)) {
    throw "Build output missing: $dll"
}

Write-Host ""
Write-Host "DLL built:"
Write-Host "  $dll"
Write-Host ""
Write-Host "IMPORTANT: Do NOT add Dependencies -> VL Nugets -> VL.NBody.CUDA"
Write-Host "That VL nuget breaks Gamma compilation in this project."
Write-Host ""
Write-Host "Use this instead in Gamma:"
Write-Host "  1. Quit Gamma completely"
Write-Host "  2. Start Gamma normally (no --package-repositories flags)"
Write-Host "  3. Dependencies -> Files -> Add Existing -> select:"
Write-Host "     $dll"
Write-Host "  4. Node browser -> search: NBodySimulation"
Write-Host ""
Write-Host "If RandomSpread was broken: remove VL.NBody.CUDA from Dependencies first, then restart."
