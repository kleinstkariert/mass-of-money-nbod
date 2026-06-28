$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$exe = Join-Path $root "src\NBodyValidate\bin\Release\net8.0-windows\NBodyValidate.exe"
if (-not (Test-Path $exe)) {
    dotnet build (Join-Path $root "src\NBodyValidate\NBodyValidate.csproj") -c Release | Out-Null
}
$counts = if ($args.Count -gt 0) { $args } else { @("50000", "100000") }
& $exe --bench @counts
exit $LASTEXITCODE
