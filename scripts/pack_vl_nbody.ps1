$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$src = Join-Path $root "src\VL.NBody.CUDA"
$out = Join-Path $root "deployment\output"

function Resolve-NuGetExe {
    if ($env:NUGET_EXE -and (Test-Path $env:NUGET_EXE)) {
        return $env:NUGET_EXE
    }

    $candidates = @(
        "C:\Program Files\vvvv\vvvv_gamma_7.2-win-x64\tools\NuGet.exe",
        "C:\Program Files\vvvv\vvvv_gamma_7.2-win-x64\packs\dependencies\tools\NuGet.exe"
    )

    foreach ($path in $candidates) {
        if (Test-Path $path) {
            return $path
        }
    }

    $onPath = Get-Command nuget -ErrorAction SilentlyContinue
    if ($onPath) {
        return $onPath.Source
    }

    throw @"
NuGet.exe not found.

Options:
  1. Run this script from Gamma's commandline (has NuGet on PATH), or
  2. Set NUGET_EXE to your NuGet.exe path, or
  3. Install Gamma 7.2 at the default path (tools\NuGet.exe).
"@
}

$nuget = Resolve-NuGetExe
Write-Host "Using NuGet: $nuget"

Push-Location $src
dotnet build -c Release
Pop-Location

$dll = Join-Path $root "lib\VL.NBody.CUDA.dll"
if (-not (Test-Path $dll)) {
    throw "Build output missing: $dll"
}

$sourceRoot = Join-Path $root "deployment\VL.NBody.CUDA"
$libOut = Join-Path $sourceRoot "lib\net8.0-windows8.0"
New-Item -ItemType Directory -Force -Path $libOut | Out-Null
Copy-Item -Force $dll (Join-Path $libOut "VL.NBody.CUDA.dll")
Copy-Item -Force (Join-Path $src "VL.NBody.CUDA.vl") (Join-Path $sourceRoot "VL.NBody.CUDA.vl")
if (Test-Path (Join-Path $sourceRoot "help")) { Remove-Item -Recurse -Force (Join-Path $sourceRoot "help") }
Copy-Item -Recurse -Force (Join-Path $src "help") (Join-Path $sourceRoot "help")
New-Item -ItemType Directory -Force -Path (Join-Path $sourceRoot "docs") | Out-Null
Copy-Item -Force (Join-Path $src "docs\README.md") (Join-Path $sourceRoot "docs\README.md")

New-Item -ItemType Directory -Force -Path $out | Out-Null
& $nuget pack (Join-Path $root "deployment\VL.NBody.CUDA\VL.NBody.CUDA.nuspec") -OutputDirectory $out -Version 0.1.0-alpha -Properties Configuration=Release
Write-Host "Package: $out\VL.NBody.CUDA.0.1.0-alpha.nupkg"
