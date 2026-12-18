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

## Prototipo 0.0.3 (cierre de Paso 2 + Paso 3)
- [x] Biblioteca en SQLite (`data\library.db`, WAL) con colecciones y migración automática desde `library.json` (pruebas automáticas). ADR-0013
- [x] Perfiles de rendimiento (`Eco`, `Equilibrado`, `Alto rendimiento`) con suspensión profunda (`DeepSuspendTracker`), EcoQoS (`ProcessPowerThrottling`), prioridad `BELOW_NORMAL` y recorte de *working set* (pruebas automáticas)
- [x] Suspensión profunda en `VideoRenderer` (guarda posición y libera `MediaPlayer`/superficie) e `ImageRenderer` (libera caché GPU de animaciones)
- [x] IPC por *named pipe* por usuario (`PipeOptions.CurrentUserOnly`, JSON source-generated con longitud prefijada) para recarga instantánea y estado en vivo (pruebas automáticas + verificación en vivo)
- [x] WebP animado: demultiplexor RIFF `VP8X`/`ANIM`/`ANMF` + decodificación de fotogramas por WIC nativo con composición alfa y *disposal* (pruebas automáticas)
- [x] Ajuste (`FitMode`) y pausa (`PauseMode`) por monitor o global (`AppState` esquema 3 con migración desde v1/v2, pruebas automáticas)
- [x] Refresco automático de la lista de monitores en la app cuando cambian las pantallas con la ventana abierta
- [x] 77 pruebas automáticas en verde (`Core.Tests` + `Engine.Tests`), compilación Release con `-warnaserror` sin avisos

## v0.6.0-alpha (Workshop animado sin NASA, previews al pasar el ratón y brillo redondeado)
- [x] Retirado NASA de **Descubrir** y de `catalog/workshop.json`; añadidos 14 fondos animados MP4 (`1920×1080`, licencia MIT, `javiermmdev/livewallpapers-pro`) en autos, anime, retro/Minecraft, cyberpunk, paisajes, fantasía, sci-fi y espacio
- [x] Filtro **Animados** operativo con 14 loops; nuevas categorías `Retro` y `Paisajes` en `MainWindow.xaml` y `WallhavenProvider.MapQuery`
- [x] Miniaturas automáticas remotas en `MpvVideoPlayer.CaptureFrameBgra` y `VideoThumbnailer` (URLs HTTPS, caché `REMOTE|`, *timeout* 8 s)
- [x] Vista previa de vídeo en bucle tras 2 s de *hover* (`MediaPlayer` compartido silenciado) en **Biblioteca** y **Descubrir**, y resaltado coral redondeado (`CornerRadius="12"`) alrededor de la miniatura
- [x] Pruebas unitarias actualizadas para caché remota en `VideoThumbnailer` y mapeo `retro`/`paisajes` en `WallhavenProvider`

## v0.5.0-alpha (Workshop ligero + Wallhaven SFW + carga automática en Descubrir)
- [x] Catálogo curado `catalog/workshop.json` (`WorkshopCatalogProvider`) con respaldo local offline y `catalog/README.md`
- [x] Conector oficial `WallhavenProvider` (API v1, SFW `purity=100`, panorámicos `>=1080p`, categorías Anime/Autos/Cyberpunk/Espacio/Minimal/Naturaleza)
- [x] Carga automática de recomendados (**Populares**) al abrir **Descubrir**, píldoras de categoría rápidas, cabecera de 2 filas y botón `Descargar`/`Aplicar` fuera de la miniatura
- [x] Fix de espacios sin codificar en URLs de manifiestos de NASA y reemplazo de Openverse (10/día) / Wikimedia (busy) en el flujo por defecto
- [x] Pruebas automáticas para `WallhavenProvider` y `WorkshopCatalogProvider`

## v0.4.0-alpha (M6 · Buscador y descargas)
- [x] Conectores `IContentProvider` permitidos en ADR-0009: **NASA** (imágenes y vídeos MP4), **Openverse** (imágenes CC/PD) y **Wikimedia Commons** (imágenes, GIF animados y vídeos WebM/OGV) con aislamiento de fallos en `ContentAggregator`
- [x] `WallpaperDownloader` con progreso, cancelación, reanudación HTTP `Range` (`.part`), reintentos con *backoff*, deduplicación SHA-256 y metadatos de autor/licencia SPDX en `.attribution.json`
- [x] Vista integrada **Descubrir** en la barra lateral desplegable (filtros por fuente y tipo, chips rápidos, descarga con progreso y botón **Aplicar** en un clic)
- [x] Icono de bandeja Nano Banana (Opción 1: luna crema + insignia roja con la **A**, transparencia real) y corrección del recuadro cuadrado de *hover* en `GridViewItem`
- [x] Pruebas automáticas offline `ContentProviderTests` (proveedores, reanudación, reintentos, deduplicación, atribución)

## v0.1.0-alpha (M5 · Distribución y actualizaciones — MVP completo)
- [x] Integración de Velopack (`1.2.161`) con *hooks* de ciclo de vida en `Program.cs` (detención limpia del motor por IPC, reparación de `Autostart` tras actualizar, eliminación de `HKCU\...\Run` al desinstalar). ADR-0007
- [x] Comprobación y aplicación de actualizaciones en la UI (`UpdateConfig`, `UpdateService`, sección *Actualizaciones* en Configuración + barra interactiva «Actualizar y reiniciar») con soporte para modo portable y `AETHERWALL_UPDATE_URL`
- [x] Herramienta local `vpk` (`.config/dotnet-tools.json`) y script `eng/pack.ps1` para generar `AetherWall-win-Setup.exe`, `.nupkg`, `RELEASES`, `releases.win.json` y `.sha256`
- [x] 114 pruebas automáticas en verde (`Core.Tests` + `Engine.Tests`)

## Prototipo 0.0.6 (M4 · Fondos web interactivos)
- [x] Paquetes `.awp` con manifiesto `aetherwall.json` y extracción segura anti *path traversal*, ADS, symlinks y *zip bombs* (`AwpPackage`, pruebas automáticas)
- [x] Política de seguridad web (`WebSecurityPolicy` / `WebPermissions`): origen virtual HTTPS, navegación externa bloqueada, red bloqueada (403) salvo hosts HTTPS aprobados (pruebas automáticas)
- [x] Proceso hijo aislado `--webhost` (`WebHostRunner`, `CoreWebView2CompositionController`) con pausa (`TrySuspendAsync`) y terminación completa en suspensión profunda (`WebRenderer`)
- [x] Aprobación explícita de permisos en la UI, filtro *Web*, etiqueta `WEB` y vista previa desde `preview` del paquete
- [x] 107 pruebas automáticas en verde (`Core.Tests` + `Engine.Tests`) con suite de paquetes maliciosos

## Prototipo 0.0.5 (reproducción HEVC/H.265 con LibMPV y suspensión profunda con fotograma congelado)
- [x] Respaldo automático con `MpvVideoPlayer` (`Endpne.LibMPV.Windows`, LGPL-2.1) cuando Media Foundation falla por códec ausente (HEVC/H.265, 10-bit, etc.), con decodificación hardware `auto-copy` sobre `Windows.UI.Composition` (pruebas automáticas)
- [x] Umbrales conservadores de suspensión profunda (`Eco` 60 s, `Equilibrado` 5 min, `Alto rendimiento` desactivada) y retención del fotograma pausado congelado al suspender y reanudar (pruebas automáticas). ADR-0014

## Prototipo 0.0.4 (corrección de fallos en medios de alta resolución y diagnóstico)
- [x] Escalado previo de fotogramas GIF/WebP animados mayores que la pantalla (`BgraResampler`, pruebas automáticas)
- [x] Propagación de errores de `ImageRenderer.Present()` a la UI y limpieza de `NoPictureTimer` en `VideoRenderer`
- [x] `VideoCodecProbe` para identificar códecs exactos en MP4/MOV/MKV/WebM cuando falta el decodificador (HEVC, AV1, etc., pruebas automáticas)
- [x] Arrastre recursivo de carpetas y extensiones de vídeo ampliadas (`.mpeg`, `.mpg`, `.ts`, `.m2ts`, `.ogv`, `.3gp`)

## Implementado pero SIN probar a mano
- [ ] Medir en escritorio interactivo la RAM/VRAM de vídeo 4K en suspensión profunda (`docs/BENCHMARKS.md`)
- [ ] Icono y menú de la bandeja (requiere ratón: probar a mano)
- [ ] Selector de archivos y arrastrar y soltar (probar a mano)
- [ ] Sonido de los vídeos
- [ ] Juegos reales (incluida pantalla completa exclusiva) y pausa por bloqueo/pantalla apagada/suspensión
- [ ] Iniciar con Windows en un reinicio real
- [ ] Recuperación tras reiniciar Explorer y tras perder el dispositivo gráfico
- [ ] Estrategia "legacy" (Windows 11 23H2 o anterior) y DPI distinto de 100 %
- [ ] Imágenes AVIF/HEIC; vídeos MKV/WebM/MOV

## Siguiente
- [ ] Probar a mano la lista anterior (incluido el buscador **Descubrir** y el flujo instalar → actualizar con Velopack) y anotar mediciones en `docs/BENCHMARKS.md`
- [ ] Compilar `Engine.exe` como binario NativeAOT separado (requiere aprobar instalación de VS Build Tools C++)
- [ ] Opcional post-MVP: shaders HLSL e interacción con el ratón (M7), SDK de plugins (M8), firma/1.0 (M9)
