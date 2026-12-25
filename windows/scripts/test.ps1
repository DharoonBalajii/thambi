# Builds and tests the portable layers, then (on Windows) builds the WinUI app too.
# No network calls, no API spend. It stops at the first of the three that fails.
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')

# $ErrorActionPreference does not notice when a program like dotnet fails, only its exit code does.
function Stop-OnFailure([string]$What) {
    if ($LASTEXITCODE -ne 0) { Write-Host "$What did not succeed. The reason is above."; exit $LASTEXITCODE }
}

dotnet build Thambi.Portable.slnf -c Debug -nologo -v quiet
Stop-OnFailure 'Building the parts without windows'
dotnet test Thambi.Portable.slnf -c Debug --no-build -nologo
Stop-OnFailure 'The tests'
if ($IsWindows -or $env:OS -eq 'Windows_NT') {
    dotnet build src/Thambi.App/Thambi.App.csproj -c Debug -p:Platform=x64 -nologo -v quiet
    Stop-OnFailure 'Building the app'
}
Write-Host 'Everything was built and every test passed.'
