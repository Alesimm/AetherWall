# Builds the portable AetherWall.exe (self-contained, single file) into <artifacts>\portable.
#   .\eng\publish.ps1
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\env.ps1"
$repo = Split-Path $PSScriptRoot -Parent
$out = Join-Path $env:AETHERWALL_ARTIFACTS 'portable'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish "$repo\src\AetherWall.App" -c Release -r win-x64 -p:AetherWallPortable=true -p:DebugType=none -p:DebugSymbols=false -o $out --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "publish failed ($LASTEXITCODE)" }
$exe = Get-Item (Join-Path $out 'AetherWall.exe')
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower()
"$hash  AetherWall.exe" | Set-Content (Join-Path $out 'AetherWall.exe.sha256') -Encoding ascii
"{0}  {1:N1} MB  sha256 {2}" -f $exe.FullName, ($exe.Length / 1MB), $hash
Get-ChildItem $out | Select-Object Name, Length
