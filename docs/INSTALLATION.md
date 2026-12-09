# Instalación

> Todavía no hay versiones publicadas. Previsto para el hito M5 (v0.1.0-alpha).

Diseño previsto:
- Instalador `AetherWall-Setup.exe` (Velopack). Instalación **por usuario** en `%LOCALAPPDATA%\AetherWall`, **sin permisos de administrador**.
- Crea accesos directos en el menú Inicio (y en el escritorio si se elige).
- El inicio automático con Windows es **opcional** (desactivado por defecto) y se activa desde Ajustes. Usa `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
- Actualizaciones: comprobación opcional; las actualizaciones se descargan firmadas y se aplican al reiniciar.
- Desinstalación desde "Aplicaciones instaladas" de Windows: elimina los binarios, los accesos directos y la entrada de inicio automático, y pregunta si se conservan la biblioteca y los ajustes.

Requisitos: Windows 11 x64 y WebView2 Runtime (incluido en Windows 11). Algunos formatos requieren extensiones de Microsoft Store (HEVC Video Extension para H.265, por ejemplo). AetherWall lo detecta y lo indica.
