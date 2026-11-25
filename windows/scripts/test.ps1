# Builds and tests the portable layers, then (on Windows) builds the WinUI app too.
# No network calls, no API spend.
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
dotnet build Thambi.Portable.slnf -c Debug -nologo -v quiet
dotnet test Thambi.Portable.slnf -c Debug --no-build -nologo -v quiet
if ($IsWindows -or $env:OS -eq 'Windows_NT') {
    dotnet build src/Thambi.App/Thambi.App.csproj -c Debug -p:Platform=x64 -nologo -v quiet
}
