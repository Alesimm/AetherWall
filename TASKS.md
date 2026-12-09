# TASKS

Leyenda: [ ] pendiente · [~] en curso · [x] hecho y verificado · [!] bloqueado o con reservas

## Misión 1: Auditoría, investigación y plan maestro
- [x] Diagnóstico del entorno, investigación, arquitectura, roadmap, ADR 0001–0009
- [x] Licencia MIT; enfoque: uso propio y de amigos
- [x] Repo privado en GitHub; alertas de Dependabot activadas
- [!] Protección de `main`: no disponible en GitHub Free con repo privado. Se trabaja en ramas y PR por convención

## Prototipo 0.0.1 (adelanta lo esencial de M0–M3)
- [x] .NET SDK 10.0.405 en `D:\AetherWall-dev` (sin Visual Studio ni instalaciones globales)
- [x] Solución con `Core`, `Engine`, `App` y pruebas; `dotnet build` sin avisos
- [x] Integración con el escritorio "raised" (probado en 26H2, dos monitores)
- [x] Fondo de imagen (probado: PNG 2560×1440 → 1080p)
- [x] Fondo de vídeo por GPU (probado: H.264 MP4 en ambos monitores)
- [x] Cambio en caliente al modificar el estado (probado)
- [x] Interfaz: galería, aplicar y quitar fondo (probado mediante UI Automation), instancia única (probado)
- [x] El motor sigue al cerrar la interfaz y se cierra solo sin fondos (probado)
- [x] Ejecutable portable único (probado desde una carpeta limpia)
- [x] Mediciones reales en `docs/BENCHMARKS.md`

## Prototipo 0.0.2
Todo lo marcado se probó en el monitor secundario (1080p60) con material sintético 4K/8K; el detalle de cada medición está en `docs/BENCHMARKS.md`.

### Calidad con fondos mayores que la pantalla
- [x] Diagnóstico medido: las imágenes fijas ya escalaban bien; el vídeo perdía nitidez porque lo reducía Media Foundation
- [x] Vídeo a su resolución real, escalado por el compositor (4K → 1080p: texto +2,3 dB, rejilla de 2 px intacta). ADR-0010
- [x] Imágenes 4K y 8K sin *aliasing* (PNG y JPG); bicúbico al ampliar
- [x] Rotación EXIF de fotos (pruebas automáticas con JPEG girado)
- [x] Modos de ajuste: rellenar, ajustar, estirar, centrar (imagen, vídeo y GIF: capturas revisadas; imagen: además pruebas automáticas)
- [x] Vídeos que informan su tamaño tarde ya no quedan con la forma equivocada (corregido; el caso real "0×0" de los registros no se pudo reproducir con material propio)

### GIF animados
- [x] Reproducción a su velocidad (20 fotogramas a 10 fps: bucle medido de 2,01 s)
- [x] Caché de fotogramas en GPU: 0,01–0,04 % de CPU tras la primera vuelta
- [x] Reglas de composición del GIF (parches, borrar, deshacer): pruebas automáticas
- [ ] WebP animado: el códec de Windows solo entrega el primer fotograma. Hace falta otro decodificador
- [ ] GIF que no caben en la caché (más de 384 MB): funcionan decodificando al vuelo, con mucha CPU. Sin probar con un GIF real largo

### Pausa
- [x] Ventana maximizada, pantalla completa, dos ventanas acopladas, minimizar y restaurar (probado con ventanas de prueba). ADR-0011
- [x] No pausa con una ventana pequeña ni con una superposición translúcida a pantalla completa (probado)
- [x] Modos "solo pantalla completa" y "nunca" (probado)
- [x] Pausa pedida antes de que el vídeo termine de abrirse (probado: decodificación GPU a 0 hasta destapar)
- [x] El GIF también se pausa (probado)
- [ ] Juegos reales, incluida pantalla completa exclusiva
- [ ] Pausa por bloqueo de sesión, pantalla apagada y suspensión

### Configuración y biblioteca
- [x] Iniciar con Windows: el interruptor escribe y borra el valor de `HKCU\...\Run` (probado en la interfaz y con pruebas automáticas contra una clave temporal). ADR-0012
- [ ] Iniciar con Windows en un reinicio real, incluido el reintento si Explorer no está listo
- [x] Ajustes en caliente: sonido, modo de pausa, ajuste (probado en la interfaz; el motor reconstruye el fondo)
- [x] Favoritos, filtros y búsqueda (probado mediante UI Automation)
- [x] Aviso en la app cuando falta el códec (probado con un vídeo HEVC, sin la extensión instalada)
- [x] Archivo desaparecido: el motor lo deja anotado en `engine-status.json` (probado); el aviso correspondiente en la app, sin probar
- [x] Migración de los ajustes de 0.0.1 (pruebas automáticas)

### Monitores
- [x] Identificador estable de monitor; los fondos se guardan con él (probado en la interfaz)
- [!] Conexión y desconexión en caliente: durante las pruebas el monitor principal desapareció unos dos minutos y la ventana del fondo se recolocó sola en el que quedaba (visto en el árbol de ventanas, sin captura). No cuenta como prueba completa
- [ ] DPI distinto de 100 % (los dos monitores están al 100 %)

### Calidad del proyecto
- [x] 69 pruebas (49 de `Core`, 20 de `Engine`), compilación sin avisos con `-warnaserror`
- [x] `.github/workflows/ci.yml` (build + test, acciones fijadas por SHA) y `dependabot.yml`
- [ ] Primera ejecución del CI en GitHub (requiere subir la rama)

## Implementado pero SIN probar (viene de 0.0.1)
- [ ] Icono y menú de la bandeja (requiere ratón: probar a mano)
- [ ] Selector de archivos y arrastrar y soltar (probar a mano)
- [ ] Sonido de los vídeos
- [ ] Recuperación tras reiniciar Explorer y tras perder el dispositivo gráfico
- [ ] Estrategia "legacy" (Windows 11 23H2 o anterior)
- [ ] Imágenes WebP/AVIF/HEIC; vídeos MKV/WebM/MOV

## Siguiente
- [ ] Probar a mano las listas anteriores y corregir lo que falle
- [ ] Reducir la RAM del motor: sigue por encima del presupuesto en todos los escenarios (ideas en `docs/BENCHMARKS.md`)
- [ ] WebP animado
- [ ] Colecciones; ajuste y pausa por pantalla
- [ ] Refrescar la lista de pantallas en la app cuando cambian con la ventana abierta
- [ ] Instalador con Velopack (M5)
- [ ] Fondos web aislados (M4)
