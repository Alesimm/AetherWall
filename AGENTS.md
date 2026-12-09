# AGENTS.md: guía para agentes de IA y colaboradores automatizados

## Contexto en 30 segundos
AetherWall = motor de fondos animados para Windows 11. C#/.NET 10. Tres procesos: `Engine` (NativeAOT, siempre activo), `App` (WinUI 3, bajo demanda), `WebHost` (WebView2 aislado). Ver `docs/ARCHITECTURE.md`.

## Estado actual
Ver `TASKS.md` (fuente de verdad del progreso) y `docs/ROADMAP.md`.

## Niveles de autonomía (acordados con el equipo)
- **A, autónomo**: investigar, documentar, escribir y refactorizar código, tests, builds locales, commits locales.
- **B, requiere aprobación previa**: repo remoto y su configuración, push/publicación, releases, instalar software o dependencias globales, cambios de configuración de Windows, inicio automático, servicios externos, telemetría, licencia.
- **C, prohibido sin autorización explícita**: borrados masivos, cambios peligrosos de registro o políticas, desactivar seguridad, tocar archivos personales, operaciones irreversibles en GitHub.

## Reglas técnicas no negociables
1. **Nunca** inyección, hooks globales en proceso, drivers, overlays ni lectura o escritura de memoria de otros procesos (`docs/GAMING_COMPATIBILITY.md`).
2. Sin elevación de privilegios. Todo por usuario (`%LOCALAPPDATA%`, `HKCU`).
3. `AetherWall.Core` no referencia Win32: la lógica tiene que poder probarse sin Windows.
4. El código del Engine debe ser compatible con NativeAOT: sin reflexión dinámica; usar source generators (System.Text.Json, CsWin32).
5. No marcar nada como completado sin implementación **y** prueba. Nada de stubs que aparenten funcionar.
6. No inventar benchmarks. Solo resultados medidos, anotados en `docs/BENCHMARKS.md`.
7. Proveedores de contenido: solo los permitidos en ADR-0009 (Unsplash y Pexels prohíben apps de fondos).
8. Nunca secretos en el repo ni en logs.

## Convenciones
- Commits: Conventional Commits (`feat:`, `fix:`, `docs:`, `refactor:`, `test:`, `chore:`).
- Ramas: `main` protegida; trabajo en `feat/…`, `fix/…`.
- ADR en `docs/DECISIONS/NNNN-titulo.md` usando `0000-template.md`.
