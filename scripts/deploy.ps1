<#
.SYNOPSIS
    Builds LegionDeck and installs it to "C:\Program Files\LegionDeck" in one step.

.DESCRIPTION
    1. (optional) git pull
    2. Publishes LegionDeck.GUI and LegionDeck.CLI (Release, win-x64, self-contained, untrimmed)
    3. Stops any running LegionDeck GUI/CLI
    4. Mirrors the build into %ProgramFiles%\LegionDeck (asks for admin once via UAC)
    5. Adds a Start menu shortcut and prints the installed version

    Installing under Program Files is also what makes the GoTweaks helper trust LegionDeck
    without any registry entry.

.EXAMPLE
    .\scripts\deploy.ps1            # build + install
    .\scripts\deploy.ps1 -Pull -Run # update from GitHub, install, then launch
#>
[CmdletBinding()]
param(
    [switch]$Pull,
    [switch]$Run,
    [string]$InstallDir = (Join-Path $env:ProgramFiles 'LegionDeck'),
    # Internal: set when the script re-launches itself elevated for the copy step.
    [string]$StageFrom
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent

function Test-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    (New-Object Security.Principal.WindowsPrincipal $id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# ---- Elevated copy step (runs in the UAC window) -------------------------------------
if ($StageFrom) {
    try {
        Get-Process LegionDeck.GUI, LegionDeck.CLI -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep -Milliseconds 500
        New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
        robocopy $StageFrom $InstallDir /MIR /NFL /NDL /NJH /NJS /NP /R:2 /W:1 | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "robocopy failed with exit code $LASTEXITCODE" }

        $lnk = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\LegionDeck.lnk'
        $sh = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
        $sh.TargetPath = Join-Path $InstallDir 'LegionDeck.GUI.exe'
        $sh.WorkingDirectory = $InstallDir
        $sh.Save()
        exit 0
    }
    catch {
        Write-Host $_ -ForegroundColor Red
        Read-Host 'Install failed. Press Enter to close'
        exit 1
    }
}

# ---- Build step (normal user) ---------------------------------------------------------
Push-Location $repo
try {
    if ($Pull) {
        Write-Host '> git pull' -ForegroundColor Cyan
        git pull --ff-only
        if ($LASTEXITCODE -ne 0) { throw 'git pull failed (local changes or diverged branch?)' }
    }

    $stage = Join-Path $repo 'artifacts\deploy'
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
    $gui = Join-Path $repo 'artifacts\gui'
    $cli = Join-Path $repo 'artifacts\cli'
    Remove-Item $gui, $cli -Recurse -Force -ErrorAction SilentlyContinue

    # Same version scheme as CI releases (1.0.<commit count>), so Settings > Updates compares like with like.
    $version = "1.0.$(git rev-list --count HEAD)"
    $common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-p:PublishTrimmed=false', '-p:PublishSingleFile=false', '--nologo', '-v', 'minimal', "-p:Version=$version")

    Write-Host '> Publishing LegionDeck.GUI' -ForegroundColor Cyan
    dotnet publish LegionDeck.GUI\LegionDeck.GUI.csproj @common -p:Platform=x64 -o $gui
    if ($LASTEXITCODE -ne 0) { throw 'GUI publish failed' }

    Write-Host '> Publishing LegionDeck.CLI' -ForegroundColor Cyan
    dotnet publish LegionDeck.CLI\LegionDeck.CLI.csproj @common -o $cli
    if ($LASTEXITCODE -ne 0) { throw 'CLI publish failed' }

    # GUI first; then only the CLI files the GUI doesn't already ship (avoids runtime clashes).
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    robocopy $gui $stage /E /NFL /NDL /NJH /NJS /NP | Out-Null
    robocopy $cli $stage /E /XC /XN /XO /NFL /NDL /NJH /NJS /NP | Out-Null

    Write-Host "> Installing to $InstallDir" -ForegroundColor Cyan
    if (Test-Admin) {
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath -StageFrom $stage -InstallDir $InstallDir
        if ($LASTEXITCODE -ne 0) { throw "Install step failed (exit $LASTEXITCODE)" }
    } else {
        $elevArgs = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -StageFrom `"$stage`" -InstallDir `"$InstallDir`""
        $p = Start-Process powershell.exe -ArgumentList $elevArgs -Verb RunAs -Wait -PassThru
        if ($p.ExitCode -ne 0) { throw "Elevated install step failed (exit $($p.ExitCode))" }
    }

    $ver = (Get-Item (Join-Path $InstallDir 'LegionDeck.GUI.exe')).VersionInfo.ProductVersion
    Write-Host "Installed LegionDeck $ver" -ForegroundColor Green

    if ($Run) { Start-Process (Join-Path $InstallDir 'LegionDeck.GUI.exe') }
}
finally {
    Pop-Location
}
