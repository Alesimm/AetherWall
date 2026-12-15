# ADR-0007: Distribución con Velopack, por usuario y sin admin

- Estado: Aceptado
- Fecha: 2026-12-15

## Decisión
Velopack (MIT, SDK `1.2.161` + herramienta local `vpk` en `.config/dotnet-tools.json`) para el instalador (`AetherWall-win-Setup.exe`), las actualizaciones delta desde GitHub Releases y la desinstalación limpia. Instalación en `%LOCALAPPDATA%` sin permisos de administrador. WinUI 3 self-contained (no instala el Windows App Runtime global). Inicio automático opcional mediante `HKCU\...\Run` (ADR-0012).

### Detalles de implementación
- **Hooks de ciclo de vida (`Program.cs`)**: `VelopackApp.Build()` corre antes de inicializar XAML o el motor:
  - `OnBeforeUpdateFastCallback`: detiene limpiamente el motor (`--engine` y procesos `--webhost`) mediante IPC (`shutdown`) antes de reemplazar binarios.
  - `OnAfterUpdateFastCallback`: actualiza la ruta de `HKCU\...\Run` si el inicio con Windows está activado.
  - `OnBeforeUninstallFastCallback`: detiene el motor y elimina la entrada de inicio automático (`Autostart.Default.Disable()`) para no dejar restos en el registro.
- **Actualizador en la app (`UpdateConfig` + `UpdateService`)**: comprueba actualizaciones en segundo plano al abrir la ventana en modo instalado y ofrece botón manual en Configuración + barra de actualización en un clic. En modo portable (`AetherWall.exe` único) informa del estado sin errores.
- **Origen de actualizaciones configurable**: por defecto apunta a GitHub Releases (`Alesimm/AetherWall`, incluyendo *prereleases* en `0.x`); admite `AETHERWALL_UPDATE_URL` (HTTP/HTTPS o carpeta local para pruebas de delta) y `AETHERWALL_GITHUB_TOKEN` (opcional en entornos privados, nunca en el repo).
- **Empaquetado (`eng/pack.ps1`)**: publica en modo `win-x64` self-contained sin *single-file* y genera `AetherWall-win-Setup.exe`, `.nupkg`, `RELEASES` y `releases.win.json` junto con su `.sha256`. Se conserva `eng/publish.ps1` para generar además el binario portable único.

## Consecuencias
+ No requiere administrador, arranque instantáneo sin autoextracción, actualizaciones delta seguras y desinstalación limpia sin restos de registro.
− Sin firma Authenticode, SmartScreen mostrará avisos. La firma tiene coste (decisión pendiente, ver ADR-0008).
− Mientras el repositorio en GitHub sea privado, el comprobador público sin token no podrá consultar GitHub Releases hasta que el repo pase a público o se use `AETHERWALL_UPDATE_URL`.
