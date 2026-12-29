# Local packaging only. Supply a trusted certificate from CurrentUser\My for distribution.
[CmdletBinding(DefaultParameterSetName='Signed')]
param(
    [Parameter(Mandatory, ParameterSetName='Signed')]
    [ValidatePattern('^[A-Fa-f0-9]{40}$')][string]$Thumbprint,
    [Parameter(Mandatory, ParameterSetName='Inspection')][switch]$Unsigned,
    [ValidateSet('x64','ARM64')][string]$Architecture = 'x64',
    [uri]$UpdateBase
)
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    $manifest = [xml](Get-Content src/Thambi.App/Package.appxmanifest -Raw)
    $identity = $manifest.Package.Identity
    $runtime = 'win-' + $Architecture.ToLowerInvariant()
    $properties = @("-p:Platform=$Architecture", '-p:GenerateAppxPackageOnBuild=true', '-p:AppxBundle=Never')
    if ($Unsigned) {
        $properties += '-p:AppxPackageSigningEnabled=false'
    } else {
        $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$Thumbprint"
        if (!$cert.HasPrivateKey -or $cert.Subject -ne $identity.Publisher -or $cert.NotAfter -le (Get-Date) -or $cert.NotBefore -gt (Get-Date)) {
            throw "A current code-signing certificate matching $($identity.Publisher) is required."
        }
        $properties += @('-p:AppxPackageSigningEnabled=true', "-p:PackageCertificateThumbprint=$Thumbprint")
    }
    if ($UpdateBase) {
        if (!$UpdateBase.IsAbsoluteUri -or $UpdateBase.Scheme -ne 'https' -or $UpdateBase.UserInfo -or
            $UpdateBase.Query -or $UpdateBase.Fragment -or $UpdateBase.AbsoluteUri -match '[,;]') {
            throw 'Use a public HTTPS directory without credentials, query or fragment.'
        }
        $properties += @('-p:GenerateAppInstallerFile=true', "-p:AppInstallerUri=$($UpdateBase.AbsoluteUri.TrimEnd('/'))",
            '-p:AppInstallerUpdateFrequency=1', '-p:HoursBetweenUpdateChecks=6')
    }
    $output = Join-Path $PWD ("artifacts/" + $runtime + '-' + [guid]::NewGuid().ToString('N').Substring(0,8))
    $properties += "-p:AppxPackageDir=$output/"
    dotnet publish src/Thambi.App -c Release -r $runtime --self-contained true @properties
    if ($LASTEXITCODE -ne 0) { throw "Publishing failed (exit $LASTEXITCODE)." }
    $package = @(Get-ChildItem $output -Recurse -Filter 'Thambi*.msix')
    if ($package.Count -ne 1) { throw 'Expected one application MSIX.' }
    if (!$Unsigned) {
        $signature = Get-AuthenticodeSignature -LiteralPath $package[0].FullName
        if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne $Thumbprint) {
            throw 'Package signature verification failed.'
        }
    }
    if ($UpdateBase -and !(Get-ChildItem $output -Recurse -Filter '*.appinstaller')) {
        throw 'Missing App Installer update manifest.'
    }
    Get-FileHash -LiteralPath $package[0].FullName -Algorithm SHA256
    Write-Output "Local artifacts in $output"
} finally {
    Pop-Location
}
