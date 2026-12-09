# ADR-0007: Distribución con Velopack, por usuario y sin admin

- Estado: Propuesto
- Fecha: 2026-12-09

## Decisión
Velopack (MIT) para el instalador, las actualizaciones delta desde GitHub Releases y la desinstalación. Instalación en `%LOCALAPPDATA%`. WinUI 3 self-contained (no instala el Windows App Runtime global). Inicio automático opcional mediante `HKCU\...\Run`. MSIX/Store se evaluará para 1.x.

## Consecuencias
+ No requiere admin, actualizaciones seguras y desinstalación limpia.
− Sin firma Authenticode, SmartScreen mostrará avisos. La firma tiene coste (decisión pendiente, ver ADR-0008 y la lista de decisiones pendientes).
