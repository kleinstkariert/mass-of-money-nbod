# Automated BH perf gate: build, motion check, benchmark (no Gamma).
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$artifacts = Join-Path $root "artifacts"
$history = Join-Path $artifacts "benchmark-history.txt"
$gateReport = Join-Path $artifacts "bh-perf-gate.txt"
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null

Write-Host "=== BH perf gate ===" -ForegroundColor Cyan
Get-Process NBodyValidate -ErrorAction SilentlyContinue | Stop-Process -Force
& (Join-Path $root "scripts\build_deploy.ps1")
if ($LASTEXITCODE -ne 0) { throw "build_deploy failed" }

$exe = Join-Path $root "src\NBodyValidate\bin\Release\net8.0-windows\NBodyValidate.exe"
dotnet build (Join-Path $root "src\NBodyValidate\NBodyValidate.csproj") -c Release -v q | Out-Null

Write-Host ""
Write-Host "--- motion 50k ---" -ForegroundColor Cyan
    & $exe --motion 50000 200
    if ($LASTEXITCODE -ne 0) { throw "motion check failed at 50k" }

    Write-Host ""
    Write-Host "--- benchmark ---" -ForegroundColor Cyan
    $benchOut = & $exe --bench 50000 100000 500000 2>&1 | Out-String
Write-Host $benchOut

$stamp = Get-Date -Format "yyyy-MM-dd HH:mm:ss"
$entry = @"
=== $stamp ===
$benchOut
"@
Add-Content -Path $history -Value $entry

if ($benchOut -match "sort=([^\r\n]+)") { $sort = $Matches[1].Trim() } else { $sort = "unknown" }
if ($benchOut -match "barnes-hut:\s+([\d,\.]+)\s+ms/step\s+\(([\d,\.]+)\s+steps/s\)") {
    $bh50Ms = [double]($Matches[1] -replace ',', '.')
    $bh50Fps = [double]($Matches[2] -replace ',', '.')
} else { throw "Could not parse 50k BH benchmark line" }

$bh100Ms = 0.0
$bh100Fps = 0.0
if ($benchOut -match "(?s)N=100000.*?barnes-hut:\s+([\d,\.]+)\s+ms/step\s+\(([\d,\.]+)\s+steps/s\)") {
    $bh100Ms = [double]($Matches[1] -replace ',', '.')
    $bh100Fps = [double]($Matches[2] -replace ',', '.')
}

$report = @"
bh-perf-gate $stamp
sort=$sort
motion50k=PASS
bh50k_ms=$bh50Ms bh50k_fps=$bh50Fps
bh100k_ms=$bh100Ms bh100k_fps=$bh100Fps
"@
Set-Content -Path $gateReport -Value $report

Write-Host ""
Write-Host "Gate summary:" -ForegroundColor Green
Write-Host "  sort: $sort"
Write-Host ("  50k BH:  {0:F2} ms/step ({1:F1} steps/s)" -f $bh50Ms, $bh50Fps)
Write-Host ("  100k BH: {0:F2} ms/step ({1:F1} steps/s)" -f $bh100Ms, $bh100Fps)
Write-Host "  report: $gateReport"
Write-Host "  history: $history"
