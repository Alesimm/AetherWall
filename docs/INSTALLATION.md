# Instalación

## Prototipo 0.0.2 (portable)

No hay instalador todavía. Es un único archivo:

1. Descarga `AetherWall.exe` desde la página *Releases* del repositorio.
2. Guárdalo donde quieras (por ejemplo, `D:\Apps\AetherWall`) y ábrelo.
3. Windows SmartScreen avisará de que el editor es desconocido, porque el ejecutable **no está firmado**. Pulsa "Más información" → "Ejecutar de todas formas". Puedes comprobar antes el SHA-256 con `Get-FileHash AetherWall.exe` y compararlo con el publicado en la release.

Qué deja en el equipo:
- `%LOCALAPPDATA%\AetherWall`: tu biblioteca, tus ajustes y los registros.
- `%TEMP%\.net\AetherWall`: el propio programa desempaquetado (≈220 MB) la primera vez que se abre cada versión.
- No pide permisos de administrador.
- Solo si activas **Iniciar con Windows** en la configuración: un valor `AetherWall` en `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. Al desactivar la opción se borra. Es lo único que escribe en el registro.

Para quitarlo: desactiva *Iniciar con Windows* si lo tenías activado, sal desde el icono de la bandeja y borra el `.exe` y esas dos carpetas.

Requisitos: Windows 11 x64 (probado en 26H2). Los vídeos H.265/HEVC necesitan la extensión "HEVC Video Extensions" de Microsoft Store.

## Versión con instalador (prevista, hito M5)
Instalador por usuario con Velopack, accesos directos, actualizaciones y desinstalación limpia.
