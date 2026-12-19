# Benchmarks

Solo mediciones reales. Metodología (manual, prototipo): el motor arranca en un proceso nuevo con un fondo en el monitor secundario, se esperan 15 s y se muestrea durante 20 s. CPU = tiempo de CPU del proceso sobre el total de los 12 núcleos lógicos. RAM = *working set* y bytes privados del proceso. GPU = contadores `GPU Engine` de Windows para ese proceso (3D y VideoDecode). VRAM = máximo de `GPU Process Memory\Dedicated Usage`. El arnés automatizado de `benchmarks/` sigue pendiente.

## Equipos de referencia

| Id | CPU | GPU | RAM | Monitores | SO |
|---|---|---|---|---|---|
| DEV-1 | Ryzen 5 5600G | RTX 4060 (driver 32.0.16.2114) | 32 GB | 1080p165 + 1080p60 | Win 11 26H2 (26300.9974) |
| LOW-1 | _pendiente: iGPU Vega 7 o portátil_ | | | | |

## Consumo del motor

Proceso medido: el motor (`AetherWall.exe --engine`) con la interfaz cerrada, compilación *Release*, un monitor 1080p60.

| Fecha | Versión | Escenario | CPU media | RAM (WS / privada) | GPU 3D | GPU Decode | VRAM | Hilos | Presupuesto RAM | Estado |
|---|---|---|---|---|---|---|---|---|---|---|
| 2026-12-09 | 0.0.1 | Imagen PNG 2560×1440 | 0,01 % | 95 / 75 MB | 0,00 % | 0,00 % | — | 55 | ≤ 40 MB | ❌ RAM |
| 2026-12-09 | 0.0.1 | Vídeo H.264 960×540 | 0,37 % | 159 / 129 MB | 0,04 % | 1,38 % | — | 50 | ≤ 120 MB | ⚠️ RAM |
| 2026-12-09 | 0.0.1 | Imagen PNG 3840×2160 | 0,01 % | 105 / 84 MB | 0,00 % | 0,00 % | 17 MB | 54 | ≤ 40 MB | ❌ RAM |
| 2026-12-09 | 0.0.1 | Vídeo H.264 3840×2160 30 fps | 0,30 % | 343 / 343 MB | 0,85 % | 16,44 % | 330 MB | 46 | ≤ 200 MB | ❌ RAM |
| 2026-12-09 | 0.0.2 | Imagen PNG 3840×2160 | 0,01 % | 107 / 85 MB | 0,00 % | 0,00 % | 17 MB | 54 | ≤ 40 MB | ❌ RAM |
| 2026-12-09 | 0.0.2 | Vídeo H.264 3840×2160 30 fps | 0,29 % | 339 / 328 MB | 0,56 % | 15,70 % | 483 MB | 45 | ≤ 200 MB | ❌ RAM |
| 2026-12-09 | 0.0.2 | Vídeo H.264 1920×1080 30 fps | 0,30 % | 187 / 160 MB | 0,06 % | 4,55 % | 131 MB | 45 | ≤ 120 MB | ❌ RAM |
| 2026-12-09 | 0.0.2 | Vídeo 4K en pausa (ventana maximizada delante) | 0,00 % | 338 / 326 MB | 0,00 % | 0,00 % | 483 MB | 33 | ≤ 25 MB | ❌ RAM |
| 2026-12-09 | 0.0.2 | GIF 640×360, 20 fotogramas, 10 fps (en caché) | 0,01 % | 93 / 68 MB | 0,00 % | 0,00 % | 31 MB | 56 | ≤ 80 MB | ⚠️ RAM (WS) |
| 2026-12-09 | 0.0.2 | GIF 2560×1440, 20 fotogramas, 10 fps (en caché) | 0,04 % | 182 / 155 MB | 0,00 % | 0,00 % | 312 MB | 56 | ≤ 80 MB | ❌ RAM |
| 2026-12-19 | 0.6.1-alpha* | Imagen PNG 3840×2160 | 0,03 % | 15 / 75 MB | 0,00 % | 0,00 % | 17 MB | 60 | ≤ 40 MB | ⚠️ RAM privada |
| 2026-12-19 | 0.6.1-alpha* | Vídeo H.264 1920×1080 (MF, activo) | 0,38 % | 56 / 160 MB | 0,08 % | 4,83 % | 131 MB | 51 | ≤ 120 MB | ⚠️ RAM privada |
| 2026-12-19 | 0.6.1-alpha* | Vídeo H.264 3840×2160 (MF, activo) | 0,27 % | 93 / 338 MB | 0,43 % | 16,13 % | 483 MB | 51 | ≤ 200 MB | ❌ RAM |
| 2026-12-19 | 0.6.1-alpha* | Vídeo HEVC 3840×2160 (`libmpv`, activo) | 10,79 % | 161 / 422 MB | 12,04 % | 11,71 % | 364 MB | 102 | ≤ 200 MB | ❌ CPU/GPU/RAM |
| 2026-12-19 | 0.6.1-alpha* | Vídeo H.264 1920×1080 (MF, en pausa) | 0,08 % | 18 / 125 MB | 0,00 % | 0,00 % | 72 MB | 36 | ≤ 25 MB | ❌ RAM privada |
| 2026-12-19 | 0.6.1-alpha* | Vídeo H.264 3840×2160 (MF, en pausa) | 0,04 % | 18 / 292 MB | 0,00 % | 0,00 % | 260 MB | 36 | ≤ 25 MB | ❌ RAM privada |
| 2026-12-19 | 0.6.1-alpha* | Vídeo HEVC 3840×2160 (`libmpv`, en pausa) | 0,02 % | 15 / 363 MB | 0,00 % | 0,00 % | 355 MB | 99 | ≤ 25 MB | ❌ RAM privada |
| 2026-12-19 | 0.6.1-alpha* | Web HTML/CSS (solo proceso `--engine`) | 0,00 % | 8 / 11 MB | 0,00 % | 0,00 % | 0 MB | 15 | ≤ 40 MB | ✅ |

\* Compilación *Release* local de `0.6.1-alpha` con el arreglo de vista previa (`8ac1491`). Las filas `activo` se midieron con `Pause=Never` (8 s espera + 10 s muestra) y las filas `en pausa` con ventana maximizada delante (`Pause=Covered`).

**WebView2 (delta real sobre el sistema):** sin fondo web ya había 12 procesos `msedgewebview2.exe` en el equipo (787 MB WS / 466 MB privada). Con el fondo web HTML/CSS activo subió a 19 procesos (`--webhost` + `msedgewebview2`): 1.154 MB WS / 623 MB privada (**delta aproximado: +7 procesos, +367 MB WS / +157 MB privada**).

**Motor instalado en espera (referencia real):** `AetherWall.exe` (PID en segundo plano con pausa profunda/reposo) marcó 23,3 MB WS / 119,2 MB privada / 51 hilos.

## Optimización `libmpv` GPU directo + `AetherWallEngine.exe` NativeAOT (2026-12-19)

Cambios medidos en `DEV-1` (mismo material sintético, 1080p60):
1. `MpvVideoPlayer` ahora renderiza directo por GPU (`wid` + `vo=gpu` + `gpu-api=d3d11` + `hwdec=auto-safe` + `fbo-format=rgba8` + `bilinear`, `demuxer-max-bytes=16MiB`, `vd-lavc-threads=2`) en lugar de copiar fotogramas BGRA por CPU.
2. `AetherWallEngine.exe` (`src/AetherWall.Engine.Host`, **6,04 MB** NativeAOT) compila con 0 advertencias/errores usando VS Build Tools C++ (`D:\VSBuildTools`).

| Escenario | Motor | CPU media | RAM (WS / privada) | GPU 3D | GPU Decode | VRAM | Hilos |
|---|---|---:|---:|---:|---:|---:|---:|
| HEVC 4K (`libmpv`, activo) | `AetherWall.exe --engine` (sw BGRA, antes) | 10,79 % | 161 / 422 MB | 12,04 % | 11,71 % | 364 MB | 102 |
| HEVC 4K (`libmpv`, activo) | `AetherWall.exe --engine` (`gpu-d3d11`, `rgba16f`) | 0,93 % | 107 / 506 MB | 3,25 % | 10,51 % | 593 MB | 75 |
| HEVC 4K (`libmpv`, activo) | `AetherWall.exe --engine` (`gpu-d3d11`, `rgba8`) | 1,12 % | 114 / 345 MB | 0,67 % | 10,48 % | 423 MB | 75 |
| Imagen PNG 4K | `AetherWallEngine.exe` (NativeAOT) | 0,00 % | 1 / 68 MB | 0,00 % | 0,00 % | 17 MB | 54 |
| H.264 1080p (MF, activo) | `AetherWallEngine.exe` (NativeAOT) | 0,46 % | 41 / 157 MB | 0,07 % | 5,05 % | 131 MB | 45 |
| H.264 4K (MF, activo) | `AetherWallEngine.exe` (NativeAOT) | 0,47 % | 75 / 323 MB | 0,55 % | 15,82 % | 483 MB | 45 |
| HEVC 4K (`libmpv`, activo) | `AetherWallEngine.exe` (NativeAOT + `gpu-d3d11`) | 0,73 % | 115 / 360 MB | 1,17 % | 10,36 % | 431 MB | 72 |
| H.264 1080p (MF, en pausa) | `AetherWallEngine.exe` (NativeAOT) | 0,01 % | 7 / 123 MB | 0,00 % | 0,00 % | 72 MB | 33 |

Las dos primeras filas son las mediciones originales de 0.0.1 (otro material de prueba). El resto se midió el mismo día con el mismo material sintético; las de 0.0.1 usan el ejecutable portable publicado.

GIF durante la primera vuelta, mientras se decodifica (2560×1440, caso extremo, 2 s de muestra): 4,69 % de CPU (56 % de un núcleo). Sin caché, decodificando siempre, ese mismo GIF costaba 11,72 % en compilación *Debug*. WIC tarda 2,0–2,5 ms por fotograma de 640×360 y 66–70 ms por fotograma de 2560×1440.

Interfaz abierta (0.0.1, proceso aparte, se libera al cerrar la ventana): 156 MB de *working set*, 100 MB privados. Primer arranque del `.exe` portable hasta ver la ventana: 3,5 s (incluye autoextracción). Sin volver a medir en 0.0.2.

## Calidad de escalado (0.0.2)

Material: carta de zonas con rejillas de 1 px y 2 px y texto amarillo, generada a 3840×2160 y 7680×4320. Se captura el monitor 1080p y se compara con la reducción Lanczos del original. PSNR en dB, más es mejor. "Rejilla 2 px" es la desviación típica de una rejilla de líneas horizontales de 2 px, que al reducir a la mitad debe quedar en líneas de 1 px blancas y negras (128 = intacta, 0 = gris uniforme).

| Fondo en monitor 1080p | Versión | PSNR zona de texto | PSNR zona suave | Rejilla 2 px |
|---|---|---|---|---|
| Imagen PNG 4K | 0.0.1 y 0.0.2 | 29,3 | 35,7 | 128 |
| Vídeo H.264 4K | 0.0.1 | 24,3 | 34,3 | 82 |
| Vídeo H.264 4K | 0.0.2 | 26,6 | 35,5 | 128 |
| Vídeo H.264 1080p | 0.0.1 | 23,4 | 34,3 | 128 |
| Vídeo H.264 1080p | 0.0.2 | 23,6 | 35,0 | 128 |

Una rejilla de 1 px a 4K queda en gris uniforme con imagen y con vídeo, en las dos versiones (desviación 0,0; 0,5 en el vídeo 4K de 0.0.1): no hay *aliasing*. La imagen 8K tampoco lo muestra.

## Lectura

- **CPU y GPU cumplen de sobra**: el motor no tiene bucle de render. El vídeo lo decodifica la GPU y lo compone Windows; la imagen se sube una vez; el GIF, tras la primera vuelta, solo alterna superficies.
- **La pausa funciona**: con una ventana maximizada delante, la decodificación baja a 0,00 % y la CPU a 0,00 %. La memoria no se libera en pausa.
- **El escalado del vídeo 4K mejora** en 0.0.2 (+2,3 dB en texto, rejilla intacta) y cuesta 153 MB más de memoria de vídeo. La RAM del proceso es la misma.
- **El vídeo 1080p apenas cambia**: sus bordes de color blandos vienen del submuestreo 4:2:0 del propio archivo.
- **La RAM sigue sin cumplir el presupuesto** en ningún escenario. No se ha trabajado en ello en 0.0.2. Causas probables, sin perfilar: el runtime de .NET con JIT, el driver de Direct3D dentro del proceso (≈50 hilos) y la canalización de Media Foundation. Vías, por orden de coste: (1) NativeAOT; (2) para imágenes fijas, evitar el dispositivo Direct3D por hardware; (3) perfilar la memoria nativa de Media Foundation; (4) soltar el reproductor en pausas largas.
- **Actualización 2026-12-19 (`0.6.1-alpha*`):**
  - El *working set* cayó mucho gracias a `ProcessTuning` (PNG 4K: 107→15 MB, H.264 1080p activo: 187→56 MB, H.264 4K activo: 339→93 MB), aunque la memoria **privada** sigue parecida porque la base (.NET runtime + JIT + Direct3D) no cambió.
  - **Resuelto el mayor cuello de botella:** pasar `libmpv` a renderizado directo D3D11 (`rgba8` + `bilinear`) bajó HEVC 4K de **10,79 % CPU / 12,04 % GPU 3D / 422 MB privada / 102 hilos** a **0,73–1,12 % CPU / 0,67–1,17 % GPU 3D / 345–360 MB privada / 72–75 hilos**.
  - **NativeAOT listo y medido:** `AetherWallEngine.exe` (6,04 MB) compiló al primer intento con VS Build Tools C++ en `D:\VSBuildTools`, reduciendo *working set* en 11–18 MB e hilos en 3–6 en todos los escenarios (PNG 4K: 1 MB WS, pausa 1080p: 7 MB WS / 33 hilos). `MainWindow.EnsureEngine()` y `eng/pack.ps1` lo usan automáticamente cuando está presente.
  - Falta medir: AV1/VP9, vídeo en el monitor de 165 Hz, dos vídeos a la vez, un GIF real largo y un equipo modesto.
