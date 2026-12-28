$ErrorActionPreference = "Stop"
$env:PATH = "C:\Program Files\dotnet;$env:PATH"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Write-Host "Starting SeaCombat Workbench on http://localhost:5050 ..." -ForegroundColor Cyan
Write-Host "Press Ctrl+C to stop." -ForegroundColor DarkGray
& "C:\Program Files\dotnet\dotnet.exe" run --project "$root\src\SeaCombat.Workbench\SeaCombat.Workbench.csproj" -c Release -- --data "$root\data" --urls "http://localhost:5050"
