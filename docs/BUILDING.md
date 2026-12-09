# Compilación

## Requisitos
- Windows 11 x64 (desarrollo de referencia en 26H2).
- **.NET SDK 10.0.4xx**. No hace falta Visual Studio.

En el equipo de desarrollo el SDK está en `D:\AetherWall-dev\dotnet` y no está en el `PATH`. El script `eng\env.ps1` lo activa para la terminal actual y manda las cachés de NuGet y la salida de compilación a `D:\AetherWall-dev`. Con un SDK instalado de forma normal, el script simplemente no cambia el SDK.

## Comandos
```powershell
. .\eng\env.ps1                                  # una vez por terminal
dotnet build                                      # toda la solución
dotnet test --solution AetherWall.slnx            # todas las pruebas
dotnet run --project src\AetherWall.App           # abre la interfaz
.\eng\publish.ps1                                # genera el AetherWall.exe portable
```

El ejecutable portable queda en `<artifacts>\portable\AetherWall.exe` junto a su SHA-256.

## Datos de prueba aparte
La variable de entorno `AETHERWALL_HOME` cambia la carpeta de datos (por defecto `%LOCALAPPDATA%\AetherWall`). Úsala para probar sin tocar tu biblioteca real:
```powershell
$env:AETHERWALL_HOME = 'D:\AetherWall-dev\test-home'
```

## Pruebas
- `tests\AetherWall.Core.Tests`: lógica pura (encuadre, política de pausa, ajustes, biblioteca). No necesita Windows.
- `tests\AetherWall.Engine.Tests`: solo Windows. Decodifica imágenes y GIF reales, que las propias pruebas generan con los codificadores de Windows, y prueba el inicio con Windows contra una clave de registro de usar y tirar (`HKCU\Software\AetherWall.Tests`), nunca contra la real.
- CI: `.github\workflows\ci.yml` compila con avisos como errores y ejecuta las dos baterías en `windows-latest`. Las acciones van fijadas por SHA.

## Notas
- Con `AETHERWALL_HOME` definido, la instancia usa sus propios nombres de "ya estoy abierto" y su propio valor de inicio con Windows, así que puede convivir con la instalación real.
- Las pruebas usan Microsoft Testing Platform (configurado en `global.json`), requisito de xUnit v3 con el SDK de .NET 10.
- El motor es el mismo ejecutable con `--engine`. Su registro está en `<datos>\logs\engine.log`.
