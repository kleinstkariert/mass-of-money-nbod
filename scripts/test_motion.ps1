# Headless BH motion sandbox (no Gamma). Usage: scripts\test_motion.ps1 [N] [steps]
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$n = if ($args.Count -gt 0) { [int]$args[0] } else { 50000 }
$steps = if ($args.Count -gt 1) { [int]$args[1] } else { 200 }

dotnet build (Join-Path $root "src\NBodyValidate\NBodyValidate.csproj") -c Release -v q
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

$exe = Join-Path $root "src\NBodyValidate\bin\Release\net8.0-windows\NBodyValidate.exe"
& $exe --motion $n $steps
exit $LASTEXITCODE
