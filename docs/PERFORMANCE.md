# Estrategia de rendimiento

El rendimiento es un requisito funcional, no una optimización posterior. Todas las cifras son **objetivos**. Los resultados reales se anotan en `docs/BENCHMARKS.md` y **nunca se inventan**.

## Presupuestos (motor, sin contar la UI)

| Escenario (1080p, un monitor) | RAM (working set privado) | CPU (media) | GPU 3D | Notas |
|---|---|---|---|---|
| Motor inactivo / todo pausado | ≤ 25 MB | ≈ 0 % | 0 % | sin hilos de render activos |
| Imagen estática | ≤ 40 MB | 0 % tras el primer fotograma | 0 % | se presenta una vez y no hay bucle |
| GIF/WebP animado | ≤ 80 MB | ≤ 1 % | ≤ 2 % | fotogramas en caché acotada |
| Vídeo H.264 1080p30 (hw) | ≤ 120 MB | ≤ 2 % | ≤ 3 % (+ motor de vídeo) | decodificación NVDEC/DXVA |
| Vídeo 4K60 HEVC/AV1 (hw) | ≤ 200 MB | ≤ 4 % | ≤ 6 % | |
| Shader nativo a 30 FPS | ≤ 60 MB | ≤ 1 % | depende del shader | limitador de FPS |
| Fondo web (proceso WebHost) | ≤ 180 MB adicionales | ≤ 3 % | depende del contenido | se termina el proceso en suspensión profunda |
| UI abierta | ≤ 180 MB | — | — | arranque en frío ≤ 1,5 s |
| Arranque del motor hasta el primer fotograma | ≤ 300 ms (imagen) / ≤ 800 ms (vídeo) | | | NativeAOT |

Porcentajes de CPU medidos sobre el total de núcleos lógicos del Ryzen 5 5600G. Se recalibrarán en hardware modesto.

## Técnicas

1. **Proceso del motor NativeAOT**: sin JIT, arranque rápido, menos memoria y GC en modo *workstation non-concurrent* con `GCHeapHardLimit` opcional.
2. **Un único dispositivo D3D11 compartido** por adaptador, con un swap chain por monitor.
3. **Contenido estático = cero render**: solo se presenta ante `WM_SIZE`, cambio de DPI o cambio de contenido.
4. **Vídeo**: `IMFMediaEngine` en modo *frame server* → `TransferVideoFrame` a una textura solo cuando `OnVideoStreamTick` indica un fotograma nuevo. Nunca se renderiza a la frecuencia del monitor si el vídeo va a 30 FPS. Con 165 Hz + 60 Hz, cada monitor tiene su propio ritmo.
5. **Decodificar a la resolución de salida**: se ofrece una versión reducida si el vídeo supera la resolución del monitor (perfil Eco).
6. **Limitador de FPS** con `FrameLatencyWaitableObject` + temporizador de alta resolución (`CreateWaitableTimerEx` con `HIGH_RESOLUTION`) para no hacer *busy-wait*.
7. **Contenido compartido**: si dos monitores usan el mismo vídeo en modo "sincronizado", se decodifica **una vez** y se presenta en ambos.
8. **Pausa real**: ver `RESEARCH.md §6`. Pausa → suspensión profunda (se liberan decodificador, texturas y WebHost) tras 30 s (configurable).
9. **Prioridad**: el motor corre con prioridad `BELOW_NORMAL` y *EcoQoS* (`SetProcessInformation(ProcessPowerThrottling)`) en el perfil Eco y cuando todo está pausado. Windows lo enruta a núcleos eficientes o a frecuencias bajas.
10. **Audio**: silenciado por defecto. El pipeline de audio solo se crea si el volumen es > 0.
11. **Miniaturas**: generadas una vez, WebP 320 px, en caché.

## Perfiles

| | Eco | Equilibrado (defecto) | Alto rendimiento | Personalizado |
|---|---|---|---|---|
| FPS máx. (shader/web) | 30 | 60 | frecuencia del monitor | libre |
| Pausar si hay app a pantalla completa | sí, en todos los monitores | sí, en ese monitor | sí, en ese monitor | configurable |
| Pausar si hay ventana maximizada | sí | no | no | configurable |
| Pausar con batería | sí | con ahorro de energía | no | configurable |
| Resolución de decodificación | ≤ monitor | nativa | nativa | configurable |
| Suspensión profunda tras | 10 s | 30 s | 120 s | configurable |
| EcoQoS | siempre | si está pausado | no | configurable |

## Medición

- **Arnés propio** (`benchmarks/`): lanza el motor con un fondo, espera la estabilización y muestrea durante 60 s con `GetProcessMemoryInfo`, tiempos de CPU del proceso y contadores PDH `GPU Engine` (por proceso: 3D, VideoDecode). Exporta JSON y Markdown.
- **PresentMon** (opcional) para verificar el ritmo de presentación real.
- Toda regresión de más de un 10 % respecto a la línea base bloquea el merge (CI local; los runners de GitHub no tienen GPU, así que los benchmarks de GPU son **manuales** y se documentan).
