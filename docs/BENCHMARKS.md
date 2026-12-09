# Benchmarks

Solo mediciones reales. Metodología actual (manual, prototipo): el motor arranca con un fondo, se espera 15 s y se muestrea durante 20–30 s. CPU = tiempo de CPU del proceso sobre el total de los 12 núcleos lógicos. RAM = *working set* y bytes privados del proceso. GPU = contadores `GPU Engine` de Windows para ese proceso (3D y VideoDecode). El arnés automatizado de `benchmarks/` sigue pendiente.

## Equipos de referencia

| Id | CPU | GPU | RAM | Monitores | SO |
|---|---|---|---|---|---|
| DEV-1 | Ryzen 5 5600G | RTX 4060 (driver 32.0.16.2114) | 32 GB | 1080p165 + 1080p60 | Win 11 26H2 (26300.9974) |
| LOW-1 | _pendiente: iGPU Vega 7 o portátil_ | | | | |

## Resultados

Proceso medido: el motor (`AetherWall.exe --engine`) con la interfaz cerrada.

| Fecha | Versión | Equipo | Escenario | CPU media | RAM (WS / privada) | GPU 3D | GPU Decode | Hilos | Presupuesto RAM | Estado |
|---|---|---|---|---|---|---|---|---|---|---|
| 2026-12-09 | 0.0.1 | DEV-1 | Imagen PNG 2560×1440 en un monitor 1080p | 0,01 % | 95 / 75 MB | 0,00 % | 0,00 % | 55 | ≤ 40 MB | ❌ RAM por encima |
| 2026-12-09 | 0.0.1 | DEV-1 | Vídeo H.264 960×540 en un monitor 1080p | 0,37 % | 159 / 129 MB | 0,04 % | 1,38 % | 50 | ≤ 120 MB | ⚠️ RAM algo por encima |
| 2026-12-09 | 0.0.1 | DEV-1 | Vídeo (monitor 2) + imagen (monitor 1) | 0,19 % | 178 / 152 MB | 0,04 % | 1,38 % | 94 | — | — |

Interfaz abierta (proceso aparte, se libera al cerrar la ventana): 156 MB de *working set*, 100 MB privados. Primer arranque del `.exe` portable hasta ver la ventana: 3,5 s (incluye autoextracción).

## Lectura

- **CPU y GPU cumplen de sobra**: el motor no tiene bucle de render. El vídeo lo decodifica la GPU y lo compone Windows; la imagen se sube una vez y no se vuelve a tocar.
- **La RAM no cumple el presupuesto.** Causas probables, sin perfilar todavía: el runtime de .NET con JIT (el prototipo no usa NativeAOT), el driver de Direct3D dentro del proceso para las imágenes (≈50 hilos) y la canalización de Media Foundation para el vídeo.
- Vías de mejora, por orden de coste: (1) compilar el motor con NativeAOT; (2) para imágenes fijas, evitar el dispositivo Direct3D por hardware (WARP o el propio fondo de Windows mediante `IDesktopWallpaper`); (3) perfilar la memoria nativa de Media Foundation.
- Falta medir: vídeo 1080p/4K, HEVC/AV1/VP9, vídeo en el monitor de 165 Hz, dos vídeos a la vez, estado en pausa y un equipo modesto.
