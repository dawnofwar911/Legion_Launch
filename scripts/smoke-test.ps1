# Start-up smoke test (CI): launch the published GUI with a fixture game that has no cover,
# let Home render, and fail on any unhandled exception in startup.log or an early exit.
# Catches device-only crashes such as the x:Bind ImageSource one on 30 Nov 2026.
param(
    [Parameter(Mandatory)] [string] $Exe,
    [int] $Seconds = 40
)
$ErrorActionPreference = 'Stop'

$log = Join-Path $env:LOCALAPPDATA 'LegionDeck\startup.log'
if (Test-Path $log) { Remove-Item $log -Force }

# Fixture: an "installed" Epic game nobody has art for, so its tile has a null cover.
$manifests = Join-Path $env:ProgramData 'Epic\EpicGamesLauncher\Data\Manifests'
New-Item -ItemType Directory -Force $manifests | Out-Null
$fixture = Join-Path $manifests 'LegionDeckSmokeFixture.item'
@{ DisplayName = 'LegionDeck Smoke Fixture Zq7'; AppName = 'legiondecksmokezq7'; InstallLocation = $env:TEMP } |
    ConvertTo-Json | Set-Content -Encoding UTF8 $fixture

$exePath = (Resolve-Path $Exe).Path
$proc = Start-Process -FilePath $exePath -WorkingDirectory (Split-Path $exePath) -PassThru
$failed = $null
try {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 2
        if ($proc.HasExited) { $failed = "LegionDeck exited early with code $($proc.ExitCode)"; break }
        if ((Test-Path $log) -and (Select-String -Path $log -Pattern 'Unhandled Exception|Unhandled \(terminating' -Quiet)) {
            $failed = 'An unhandled exception was logged'; break
        }
    }
    if (-not $failed -and -not (Test-Path $log)) { $failed = 'startup.log was never written' }
    elseif (-not $failed -and -not (Select-String -Path $log -Pattern 'OnLaunched started' -Quiet)) { $failed = 'OnLaunched never ran' }
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
    Get-Process LegionDeck* -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Remove-Item $fixture -Force -ErrorAction SilentlyContinue
}

Write-Host '----- startup.log -----'
if (Test-Path $log) { Get-Content $log | Write-Host }
if ($failed) { Write-Error "Smoke test failed: $failed"; exit 1 }
Write-Host "Smoke test passed: ran $Seconds s with no unhandled exceptions."
