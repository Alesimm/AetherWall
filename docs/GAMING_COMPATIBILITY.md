# Compatibilidad con videojuegos y anticheats

## Compromiso

AetherWall es una **aplicación de escritorio normal**. No interactúa con los procesos de los juegos en ningún momento.

**Prohibido en el código (revisión obligatoria en cada PR que toque `Platform`):**
- Inyección de DLL, `CreateRemoteThread` o `WriteProcessMemory`/`ReadProcessMemory` sobre otros procesos.
- `SetWindowsHookEx` con hooks globales en proceso (`WH_KEYBOARD`, `WH_MOUSE`, `WH_CBT`, etc.).
- Drivers en modo kernel.
- Overlays dentro de juegos, interceptación de Present o D3D de otros procesos.
- Ocultar procesos, ofuscar el binario o evadir detecciones.
- Leer o modificar archivos de juegos.

## Qué sí hacemos (API públicas, fuera de proceso)

| Necesidad | API | ¿Toca el juego? |
|---|---|---|
| Saber si hay un juego a pantalla completa | `SHQueryUserNotificationState` | No: consulta al shell |
| Saber qué ventana está en primer plano | `GetForegroundWindow`, `SetWinEventHook(..., WINEVENT_OUTOFCONTEXT)` | No: la notificación se entrega en nuestro propio proceso |
| ¿La ventana cubre el monitor? | `GetWindowRect`, `DwmGetWindowAttribute`, `MonitorFromWindow` | No: lectura de geometría pública |
| Interacción con el ratón (fondos interactivos) | `GetCursorPos` (sondeo) o Raw Input (`RIDEV_INPUTSINK`) en nuestra ventana | No: no hay hooks globales |

`WH_MOUSE_LL` (hook de bajo nivel) **se evita** aunque no inyecta, porque añade latencia a todo el sistema si el proceso se bloquea y algunos anticheats lo vigilan.

## Comportamiento durante el juego

- Perfil Equilibrado: al detectar pantalla completa (exclusiva o *borderless* que cubre el monitor), el renderizado de **ese monitor** se pausa. Tras el tiempo configurado, pasa a **suspensión profunda** (se libera la VRAM).
- Opción "Pausar todos los monitores al jugar" (activada por defecto en Eco).
- Lista de exclusión/inclusión por ejecutable, configurada por el usuario. Solo se compara el **nombre del proceso** en primer plano (`QueryFullProcessImageName` con `PROCESS_QUERY_LIMITED_INFORMATION`, el permiso mínimo, que no abre memoria del proceso).

> Nota: incluso `OpenProcess` con `PROCESS_QUERY_LIMITED_INFORMATION` sobre un juego protegido puede fallar (los anticheats protegen sus procesos). Ese fallo se trata como "desconocido" sin reintentar; jamás se intenta saltar la protección.

## Matriz de pruebas (por completar con resultados reales)

| Juego / anticheat | Modo | Pausa detectada | Incidencias | Fecha / versión |
|---|---|---|---|---|
| Ventana de prueba sin bordes que cubre el monitor secundario (no es un juego) | Borderless | ✅ pausa a los ~0,1 s de aparecer, reanuda al cerrarse | Ninguna | 2026-12-09 · 0.0.1 |
| Juegos reales y anticheats | | _pendiente_ | | |

No prometemos compatibilidad universal. Solo se documenta lo probado.
