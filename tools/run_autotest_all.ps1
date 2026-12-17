# Run the AutoTest once per region gamemode and collect the results in one folder.
# GM_Endless_Abyss is left out: the game's own level generator fails for it (Dec 2026 build).
# Usage: .\tools\run_autotest_all.ps1 [-Out <folder>] [-Modes "GM_Endless_Silos","GM_Endless_Core"]
param(
    [string]$Out = "",
    [int]$Levels = 6,
    [string[]]$Modes = @(
        "GM_Endless_Silos", "GM_Endless_Pipeworks", "GM_Endless_Habitation",
        "GM_Endless_Nest", "GM_Endless_Core", "GM_Chimney_Endless", "GM_Endless_Underworks",
        "GM_Endless_Superstructure"
    )
)
$Repo = Split-Path -Parent $PSScriptRoot
$GameRoot = ([xml](Get-Content (Join-Path $Repo "Directory.Build.props.user"))).Project.PropertyGroup.GameRoot
if (-not $Out) { $Out = Join-Path $GameRoot "BepInEx\TheFloorIsLava-autotest-all" }
New-Item -ItemType Directory -Force -Path $Out | Out-Null
foreach ($m in $Modes) {
    & (Join-Path $PSScriptRoot "run_autotest.ps1") -Mode $m -Levels $Levels -TimeoutSec 480 | Out-Null
    $b = Join-Path $GameRoot "BepInEx"
    Copy-Item (Join-Path $b "TheFloorIsLava-autotest-done.txt") (Join-Path $Out "$m-done.txt") -ErrorAction SilentlyContinue
    Copy-Item (Join-Path $b "LogOutput.log") (Join-Path $Out "$m-log.txt") -ErrorAction SilentlyContinue
    Write-Host "== $m"
    Get-Content (Join-Path $Out "$m-done.txt") -ErrorAction SilentlyContinue | Select-String "autotest=|synthetic=|damage=|TOTAL|\[" | ForEach-Object { "   " + $_.Line }
}
