$ErrorActionPreference = "Stop"
$src = Join-Path $PSScriptRoot "..\cuda\src\two_body_sanity"
$out = Join-Path $src "two_body_sanity.exe"
$nvcc = "C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.3\bin\nvcc.exe"
$vcvarsCandidates = @(
    "${env:ProgramFiles}\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat",
    "${env:ProgramFiles}\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat",
    "${env:ProgramFiles}\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat",
    "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"
)

if (-not (Test-Path $nvcc)) { throw "nvcc not found at $nvcc" }

$vcvars = $vcvarsCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $vcvars) {
    throw @"
MSVC compiler environment not found (cl.exe).

Install Visual Studio workload: 'Desktop development with C++'
Then re-run this script, or build from 'x64 Native Tools Command Prompt for VS'.
"@
}

Push-Location $src
try {
    cmd /c "`"$vcvars`" && `"$nvcc`" two_body_tiled.cu -std=c++11 -O2 -o two_body_sanity.exe"
    if ($LASTEXITCODE -ne 0) { throw "nvcc build failed with exit code $LASTEXITCODE" }
    Write-Host "Built: $out"
    & .\two_body_sanity.exe
    if ($LASTEXITCODE -ne 0) { throw "Sanity test executable failed with exit code $LASTEXITCODE" }
}
finally {
    Pop-Location
}
