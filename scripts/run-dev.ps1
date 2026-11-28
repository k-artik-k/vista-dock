param(
    [switch]$CheckEnvironment,
    [switch]$OpenSettings
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$env:DOTNET_ROOT = "$env:LOCALAPPDATA\Microsoft\dotnet"
$dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }

Write-Host "[1/2] Building VistaDock.UI TypeScript bundle..."
Push-Location "$root\src\VistaDock.UI"
if (-not (Test-Path "node_modules")) {
    npm install
}
npm run build
Pop-Location

$argsList = @()
if ($CheckEnvironment) { $argsList += "--check-environment" }
if ($OpenSettings) { $argsList += "--settings" }

Write-Host "[2/2] Running VistaDock.Host..."
& $dotnet run --project "$root\src\VistaDock.Host\VistaDock.Host.csproj" -- @argsList
