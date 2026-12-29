# Builds and tests the portable layers, then (on Windows) builds the WinUI app too.
# Restore may contact NuGet. Tests use no paid APIs.
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    # Windows PowerShell does not apply ErrorActionPreference to native exit codes.
    dotnet build Thambi.Portable.slnf -c Debug -nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Portable build failed (exit $LASTEXITCODE)." }
    dotnet test Thambi.Portable.slnf -c Debug --no-build -nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Windows tests failed (exit $LASTEXITCODE)." }
    if ($IsWindows -or $env:OS -eq 'Windows_NT') {
        dotnet test tests/Thambi.Windows.Tests -c Debug -nologo -v minimal
        if ($LASTEXITCODE -ne 0) { throw "Windows integration tests failed (exit $LASTEXITCODE)." }
        dotnet build src/Thambi.App/Thambi.App.csproj -c Debug -p:Platform=x64 -nologo -v minimal
        if ($LASTEXITCODE -ne 0) { throw "WinUI build failed (exit $LASTEXITCODE)." }
    }
} finally {
    Pop-Location
}
