$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$src = Join-Path $root "src\VL.NBody.CUDA"
$out = Join-Path $root "deployment\output"

Push-Location $src
dotnet build -c Release
Pop-Location

New-Item -ItemType Directory -Force -Path $out | Out-Null
nuget pack (Join-Path $root "deployment\VL.NBody.CUDA.nuspec") -OutputDirectory $out -Version 0.1.0-alpha -Properties Configuration=Release
Write-Host "Package: $out\VL.NBody.CUDA.0.1.0-alpha.nupkg"
