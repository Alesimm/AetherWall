# ADR-0010: Quién escala cada tipo de fondo y cómo se animan los GIF

- Estado: Aceptado
- Fecha: 2026-12-09

## Contexto
Los fondos con más resolución que la pantalla (vídeos 4K en monitores 1080p) se veían peor de lo esperado en el prototipo 0.0.1. Se reprodujo con material sintético (carta de zonas, rejillas de 1 y 2 px y texto de color) capturando el monitor secundario y comparando con una reducción Lanczos de referencia:

- **Imágenes fijas**: correctas. WIC con el filtro Fant promedia todos los píxeles de origen; no hay *aliasing* ni con 8K.
- **Vídeo**: el reproductor recibía una superficie del tamaño del monitor y era Media Foundation quien reducía. El resultado emborronaba los bordes de color y perdía detalle fino. En la zona de texto: 24,3 dB de PSNR, frente a 29,3 dB de la misma imagen como fondo fijo.

Además, los GIF se mostraban como imagen fija.

## Decisión
1. **Imágenes fijas**: se escalan una vez, en CPU, a los píxeles exactos del monitor. Fant al reducir, bicúbico al ampliar. Los modos de ajuste (rellenar, ajustar, estirar, centrar) se resuelven en `Layout.Place` (Core, con pruebas) antes de decodificar.
2. **Vídeo**: la superficie del reproductor conserva el tamaño real del vídeo y es el compositor de Windows quien lo lleva al monitor. Solo si el vídeo supera el doble de lo que el monitor necesita, el reproductor lo reduce a ese doble (un 8K en 1080p ocupa una superficie 4K, no 8K).
3. **GIF animados**: se decodifican fotograma a fotograma, a su ritmo, durante la primera vuelta. Cada fotograma terminado se guarda en su propia superficie de GPU; al completar la vuelta se cierra el decodificador y un temporizador alterna superficies. Límite: 384 MB de fotogramas por animación; por encima se sigue decodificando al vuelo en una sola superficie.
4. El ajuste de vídeos y GIF lo hace el pincel de composición (`CompositionStretch`), con el mismo significado que en las imágenes fijas.

## Alternativas consideradas
- **Dejar que Media Foundation reduzca** (0.0.1): menos memoria de vídeo, peor imagen. Descartada: la calidad era justo la queja.
- **Convertir los GIF a MP4** al importarlos y reproducirlos como vídeo: memoria acotada sea cual sea la duración, pero el submuestreo de color 4:2:0 estropea los bordes nítidos típicos de un GIF, y añade conversión, caché en disco y esperas.
- **Decodificar el GIF siempre al vuelo**: memoria mínima, pero WIC tarda 2 ms por fotograma de 640×360 y 66 ms por fotograma de 2560×1440 (medido), es decir, hasta el 141 % de un núcleo de forma permanente.
- **Fotogramas del GIF en RAM**: mismo ahorro de CPU, pero la memoria la paga el proceso en lugar de la GPU.

## Consecuencias
+ Vídeo 4K en 1080p: 26,6 dB en la zona de texto (antes 24,3) y las rejillas de 2 px se conservan íntegras.
+ GIF en reproducción estable: ≈ 0,01–0,04 % de CPU, sin decodificador abierto.
− Vídeo 4K en 1080p: 483 MB de memoria de vídeo frente a 330 MB (medido). La RAM del proceso no cambia.
− Un GIF usa memoria de vídeo proporcional a tamaño × fotogramas, hasta 384 MB. En gráficas integradas esa memoria sale de la RAM del sistema.
− El vídeo 1080p en un monitor 1080p sigue mostrando bordes de color blandos: es el submuestreo 4:2:0 del propio archivo, no del escalado.
− Los WebP animados siguen fijos: el códec WebP de Windows solo entrega el primer fotograma.

Cifras completas en `docs/BENCHMARKS.md`.
