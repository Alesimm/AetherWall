# Arquitectura de AetherWall

Estado: **propuesta** (pendiente de aprobación, ver ADR-0001 a ADR-0007).

## Estado del prototipo 0.0.2 frente a este diseño

El prototipo demuestra la idea con el mínimo de piezas. Diferencias con el diseño objetivo:

| Diseño objetivo | Prototipo 0.0.2 |
|---|---|
| `Engine.exe` (NativeAOT) y `App.exe` separados | **Un solo `AetherWall.exe`**: sin argumentos abre la interfaz; con `--engine` es el motor. Siguen siendo dos procesos, así que cerrar la ventana no detiene los fondos |
| IPC por named pipe | La interfaz escribe `data\state.json` y el motor vigila ese archivo. El motor responde en `data\engine-status.json` con lo que no pudo mostrar (códec ausente, archivo dañado o desaparecido) |
| Biblioteca en SQLite, almacén por contenido | `data\library.json` con rutas a los archivos originales (no se copian ni se modifican) |
| Monitores por identificador estable | **Hecho**: ruta de interfaz del monitor (`EnumDisplayDevices` con `EDD_GET_DEVICE_INTERFACE_NAME`). Los ajustes de 0.0.1, guardados por nombre de dispositivo, se siguen entendiendo |
| 12 módulos | 3 proyectos: `AetherWall.Core` (lógica pura, con tests), `AetherWall.Engine` (Win32, composición, vídeo, pausa, bandeja), `AetherWall.App` (WinUI 3) |
| Renderizador `AnimatedImage` (GIF/WebP) | GIF: fotogramas en superficies de GPU y un temporizador (ADR-0010). WebP animado: solo el primer fotograma |
| Política de pausa por perfiles | Un modo global: nunca, solo pantalla completa, o cuando las ventanas tapan el escritorio (ADR-0011) |
| Inicio automático con el instalador | Opción en la app, valor en `HKCU\...\Run` (ADR-0012) |
| Fondos web, shaders, descargas, plugins | No incluidos |

## Principios

1. **El motor es pequeño y siempre está activo; la UI es grande y se abre bajo demanda.** Cerrar la ventana cierra el proceso de UI (≈100+ MB menos). El motor sigue vivo con su icono en la bandeja.
2. **Cada tipo de contenido se ejecuta en el proceso que su riesgo justifica.** Imágenes, vídeo y shaders nativos van en el motor. El contenido web va en un proceso hijo desechable.
3. **No dibujar si nadie lo ve.** La política de pausa forma parte del núcleo, no es un añadido.
4. **Sin hooks, sin inyección ni drivers.** Solo API públicas de Win32 y notificaciones fuera de proceso.
5. **Módulos con contratos versionados**, para que los plugins futuros no obliguen a reescribir el núcleo.
6. **Monolito modular**: un repositorio, una solución y pocos procesos. Nada de microservicios.

## Procesos

```
┌──────────────────────────┐   Named pipe (por usuario, ACL)   ┌───────────────────────────────┐
│ AetherWall.exe (UI)      │◄────────────────────────────────►│ AetherWall.Engine.exe          │
│ WinUI 3 · bajo demanda   │   JSON con longitud prefijada,    │ NativeAOT · siempre activo      │
│ Biblioteca, buscador,    │   contratos versionados           │ Bandeja · Monitores · Pausa     │
│ descargas, ajustes       │                                   │ Render D3D11 · Media Foundation │
└──────────────────────────┘                                   └──────────────┬────────────────┘
                                                                              │ lanza/termina
                                                                ┌─────────────▼───────────────┐
                                                                │ AetherWall.WebHost.exe       │
                                                                │ 1 por fondo web · WebView2   │
                                                                │ Red bloqueada · sin host obj │
                                                                └──────────────────────────────┘
```

- **Engine**: dueño del escritorio. Si la UI falla, los fondos siguen. Si cae un WebHost, el motor muestra la imagen de respaldo del fondo y registra el error.
- **UI**: cliente del motor. Lee y escribe la biblioteca (SQLite, con WAL) y envía órdenes ("aplicar X al monitor Y").
- **Descargas**: se ejecutan en la **UI** en el MVP (solo descargan mientras la app está abierta). Si se pide descarga en segundo plano, se trasladan al motor (decisión diferida, ver ROADMAP).

## Módulos (proyectos .NET)

```
src/
  AetherWall.Abstractions/     Contratos públicos versionados: IWallpaperRenderer, IContentProvider,
                               manifiesto de fondo, mensajes IPC. Base del futuro SDK de plugins.
  AetherWall.Core/             Lógica pura y testeable: política de pausa (máquina de estados),
                               perfiles de rendimiento, modelo de configuración, validación de manifiestos.
                               Sin dependencias de Win32.
  AetherWall.Platform.Windows/ Win32 vía CsWin32: localizador de escritorio (WorkerW/Progman),
                               monitores (QueryDisplayConfig), sesiones, energía, primer plano, bandeja.
  AetherWall.Rendering/        D3D11/DXGI (Vortice): dispositivo compartido, swap chains por monitor,
                               escalado (fill/fit/stretch/center/tile), limitador de FPS.
  AetherWall.Media/            Renderizadores: Image (WIC), AnimatedImage (GIF/WebP), Video (IMFMediaEngine),
                               Shader (HLSL, fase posterior).
  AetherWall.Library/          SQLite (Microsoft.Data.Sqlite), almacén por contenido (SHA-256),
                               colecciones, etiquetas, favoritos, miniaturas, importación.
  AetherWall.Content/          Buscador: conectores IContentProvider (Openverse, Wikimedia, NASA, ...),
                               gestor de descargas (reanudar, reintentos, hash, cuotas).
  AetherWall.Security/         Validación de paquetes, análisis de manifiestos, permisos, MOTW,
                               DPAPI para claves de API.
  AetherWall.Ipc/              Transporte de pipe con nombre + serialización con source-gen (AOT).
  AetherWall.Diagnostics/      Logging estructurado (rotación en disco), contadores de rendimiento, informe de diagnóstico.
  AetherWall.Engine/           Ejecutable del motor (composición de todo lo anterior).
  AetherWall.WebHost/          Ejecutable del host WebView2.
  AetherWall.App/              Ejecutable WinUI 3.
tests/
  AetherWall.Core.Tests/       Unitarias (xUnit v3).
  AetherWall.Library.Tests/    Integración con SQLite real en un directorio temporal.
  AetherWall.Content.Tests/    Descargas contra un servidor HTTP local (sin Internet).
  AetherWall.Platform.Tests/   Integración Win32 (se ejecuta solo en Windows y con escritorio interactivo).
  AetherWall.UiTests/          Funcionales con FlaUI (UI Automation).
benchmarks/
  AetherWall.Benchmarks/       BenchmarkDotNet (micro) + arnés de medición de proceso (CPU/RAM/GPU).
```

Dependencias permitidas (sin ciclos): `Abstractions ← Core ← {Platform, Rendering, Media, Library, Content, Security, Ipc, Diagnostics} ← {Engine, WebHost, App}`. `Core` nunca referencia Win32.

## Flujo "aplicar fondo"

1. La UI valida el elemento (Security) y envía `ApplyWallpaper{monitorId, itemId, settings}`.
2. El motor resuelve el elemento → elige el renderizador por `type` del manifiesto → lo crea sobre la ventana del monitor.
3. El renderizador informa `Ready` / `Failed(reason)`. Si falla, se mantiene el fondo anterior y la UI muestra el motivo.
4. La asignación se persiste por **identificador estable de monitor** (ruta de dispositivo de `QueryDisplayConfig`, con la EDID como respaldo), no por `\\.\DISPLAYn`, porque ese número cambia.

## Política de pausa (Core, pura)

Entradas (eventos de Platform): `ForegroundChanged(monitor, coversMonitor, isFullscreenD3D)`, `SessionLocked`, `DisplayOff`, `Suspend`, `OnBattery`, `EnergySaver`, `MonitorRemoved`.
Salida por monitor: `Running | Paused | DeepSuspended`, con temporizadores de histéresis para evitar parpadeos al hacer Alt+Tab.
Se implementa como una máquina de estados determinista con reloj inyectable, lo que permite **cobertura de tests total sin Windows**.

## Formato de fondo (paquete)

Directorio o `.awp` (zip) con `aetherwall.json`:

```json
{
  "schema": 1,
  "id": "b3f7…",
  "type": "video | image | animated-image | web | shader",
  "title": "…", "author": "…",
  "license": { "spdx": "CC-BY-4.0", "source": "https://…", "attribution": "…" },
  "entry": "main.mp4",
  "preview": "preview.webp",
  "permissions": [],           // web: "network:https://api.example.com", "audio", "input:mouse"
  "properties": [ … ]          // parámetros configurables por el usuario
}
```

Los archivos multimedia sueltos (p. ej., un `.mp4` importado) se envuelven en un manifiesto implícito.

## Preparación para plugins

- Los contratos de `Abstractions` llevan `[ContractVersion]` y son aditivos (nunca se rompen dentro de una versión mayor).
- Los futuros plugins serán **fuera de proceso** (mismo patrón que WebHost: un ejecutable hijo que habla por pipe). Dan aislamiento, permiten matarlos y admiten cualquier lenguaje o licencia (MPL-2.0 lo permite).
- Manifiesto de plugin con `apiVersion`, `permissions` y firma opcional. El motor lo rechaza si la versión es incompatible.
- No se cargan DLL de terceros en el proceso del motor (evita romper la seguridad y la estabilidad).

## Datos en disco

```
%LOCALAPPDATA%\AetherWall\
  app\           (Velopack: binarios versionados)
  data\library.db  data\settings.json
  library\objects\<sha256[0..2]>\<sha256>.<ext>   (almacén por contenido, deduplicado)
  library\packages\<id>\                          (paquetes desempaquetados)
  cache\thumbnails\  cache\webview2\<id>\
  logs\
```
La ubicación de `library\` es configurable (p. ej., D:).
