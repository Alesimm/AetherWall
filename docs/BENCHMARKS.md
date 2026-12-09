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
- Falta medir: HEVC/AV1/VP9, vídeo en el monitor de 165 Hz, dos vídeos a la vez, un GIF real largo y un equipo modesto.
