# ADR-0014: Respaldo con LibMPV para HEVC/10-bit y fotograma congelado en suspensión profunda

- Estado: Aceptado
- Fecha: 2026-12-11

## Contexto
Tras el prototipo `0.0.4` aparecieron dos problemas en uso real:
1. Vídeos 4K codificados en **HEVC (H.265)** (p. ej. `bmw-m4-under-crimson-leaves-wallsflow-com.mp4`) fallaban con `SourceNotSupported (0xC00D5212)` porque Windows 11 no incluye la extensión HEVC gratuita.
2. Durante sesiones largas con una ventana a pantalla completa, la suspensión profunda se activaba a los 30 s (`Equilibrado`) o 10 s (`Eco`) y ponía la superficie en negro (`_visuals.Content.Brush = null`), dando la impresión de que el fondo había desaparecido en lugar de quedarse pausado.

## Decisión
1. **Respaldo automático con LibMPV (`Endpne.LibMPV.Windows`, LGPL-2.1)**:
   - Media Foundation (`MediaPlayer`) sigue siendo el camino principal (cero copias y composición directa DWM) para H.264, VP9, AV1 y todo códec soportado por Windows.
   - Si `MediaPlayer` falla con `SourceNotSupported`/`DecodingError`, abre sin imagen (`0×0` tras 4 s) o lanza excepción al iniciar, `VideoRenderer` cambia automáticamente a `MpvVideoPlayer` (`hwdec=auto-copy`, salida `bgr0` por `MPV_RENDER_API_TYPE_SW` hacia `CompositionDrawingSurface` con `DirectXAlphaMode.Ignore`). Así se reproducen vídeos HEVC/H.265, 10-bit, MKV, etc. sin depender de la tienda de Microsoft y conservando compatibilidad con el escritorio *raised* de Windows 11 24H2+.
   - Se desactiva la copia de `arm64` en el paquete NuGet (`MpvWindowsArm64Enabled=false`) y solo se empaqueta `libmpv\win-x64\libmpv-2.dll`.
2. **Suspensión profunda sin pantalla en negro y tiempos más conservadores**:
   - Nuevos umbrales de suspensión profunda: `Eco = 60 s`, `Equilibrado = 5 min`, `Alto rendimiento = desactivada (infinito)`.
   - Al entrar en suspensión profunda, tanto `VideoRenderer` (mediante captura de miniatura en la posición guardada o manteniendo la última superficie de `LibMPV`) como `ImageRenderer` (conservando 1 fotograma del caché) mantienen el **último fotograma pausado visible** hasta que el reproductor reanuda por completo.

## Consecuencias
+ Los vídeos HEVC (H.265) y formatos no cubiertos por Media Foundation pasan a reproducirse automáticamente sin instalar extensiones externas.
+ El fondo nunca se vuelve negro al entrar o salir de suspensión profunda, y no se descarga tras solo 30 s en pantalla completa.
− El binario portable `AetherWall.exe` aumenta de ~93 MB a ~135–145 MB al incluir `libmpv-2.dll` (x64).
