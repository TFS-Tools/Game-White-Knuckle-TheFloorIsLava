# Enable AutoTest in BepInEx config, build, launch, wait for verdict.
$ErrorActionPreference = "Stop"
$GameRoot = "C:\Users\TFS\Documents\projects\White Knuckle"
$Cfg = Join-Path $GameRoot "BepInEx\config\com.thefloorislava.whiteknuckle.cfg"
$Proj = "c:\Users\TFS\Documents\GitHub\White-Knuckle-TheFloorIsLava\TheFloorIsLava\TheFloorIsLava.csproj"
$Done = Join-Path $GameRoot "BepInEx\TheFloorIsLava-autotest-done.txt"

Get-Process -Name "White Knuckle" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1
Remove-Item $Done, (Join-Path $GameRoot "BepInEx\TheFloorIsLava-synthetic.txt") -ErrorAction SilentlyContinue

if (Test-Path $Cfg) {
  $text = Get-Content $Cfg -Raw
  $text = $text -replace "AutoTest\s*=\s*.*", "AutoTest = true"
  $text = $text -replace "AutoTestQuit\s*=\s*.*", "AutoTestQuit = true"
  if ($text -notmatch "AutoTest\s*=") {
    $text += "`n[Debug]`nAutoTest = true`nAutoTestQuit = true`n"
  }
  Set-Content -Path $Cfg -Value $text -Encoding UTF8
} else {
  New-Item -ItemType Directory -Force -Path (Split-Path $Cfg) | Out-Null
  @"
[Debug]
AutoTest = true
AutoTestQuit = true
AutoScore = true
"@ | Set-Content $Cfg -Encoding UTF8
}

dotnet build $Proj -c Debug
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Start-Process (Join-Path $GameRoot "White Knuckle.exe")
python "c:\Users\TFS\Documents\GitHub\White-Knuckle-TheFloorIsLava\tools\wait_autotest.py" --timeout 220
$exit = $LASTEXITCODE

# Restore AutoTest off so normal play isn't hijacked.
if (Test-Path $Cfg) {
  $text = Get-Content $Cfg -Raw
  $text = $text -replace "AutoTest\s*=\s*.*", "AutoTest = false"
  $text = $text -replace "AutoTestQuit\s*=\s*.*", "AutoTestQuit = false"
  Set-Content -Path $Cfg -Value $text -Encoding UTF8
}
exit $exit
