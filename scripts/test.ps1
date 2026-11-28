$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }

Push-Location "$root\src\VistaDock.UI"
if (-not (Test-Path "node_modules")) {
    npm install
}
npm run build
Pop-Location

& $dotnet test "$root\VistaDock.sln" -c Release
