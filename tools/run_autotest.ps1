# Build the mod, start White Knuckle with AutoTest on, wait for the verdict file.
# Usage: .\tools\run_autotest.ps1 [-Mode "<part of gamemode name>"] [-Levels 6] [-GameRoot <path>] [-TimeoutSec 400]
param(
    [string]$Mode = "",
    [int]$Levels = 6,
    [string]$GameRoot = "",
    [int]$TimeoutSec = 400
)
$ErrorActionPreference = "Stop"
$Repo = Split-Path -Parent $PSScriptRoot
if (-not $GameRoot) {
    $props = Join-Path $Repo "Directory.Build.props.user"
    if (Test-Path $props) { $GameRoot = ([xml](Get-Content $props)).Project.PropertyGroup.GameRoot }
}
if (-not $GameRoot) { throw "Set -GameRoot or create Directory.Build.props.user" }

$Cfg  = Join-Path $GameRoot "BepInEx\config\com.thefloorislava.whiteknuckle.cfg"
$Done = Join-Path $GameRoot "BepInEx\TheFloorIsLava-autotest-done.txt"
$Proj = Join-Path $Repo "TheFloorIsLava\TheFloorIsLava.csproj"

function Set-CfgValue([string]$text, [string]$key, [string]$value) {
    if ($text -match "(?m)^$key\s*=") { return $text -replace "(?m)^$key\s*=.*$", "$key = $value" }
    return $text -replace "(?m)^\[Debug\]\s*$", "[Debug]`r`n$key = $value"
}

Get-Process -Name "White Knuckle" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1
Remove-Item $Done -ErrorAction SilentlyContinue

dotnet build $Proj -c Release | Out-Null
if ($LASTEXITCODE -ne 0) { throw "build failed" }

if (-not (Test-Path $Cfg)) { New-Item -ItemType Directory -Force -Path (Split-Path $Cfg) | Out-Null; Set-Content $Cfg "[Debug]" -Encoding UTF8 }
$text = Get-Content $Cfg -Raw
if ($text -notmatch "(?m)^\[Debug\]") { $text += "`r`n[Debug]`r`n" }
foreach ($kv in @(@("AutoTest","true"), @("AutoTestQuit","true"), @("AutoScore","true"), @("AutoTestModes",$Mode), @("AutoTestLevels","$Levels"))) {
    $text = Set-CfgValue $text $kv[0] $kv[1]
}
Set-Content -Path $Cfg -Value $text -Encoding UTF8

Start-Process -FilePath (Join-Path $GameRoot "White Knuckle.exe") -WorkingDirectory $GameRoot
$t0 = Get-Date
while (-not (Test-Path $Done) -and ((Get-Date) - $t0).TotalSeconds -lt $TimeoutSec) { Start-Sleep -Seconds 3 }
Start-Sleep -Seconds 2
Get-Process -Name "White Knuckle" -ErrorAction SilentlyContinue | Stop-Process -Force

# Restore normal play.
$text = Get-Content $Cfg -Raw
foreach ($kv in @(@("AutoTest","false"), @("AutoTestQuit","false"), @("AutoScore","false"))) { $text = Set-CfgValue $text $kv[0] $kv[1] }
Set-Content -Path $Cfg -Value $text -Encoding UTF8

if (Test-Path $Done) { Get-Content $Done; exit 0 }
Write-Host "No verdict file after $TimeoutSec s."
exit 1
