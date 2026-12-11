# ADR-0013: Biblioteca en SQLite, IPC por *named pipe*, suspensión profunda y WebP animado

- Estado: Aceptado
- Fecha: 2026-12-11

## Contexto
El prototipo `0.0.2` usaba `library.json` sin colecciones, vigilancia de archivos (`FileSystemWatcher`) como único canal entre la UI y el motor, dejaba el reproductor de vídeo y el caché GPU de animaciones en memoria durante pausas largas (~326 MB de RAM / 483 MB de VRAM en vídeo 4K pausado), y mostraba los WebP animados como imagen fija porque el códec WIC de Windows solo expone un fotograma.

## Decisión
1. **Biblioteca en SQLite (`data\library.db`)**: se migra a `Microsoft.Data.Sqlite` en modo WAL con tablas `items`, `collections` y `collection_items` (`SqliteLibraryStore` en `AetherWall.Core`, 100 % compatible con NativeAOT). Al abrir una base de datos vacía si existe `library.json`, se importan automáticamente todos los ítems y favoritos previos.
2. **IPC por *named pipe* por usuario**: `IpcServer` e `IpcClient` con `PipeOptions.CurrentUserOnly` y mensajes JSON con longitud prefijada generados por fuente (`CoreJsonContext`). La UI envía `reload` al instante tras guardar `state.json` y consulta `status` (monitores activos, suspensión profunda, RAM y problemas). `FileSystemWatcher` se mantiene como respaldo.
3. **Perfiles de rendimiento, suspensión profunda y EcoQoS**:
   - `AppState` pasa al esquema `3` (migración automática desde v1 y v2) añadiendo `Profile` (`Eco`, `Balanced`, `HighPerformance`) y ajustes opcionales por monitor (`MonitorOverrides` para `Fit` y `Pause`).
   - `DeepSuspendTracker` (lógica pura en `Core`) pasa un monitor pausado a `DeepSuspended` tras 10 s (`Eco`), 30 s (`Balanced`) o 120 s (`HighPerformance`). En suspensión profunda, `VideoRenderer` guarda la posición y libera `MediaPlayer` + superficie GPU, e `ImageRenderer` libera el caché GPU de animaciones; al reanudar se reconstruyen automáticamente.
   - El motor corre con prioridad `BELOW_NORMAL`, aplica EcoQoS (`ProcessPowerThrottling`) según el perfil y recorta el *working set* tras cargas o suspensiones profundas (`ProcessTuning`).
4. **WebP animado sin dependencias externas**: `WebpAnimatedImage` demultiplexa los bloques RIFF `VP8X`/`ANIM`/`ANMF` en C# puro, envuelve cada fotograma como WebP individual para que lo decodifique el códec WIC nativo de Windows y compone sobre el lienzo respetando *disposal* y mezcla alfa premultiplicada.

## Consecuencias
+ Colecciones persistentes en SQLite con integridad referencial y migración transparente desde `0.0.1`/`0.0.2`.
+ Respuesta inmediata de la UI al motor y telemetría en vivo (RAM y estado de suspensión) sin leer archivos en disco en cada consulta.
+ WebP animado funcional con cero dependencias nativas adicionales y compatibilidad total con NativeAOT.
+ El motor sigue siendo compatible con NativeAOT; compilar `Engine.exe` como binario NativeAOT separado queda listo para cuando se instalen las Build Tools de C++ (nivel B).
− La reanudación desde suspensión profunda en vídeo introduce una breve recarga del reproductor hasta retomar la posición guardada.
