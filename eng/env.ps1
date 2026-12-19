# Carga el toolchain local del proyecto:  . .\eng\env.ps1
# Define AETHERWALL_DEV_ROOT si quieres guardar SDK, caché NuGet y compilaciones en otra unidad.
$devRoot = if ($env:AETHERWALL_DEV_ROOT) { $env:AETHERWALL_DEV_ROOT } else { Join-Path (Split-Path $PSScriptRoot -Parent) '.dev' }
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
