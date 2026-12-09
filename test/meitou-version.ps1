# The Meitou version folder the mod is built against: build.ps1's $wantVersion (audit L23: the data tools picked the newest folder by name
# while the build used $wantVersion). Falls back to the newest installed version, as build.ps1 does. Returns the folder (DirectoryInfo).
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$launcher = Get-Content (Join-Path $env:LOCALAPPDATA "Meitou\launcher.json") -Raw | ConvertFrom-Json
$all = Get-ChildItem (Join-Path $launcher.InstallFolder "versions") -Directory
$want = if ((Get-Content (Join-Path $here "..\build.ps1") -Raw) -match '\$wantVersion = "([^"]+)"') { $Matches[1] } else { "" }
$match = if ($want) { $all | Where-Object { $_.Name -like "*$want*" } | Select-Object -First 1 } else { $null }
if ($match) { $match } else { $all | Sort-Object LastWriteTime -Descending | Select-Object -First 1 }
