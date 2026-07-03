$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$src = Join-Path $root "src\VL.NBody.CUDA"
$pkg = Join-Path $root "deployment\VL.NBody.CUDA"
$out = Join-Path $root "deployment\output"
$version = "0.2.0-alpha"

function Resolve-NuGetExe {
    if ($env:NUGET_EXE -and (Test-Path $env:NUGET_EXE)) { return $env:NUGET_EXE }
    $candidates = @(
        "C:\Program Files\vvvv\vvvv_gamma_7.2-win-x64\tools\NuGet.exe",
        "C:\Program Files\vvvv\vvvv_gamma_7.2-win-x64\packs\dependencies\tools\NuGet.exe"
    )
    foreach ($path in $candidates) {
        if (Test-Path $path) { return $path }
    }
    $onPath = Get-Command nuget -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    throw "NuGet.exe not found. Set NUGET_EXE or install Gamma 7.2."
}

$nuget = Resolve-NuGetExe
Write-Host "Using NuGet: $nuget"

& (Join-Path $root "scripts\build_deploy.ps1")

$dll = Join-Path $root "lib\VL.NBody.CUDA.dll"
$cub = Join-Path $root "lib\bh_cub_sort.dll"
if (-not (Test-Path $dll)) { throw "Missing: $dll" }

$libOut = Join-Path $pkg "lib\net8.0-windows"
$rtOut = Join-Path $pkg "runtimes\win-x64\native"
New-Item -ItemType Directory -Force -Path $libOut, $rtOut, (Join-Path $pkg "docs") | Out-Null

Copy-Item -Force $dll (Join-Path $libOut "VL.NBody.CUDA.dll")
if (Test-Path $cub) {
    Copy-Item -Force $cub (Join-Path $rtOut "bh_cub_sort.dll")
} else {
    Write-Warning "bh_cub_sort.dll not found — package will lack CUB radix sort."
}

Copy-Item -Force (Join-Path $src "VL.NBody.CUDA.vl") (Join-Path $pkg "VL.NBody.CUDA.vl")
if (Test-Path (Join-Path $pkg "help")) { Remove-Item -Recurse -Force (Join-Path $pkg "help") }
Copy-Item -Recurse -Force (Join-Path $src "help") (Join-Path $pkg "help")
Copy-Item -Force (Join-Path $pkg "docs\README.md") (Join-Path $pkg "docs\README.md") -ErrorAction SilentlyContinue
if (-not (Test-Path (Join-Path $pkg "docs\README.md"))) {
    Copy-Item -Force (Join-Path $src "README.md") (Join-Path $pkg "docs\README.md")
}

New-Item -ItemType Directory -Force -Path $out | Out-Null
& $nuget pack (Join-Path $pkg "VL.NBody.CUDA.nuspec") -OutputDirectory $out -Version $version -Properties Configuration=Release
Write-Host "Package: $out\VL.NBody.CUDA.$version.nupkg"
