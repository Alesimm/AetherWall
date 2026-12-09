# Compilación

## Requisitos
- Windows 11 x64 (desarrollo de referencia en 26H2).
- **.NET SDK 10.0.4xx**. No hace falta Visual Studio.

En el equipo de desarrollo el SDK está en `D:\AetherWall-dev\dotnet` y no está en el `PATH`. El script `eng\env.ps1` lo activa para la terminal actual y manda las cachés de NuGet y la salida de compilación a `D:\AetherWall-dev`. Con un SDK instalado de forma normal, el script simplemente no cambia el SDK.

## Comandos
```powershell
. .\eng\env.ps1                                  # una vez por terminal
dotnet build                                      # toda la solución
dotnet test --project tests\AetherWall.Core.Tests # pruebas unitarias
dotnet run --project src\AetherWall.App           # abre la interfaz
.\eng\publish.ps1                                # genera el AetherWall.exe portable
```

El ejecutable portable queda en `<artifacts>\portable\AetherWall.exe` junto a su SHA-256.

## Datos de prueba aparte
La variable de entorno `AETHERWALL_HOME` cambia la carpeta de datos (por defecto `%LOCALAPPDATA%\AetherWall`). Úsala para probar sin tocar tu biblioteca real:
```powershell
$env:AETHERWALL_HOME = 'D:\AetherWall-dev\test-home'
```

## Notas
- Las pruebas usan Microsoft Testing Platform (configurado en `global.json`), requisito de xUnit v3 con el SDK de .NET 10.
- El motor es el mismo ejecutable con `--engine`. Su registro está en `<datos>\logs\engine.log`.
