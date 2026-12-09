# Roadmap

> **Enfoque acordado (2026-12-09):** proyecto para uso propio y de amigos. La prioridad es un **ejecutable que funcione bien, con UI moderna, minimalista y fácil para elegir fondos** (M0–M5). Buscador, plugins y la preparación para publicar (M6–M9) son opcionales y se harán solo si aportan valor.

Secuencia guiada por **riesgo primero**: lo que puede invalidar el proyecto (integración con el escritorio en 24H2+ y rendimiento real del vídeo) se valida antes de construir la UI.

Complejidad relativa: S (≤ 1 sesión), M (2–4), L (5–10), XL (>10). Son sesiones de trabajo del agente con revisión vuestra, **no** fechas comprometidas.

| Hito | Contenido | Criterios de finalización verificables | Complejidad |
|---|---|---|---|
| **M0 Fundaciones** | Repo, documentación, solución .NET, CPM, analizadores, CI (build + tests + CodeQL + Dependabot) | `dotnet build` y `dotnet test` en verde en local y en Actions; docs revisadas | S–M |
| **M1 Spike del escritorio** ⚠️ crítico | Localizador WorkerW (Legacy/Raised), ventana por monitor, D3D11 + swap chain, imagen estática + vídeo MF en los 2 monitores (165/60 Hz), reconexión tras reiniciar Explorer | Fondo visible **detrás de los iconos** en 26H2 en ambos monitores; sobrevive a `taskkill explorer` + reinicio; medición real de RAM/CPU/GPU en `BENCHMARKS.md`; Go/No-Go documentado | M–L |
| **M2 Motor MVP** | Renderizadores Image/AnimatedImage/Video, escalado, política de pausa completa, perfiles, bandeja, ajustes, IPC, logs | Tests unitarios de la política de pausa ≥ 90 % de cobertura; pausa verificada manualmente con un juego a pantalla completa, bloqueo de sesión, monitor apagado y suspensión; presupuestos de `PERFORMANCE.md` cumplidos o desviación documentada | L |
| **M3 UI + Biblioteca MVP** | App WinUI 3 (Inicio, Biblioteca, Monitores, Rendimiento, Ajustes, Diagnóstico), SQLite, importación, colecciones, favoritos, miniaturas, vista previa | Flujo importar → previsualizar → aplicar a monitor X cubierto por pruebas FlaUI; cerrar la UI no detiene los fondos | L |
| **M4 Fondos web** | WebHost aislado, formato `.awp`, validación, permisos, aprobación del usuario | Suite de paquetes maliciosos de prueba (traversal, zip bomb, navegación externa, fetch sin permiso) rechazada o bloqueada en tests automatizados | M–L |
| **M5 Distribución → v0.1.0-alpha (MVP)** | Velopack, inicio automático opcional, actualizaciones, desinstalación limpia, migración de ajustes | Instalar → usar → actualizar → desinstalar en una VM o equipo limpio sin admin, sin restos salvo los datos que el usuario elija conservar | M |
| **M6 Buscador y descargas** | Conectores Openverse, Wikimedia Commons, NASA (+ Pixabay tras revisar los términos), gestor de descargas | Progreso, cancelación, reanudación, reintentos, deduplicación por hash y licencia guardada: todo con tests contra un servidor local | L |
| **M7 Shaders nativos e interacción** | Renderizador HLSL, interacción con el ratón (Raw Input), propiedades configurables, sincronización entre monitores | Shader de ejemplo a 30/60 FPS dentro del presupuesto; interacción sin hooks globales | M–L |
| **M8 SDK de plugins** | Plugins fuera de proceso, manifiesto, permisos, versión de contrato; módulo opcional libmpv | Plugin de ejemplo en un repo aparte que funciona sin recompilar el núcleo | L–XL |
| **M9 Preparación open source / 1.0** | Firma de código, auditoría de licencias, revisión de seguridad, docs de usuario completas, catálogo propio | Checklist de publicación aprobada por vosotros | M |

**MVP = M0–M5**: fondos de imagen, GIF, vídeo y web, multimonitor, pausa inteligente, biblioteca, UI premium e instalador. El buscador (M6) va después porque depende de decisiones legales y de proveedores todavía abiertas.

Mejoras futuras (sin hito): fondos 3D nativos, *Video Super Resolution* (API de WinAppSDK 2.2+), fondos reactivos al audio, sincronización con la hora del día o el clima, MSIX/Microsoft Store, ARM64.
