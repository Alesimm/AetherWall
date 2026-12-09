# Compilación

> La solución todavía no existe (hito M0). Esta guía describe los requisitos previstos.

## Requisitos
- Windows 11 x64 (22H2 o posterior; desarrollo de referencia en 26H2).
- **.NET 10 SDK** (`winget install Microsoft.DotNet.SDK.10`).
- **Visual Studio 2026 Build Tools** con la carga "Desarrollo para el escritorio con C++". Es necesaria para la publicación NativeAOT del motor e incluye el Windows SDK.
- Opcional: Visual Studio 2026 Community, VS Code + C# Dev Kit.

## Comandos (previstos)
```powershell
dotnet restore
dotnet build -c Debug
dotnet test
dotnet publish src/AetherWall.Engine -c Release -r win-x64      # NativeAOT
dotnet publish src/AetherWall.App    -c Release -r win-x64      # WinUI 3 self-contained
```
