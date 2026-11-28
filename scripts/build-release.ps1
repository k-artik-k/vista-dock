param(
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }

Write-Host "[1/3] Building VistaDock.UI TypeScript bundle..."
Push-Location "$root\src\VistaDock.UI"
if (-not (Test-Path "node_modules")) {
    npm install
}
npm run build
Pop-Location

$publishOut = "$root\publish\win-x64"
if (Test-Path $publishOut) { Remove-Item $publishOut -Recurse -Force }

Write-Host "[2/3] Publishing VistaDock (Release win-x64)..."
$scFlag = if ($FrameworkDependent) { "false" } else { "true" }
& $dotnet publish "$root\src\VistaDock.Host\VistaDock.Host.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained $scFlag `
    -o $publishOut

Write-Host "[3/3] Release output ready at: $publishOut"
Get-ChildItem $publishOut | Select-Object Name, Length
