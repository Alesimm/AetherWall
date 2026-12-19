# Builds the Velopack per-user installer and delta-update package into <artifacts>\velopack.
#   .\eng\pack.ps1
#   .\eng\pack.ps1 -ReleaseNotes path\to\notes.md
param(
    [string]$ReleaseNotes
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\env.ps1"
$repo = Split-Path $PSScriptRoot -Parent

# Read <Version> from Directory.Build.props so the Velopack package always matches the assembly version.
[xml]$props = Get-Content (Join-Path $repo 'Directory.Build.props')
$version = ($props.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
if (-not $version) { throw 'Could not read <Version> from Directory.Build.props' }

$publishDir = Join-Path $env:AETHERWALL_ARTIFACTS 'velopack-publish'
$outDir = Join-Path $env:AETHERWALL_ARTIFACTS 'velopack'
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

# Publish self-contained win-x64 (unpacked directory — Velopack compresses it and computes binary deltas).
dotnet publish "$repo\src\AetherWall.App" -c Release -r win-x64 -p:AetherWallPortable=false -p:DebugType=none -p:DebugSymbols=false -o $publishDir --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# Publica AetherWallEngine.exe en NativeAOT si VS Build Tools C++ está disponible (6 MB aprox., menor RAM en reposo).
$vsToolsDir = if ($env:VS_BUILD_TOOLS_PATH) { Join-Path $env:VS_BUILD_TOOLS_PATH 'VC\Tools\MSVC' } else { $null }
$hasVsCpp = ($vsToolsDir -and (Test-Path $vsToolsDir)) -or [bool](Get-Command cl.exe -ErrorAction SilentlyContinue)
$engineOut = Join-Path $env:AETHERWALL_ARTIFACTS 'engine-aot-publish'
if ($hasVsCpp) {
    if (Test-Path $engineOut) { Remove-Item $engineOut -Recurse -Force }
    dotnet publish "$repo\src\AetherWall.Engine.Host\AetherWall.Engine.Host.csproj" -c Release -r win-x64 -o $engineOut --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "NativeAOT engine publish failed ($LASTEXITCODE)" }
    Copy-Item (Join-Path $engineOut 'AetherWallEngine.exe') (Join-Path $publishDir 'AetherWallEngine.exe') -Force
}

# Restore repo-local vpk tool (.config/dotnet-tools.json) without any global install.
Push-Location $repo
try {
    dotnet tool restore -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet tool restore failed ($LASTEXITCODE)" }

    $vpkArgs = @(
        'tool', 'run', 'vpk', '--', 'pack',
        '--packId', 'AetherWall',
        '--packVersion', $version,
        '--packDir', $publishDir,
        '--runtime', 'win-x64',
        '--mainExe', 'AetherWall.exe',
        '--packTitle', 'AetherWall',
        '--packAuthors', 'AetherWall contributors',
        '--icon', (Join-Path $repo 'src\AetherWall.App\Assets\AetherWall.ico'),
        '--outputDir', $outDir,
        '--shortcuts', 'Desktop,StartMenuRoot'
    )
    if ($ReleaseNotes -and (Test-Path $ReleaseNotes)) {
        $vpkArgs += @('--releaseNotes', $ReleaseNotes)
    }

    & dotnet @vpkArgs
    if ($LASTEXITCODE -ne 0) { throw "vpk pack failed ($LASTEXITCODE)" }
}
finally {
    Pop-Location
}

$setup = Get-Item (Join-Path $outDir 'AetherWall-win-Setup.exe')
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLower()
"$hash  AetherWall-win-Setup.exe" | Set-Content (Join-Path $outDir 'AetherWall-win-Setup.exe.sha256') -Encoding ascii
"{0}  {1:N1} MB  sha256 {2}" -f $setup.FullName, ($setup.Length / 1MB), $hash
Get-ChildItem $outDir | Select-Object Name, Length
