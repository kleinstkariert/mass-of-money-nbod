$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$src = Join-Path $root "src\VL.NBody.CUDA"
$out = Join-Path $root "deployment\output"

function Resolve-NuGetExe {
    if ($env:VL_NUGET_EXE -and (Test-Path $env:VL_NUGET_EXE)) {
        return $env:VL_NUGET_EXE
    }

    $gammaCandidates = @(
        "C:\Program Files\vvvv\vvvv_gamma_7.2-win-x64\tools\NuGet.exe",
        "C:\Program Files\vvvv\vvvv_gamma_7.2-win-x64\packs\dependencies\tools\NuGet.exe"
    )
    foreach ($candidate in $gammaCandidates) {
        if (Test-Path $candidate) {
            return $candidate
        }
    }

    $cmd = Get-Command nuget -ErrorAction SilentlyContinue
    if ($cmd) {
        return $cmd.Source
    }

    throw @"
nuget.exe not found.

Gamma ships NuGet at:
  C:\Program Files\vvvv\vvvv_gamma_7.2-win-x64\tools\NuGet.exe

Set VL_NUGET_EXE to your nuget.exe path, or run this script from Gamma's commandline.
"@
}

$nuget = Resolve-NuGetExe
Write-Host "Using NuGet: $nuget"

Push-Location $src
dotnet build -c Release
Pop-Location

New-Item -ItemType Directory -Force -Path $out | Out-Null
& $nuget pack (Join-Path $root "deployment\VL.NBody.CUDA.nuspec") -OutputDirectory $out -Version 0.1.0-alpha -Properties Configuration=Release
Write-Host "Package: $out\VL.NBody.CUDA.0.1.0-alpha.nupkg"
