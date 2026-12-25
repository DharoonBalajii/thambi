# How much memory Thambi uses, and how busy it is, at five moments (scripts/measure-memory.sh on the
# Mac). Start Thambi, then start this in PowerShell: it says what to do, waits for Enter, measures
# for ten seconds and prints a table at the end. It only looks. It changes nothing, in Thambi or
# anywhere else.
#
#   powershell -ExecutionPolicy Bypass -File windows\scripts\measure-memory.ps1
#
# Working set: the memory it has in use right now. Private bytes: what it has asked Windows for and
# shares with nobody. The targets are those of item 62 and item 73 in LEFT-TO-BUILD.md.
param([string]$Name = 'Thambi')
$ErrorActionPreference = 'Stop'

# The newest one when there are several. Read again each time: it is started again on the way.
function Get-Measured { Get-Process -Name $Name -ErrorAction SilentlyContinue | Sort-Object StartTime -Descending | Select-Object -First 1 }
function Get-Megabytes([long]$Bytes) { [math]::Round($Bytes / 1000000) }

if (-not (Get-Measured)) {
    Write-Host "$Name is not running. Start it first, then start this again."
    exit 1
}

$moments = @(
    @{ Title = 'Just started'; Target = 80; Do = 'Quit Thambi from its icon by the clock, start it again, close its window, wait a minute' },
    @{ Title = 'Study window open'; Target = 0; Do = 'Open the study window and look at a page or two' },
    @{ Title = 'After a spoken question'; Target = 250; Do = 'Ask a question out loud and wait until Thambi has finished speaking' },
    @{ Title = 'With a library of 200 files'; Target = 0; Do = 'Have about 200 files in the library and search for something' },
    @{ Title = 'After 30 idle minutes'; Target = 80; Do = 'Close the study window and leave Thambi alone for 30 minutes' }
)

Write-Host 'Five moments, one after the other. Enter measures, s and Enter leaves one out.'
$rows = foreach ($moment in $moments) {
    Write-Host ''
    Write-Host "$($moment.Title): $($moment.Do)."
    $answer = Read-Host 'Press Enter when that is done'
    if ($answer -like 's*') { continue }
    $process = Get-Measured
    if (-not $process) { Write-Host "$Name is not running, so I stop here."; break }
    Write-Host 'Measuring for ten seconds. Leave Thambi alone.'
    $before = $process.TotalProcessorTime
    Start-Sleep -Seconds 10
    $process.Refresh()
    if ($process.HasExited) { Write-Host "$Name was closed, so I stop here."; break }
    $now = Get-Megabytes $process.WorkingSet64
    $most = Get-Megabytes $process.PeakWorkingSet64
    $target = ''
    $met = ''
    if ($moment.Target -gt 0) {
        # While answering is the most it has used; at rest is what it uses now.
        $judged = if ($moment.Target -eq 250) { $most } else { $now }
        $target = "under $($moment.Target) MB"
        $met = if ($judged -lt $moment.Target) { 'yes' } else { 'no' }
    }
    Write-Host "$($moment.Title): $now MB."
    [pscustomobject]@{
        'Moment'        = $moment.Title
        'Working set'   = "$now MB"
        'Most so far'   = "$most MB"
        'Private bytes' = "$(Get-Megabytes $process.PrivateMemorySize64) MB"
        # Of one processor core.
        'Processor'     = '{0:0.0} %' -f (($process.TotalProcessorTime - $before).TotalSeconds * 10)
        'Target'        = $target
        'Met'           = $met
    }
}

$rows | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
$system = Get-CimInstance Win32_OperatingSystem
$memory = [math]::Round($system.TotalVisibleMemorySize / 1MB)
Write-Host "Measured on $($system.Caption) $($system.Version), $env:PROCESSOR_ARCHITECTURE, $memory GB, $(Get-Date -Format 'yyyy-MM-dd')."
Write-Host 'The targets are about the working set; after a question, about the most it was. At rest the processor should be near 0 %.'
