# Dot-source this file to use the project-local toolchain:  . .\eng\env.ps1
# Everything heavy (SDK, NuGet caches, build output) lives outside the repo, by default on D:.
$devRoot = if ($env:AETHERWALL_DEV_ROOT) { $env:AETHERWALL_DEV_ROOT } else { 'D:\AetherWall-dev' }
$env:AETHERWALL_DEV_ROOT = $devRoot
if (Test-Path "$devRoot\dotnet\dotnet.exe") {
    $env:DOTNET_ROOT = "$devRoot\dotnet"
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    if (-not ($env:PATH -split ';' | Where-Object { $_ -eq "$devRoot\dotnet" })) { $env:PATH = "$devRoot\dotnet;$env:PATH" }
}
$env:DOTNET_CLI_HOME = "$devRoot\dotnet-home"
$env:NUGET_PACKAGES = "$devRoot\nuget\packages"
$env:NUGET_HTTP_CACHE_PATH = "$devRoot\nuget\http-cache"
$env:NUGET_PLUGINS_CACHE_PATH = "$devRoot\nuget\plugins-cache"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:AETHERWALL_ARTIFACTS = "$devRoot\artifacts"
