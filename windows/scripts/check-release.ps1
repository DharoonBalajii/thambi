# Looks through a Release build of Thambi before anybody gets it, and fails when it holds something
# that belongs on a developer's computer: code that is only for testing, the address of a test server,
# something that looks like a key, or a .env file.
#
#   dotnet build src/Thambi.App/Thambi.App.csproj -c Release -p:Platform=x64     (in the folder windows)
#   scripts/check-release.ps1                      the newest Release build in src/Thambi.App/bin
#   scripts/check-release.ps1 -Build C:\out        that folder, or that .msix file
#
# It only reads, and it never writes out what it found, only which kind of thing and in which file.
param([string]$Build = '')
$ErrorActionPreference = 'Stop'

if (-not $Build) {
    $bin = Join-Path $PSScriptRoot '../src/Thambi.App/bin'
    $newest = $null
    if (Test-Path $bin) {
        $newest = Get-ChildItem -Path $bin -Recurse -File -Filter 'Thambi.dll' |
            Where-Object { $_.FullName -match '[\\/]Release[\\/]' } |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
    }
    if (-not $newest) { Write-Host 'There is no Release build to look at. Build it first.'; exit 1 }
    $Build = $newest.DirectoryName
}

$unpacked = $null
$problems = New-Object System.Collections.Generic.List[string]
try {
    if (Test-Path $Build -PathType Leaf) {
        # An .msix is a zip file.
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $unpacked = Join-Path ([System.IO.Path]::GetTempPath()) ('thambi-release-' + [guid]::NewGuid().ToString('N'))
        [System.IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path $Build).Path, $unpacked)
        $folder = $unpacked
    }
    else { $folder = (Resolve-Path $Build).Path }

    $files = @(Get-ChildItem -Path $folder -Recurse -File -Force)
    # Without this an empty or a wrong folder would pass.
    if (-not ($files | Where-Object { $_.Name -eq 'Thambi.dll' })) {
        Write-Host 'Thambi.dll is not in there, so this is not a build of Thambi.'
        exit 1
    }

    foreach ($file in $files) {
        if ($file.Name -like '*.env' -or $file.Name -like '.env*') { $problems.Add("$($file.Name): a file with keys or addresses for development") }
    }

    # Capitals count in all of these.
    $forbidden = [ordered]@{
        'a switch that is only for testing'     = 'THAMBI_SENTRY_IN_DEBUG|ThambiDebug'
        # The sign-in listens on this PC at a port Windows picks, so "http://127.0.0.1:" without a number is right.
        'the address of a test server'          = 'https?://(localhost|127\.0\.0\.1|\[::1\]|10\.\d+\.\d+\.\d+|192\.168\.\d+\.\d+):\d|https?://([a-z0-9-]+\.)*(staging|test|dev)[.-][a-z0-9.-]+\.[a-z]{2,}|[a-z0-9-]+\.(workers\.dev|ngrok\.io|ngrok-free\.app|trycloudflare\.com)'
        # The same shapes as in .github/workflows/checks.yml, and Thambi's own.
        'something that looks like a key'       = 'sk-or-v1-[0-9a-f]{20}|sk-ant-[A-Za-z0-9_-]{20}|ntn_[A-Za-z0-9]{20}|secret_[A-Za-z0-9]{30}|AKIA[0-9A-Z]{16}|-----BEGIN [A-Z ]*PRIVATE KEY|thb_[A-Za-z0-9_-]{30}|(API_KEY|TOKEN|SECRET)[ \t]*=[ \t]*[A-Za-z0-9_-]{16}'
        # INV-ABCD-EFGH-JKLM is the example in the box for it.
        'something that looks like an invite'   = 'INV-(?!ABCD-EFGH-JKLM)[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}'
    }
    # What the compiler writes into a program made with "-c Debug": [Debuggable] with 0x107.
    $debugMark = "\x08\x01\x00\x07\x01\x00\x00\x00\x00"

    # Thambi's own programs, and everything that is text. Not the programs of others.
    $own = $files | Where-Object {
        $_.Name -match '^(Thambi|ThirdParty)[A-Za-z.]*\.(dll|exe|pri)$' -or $_.Name -eq 'resources.pri' -or
        $_.Extension -in '.json', '.xml', '.config', '.txt', '.md', '.ini', '.props', '.appxmanifest', '.xbf'
    }
    $bytesAsText = [System.Text.Encoding]::GetEncoding(28591)
    foreach ($file in $own) {
        $bytes = [System.IO.File]::ReadAllBytes($file.FullName)
        # Names in a .NET program take one byte a letter; its texts take two, and begin at an even or an odd place.
        $texts = @($bytesAsText.GetString($bytes), [System.Text.Encoding]::Unicode.GetString($bytes))
        if ($bytes.Length -gt 1) { $texts += [System.Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1) }
        foreach ($what in $forbidden.Keys) {
            foreach ($text in $texts) {
                if ($text -cmatch $forbidden[$what]) { $problems.Add("$($file.Name): $what"); break }
            }
        }
        if ($file.Name -match '^Thambi.*\.dll$' -and $texts[0] -cmatch $debugMark) { $problems.Add("$($file.Name): made with -c Debug") }
    }
}
finally {
    if ($unpacked -and (Test-Path $unpacked)) { Remove-Item -Path $unpacked -Recurse -Force }
}

if ($problems.Count -gt 0) {
    Write-Host 'This build must not go out:'
    foreach ($problem in $problems) { Write-Host "  $problem" }
    exit 1
}
Write-Host "Nothing of ours is left in it that should not be: $($files.Count) files looked at."
exit 0
