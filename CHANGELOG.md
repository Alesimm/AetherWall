# Changelog

Formato: [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/). Versionado: [SemVer](https://semver.org/lang/es/).

## [Unreleased]

## [0.6.1-alpha] - 2026-12-18
Panel flotante ampliado de vista previa (vídeo e imagen) tras 2 segundos de *hover*.

### Fixed
- **Vista previa ampliada más fiable (`HoverPreviewOverlay`)**: en lugar de incrustar el `MediaPlayerElement` dentro de cada tarjeta de la galería (donde WinUI 3 podía no mostrarlo o dejarlo en blanco mientras cargaba), ahora se abre un panel flotante ampliado (`600×338` en `16:9`) con animación suave tras 2 s sobre cualquier tarjeta de **vídeo o imagen** (local en **Biblioteca** o remota en **Descubrir**). Muestra la imagen ampliada/alta resolución, reproduce el vídeo en bucle silenciado con indicador de carga y vuelve a la miniatura si falla el códec.
- **Flecha vertical residual junto a las categorías**: añadida `VerticalScrollBarVisibility="Disabled"` al `ScrollViewer` de las píldoras en **Descubrir**.

## [0.6.0-alpha] - 2026-12-18
Catálogo animado ampliado (sin NASA), vista previa de vídeo al pasar el ratón y resaltado redondeado de tarjetas.

### Added
- **14 fondos animados MP4 con licencia MIT en el Workshop (`catalog/workshop.json`)**: reemplazados los vídeos de NASA por loops de escritorio (`1920×1080`) de [`javiermmdev/livewallpapers-pro`](https://github.com/javiermmdev/livewallpapers-pro) en **Autos** (BMW M4, Nissan GT-R R34, Mazda RX-7), **Anime** (One Piece Gear 5, Girl with Dog), **Retro** (Minecraft Snowy Campfire), **Cyberpunk**, **Paisajes** (Rainy Forest, Urban Life Street), **Fantasía**, **Sci-fi** y **Espacio**.
- **Vista previa de vídeo tras 2 segundos al pasar el ratón**: en tarjetas de vídeo locales (**Biblioteca**) y remotas (**Descubrir**), un único `MediaPlayer` silenciado en bucle muestra el movimiento dentro de la propia miniatura y se detiene al retirar el cursor.
- **Miniaturas automáticas de vídeos remotos con `libmpv`**: `MpvVideoPlayer.CaptureFrameBgra` y `VideoThumbnailer` aceptan ahora URLs HTTPS (caché SHA-256 con prefijo `REMOTE|`, límite de 2 decodificaciones simultáneas y *timeout* de 8 s) para extraer fotogramas reales de los fondos del Workshop sin miniatura separada.
- **Categorías `Retro` y `Paisajes` en Descubrir**: nuevo chip `Retro` (`retro synthwave`) y renombrado `Naturaleza` → `Paisajes` en `MainWindow.xaml` y `WallhavenProvider.MapQuery`.

### Changed
- **Resaltado redondeado al pasar el ratón**: cada tarjeta en **Biblioteca** y **Descubrir** ilumina únicamente su miniatura con un borde y brillo coral sutil (`CornerRadius="12"`, animación `Opacity` de `140/180 ms`).
- **Retirado NASA de Descubrir**: eliminada la fuente **NASA Vídeos** de `DiscoverProviderChoices` y del agregador por defecto (`Workshop` y `Wallhaven` quedan activos).

## [0.5.0-alpha] - 2026-12-18
AetherWall Workshop + Wallhaven SFW en **Descubrir** con carga automática de recomendados.

### Added
- **AetherWall Workshop (`catalog/workshop.json` + `WorkshopCatalogProvider`)**: catálogo curado y ligero de fondos animados (`.mp4`/`.webm`/`.gif`/`.awp`) servido desde GitHub sin backend propio, con copia local offline. Cualquier nuevo fondo añadido por PR aparece al instante en todas las apps instaladas.
- **Conector oficial Wallhaven v1 (`WallhavenProvider`)**: fondos panorámicos `16:9`/`16:10`/`21:9` (`>=1080p` hasta 4K) de **Anime**, **Autos**, **Cyberpunk**, **Espacio**, **Minimal** y **Naturaleza**, **SFW (`purity=100`)** por defecto, sin clave obligatoria (`45 req/min`).
- **Carga automática de recomendados y categorías rápidas**: al abrir **Descubrir** se cargan al instante los fondos **Populares**; cabecera ordenada en 2 filas con píldoras de categoría (`Populares`, `Animados`, `Anime`, `Autos`, `Cyberpunk`, `Espacio`, `Minimal`, `Naturaleza`) y recarga instantánea al cambiar fuente o tipo.

### Fixed
- **Buscador más fiable y rápido**: reemplazados Openverse (limitado a 10 búsquedas anónimas/día) y Wikimedia Commons (`cirrussearch-too-busy-error`) en el flujo por defecto por **Workshop + Wallhaven + NASA Vídeos**.
- **URLs con espacios en manifiestos de NASA**: `ContentHttp.EnsureHttps` codifica espacios para evitar errores al resolver vídeos.
- **Tarjetas más limpias**: el botón `Descargar` / `Cancelar` / `Aplicar` pasa debajo de la miniatura, dejando la imagen despejada.

## [0.4.0-alpha] - 2026-12-18
Hito M6 (Buscador y descargas de fondos con licencia verificable).

### Added
- **Buscador integrado «Descubrir» (`ContentProviders.cs`, `RemoteWallpaperItem.cs`, `DiscoverView`)**: búsqueda unificada sin claves API en **NASA** (imágenes y vídeos MP4), **Openverse** (imágenes CC/PD, `mature=false`) y **Wikimedia Commons** (imágenes, GIF animados y vídeos WebM/OGV). Filtros por fuente y tipo (`Todo`, `Imágenes`, `Animados / Vídeo`), chips de sugerencias rápidas y aislamiento de fallos por proveedor. ADR-0009.
- **Gestor de descargas resiliente (`WallpaperDownloader`)**: progreso en vivo, cancelación, reanudación HTTP `Range` sobre `.part`, reintentos automáticos con *backoff*, deduplicación por SHA-256 y guardado automático de procedencia, autor y licencia SPDX en `.attribution.json` junto a cada archivo en `%LOCALAPPDATA%\AetherWall\library\downloads`. Añade automáticamente a la biblioteca SQLite y permite aplicar en un clic.
- **Icono de bandeja generado con Nano Banana (`AetherWallTray.ico`, Opción 1)**: luna creciente marfil con contorno negro grueso e insignia roja con la **A** (con transparencia real por *flood fill* conectado a bordes).
- **Suite de pruebas `ContentProviderTests`**: pruebas deterministas con `HttpMessageHandler` simulado para proveedores, agregador, reintentos, reanudación HTTP `Range`, deduplicación SHA-256 y atribución SPDX.

### Fixed
- **Recuadro cuadrado de *hover* en tarjetas (`MainWindow.xaml`)**: reemplazada la plantilla por defecto de `GridViewItem` por un `ContentPresenter` limpio en Biblioteca y Descubrir.

## [0.3.1-alpha] - 2026-12-18
### Fixed
- **Icono de la bandeja y logo de la barra lateral no aparecían en la versión instalada**: los archivos `AetherWallTray.ico` y `AetherWallMark.png` no se copiaban al publicar (`Assets\` quedaba vacío). Ahora se incluyen en la salida y el logo se carga desde disco.
- **Parpadeo del fondo al minimizar/restaurar ventanas**: la pausa por ventanas se aplica con un pequeño retardo (700 ms) para absorber las ráfagas de eventos de Windows; reanudar sigue siendo inmediato. Prueba automática añadida.

### Changed
- **Interfaz más compacta y ordenada**: «Biblioteca» más grande (`30` px), selector de pantalla y botón «Añadir» más pequeños (`32` px de alto, esquinas de `8` px), buscador propio redondeado entre ambos, píldoras de colecciones más pequeñas y márgenes unificados.
- **Barra inferior más limpia**: se elimina el texto «Activo, MB, en pausa»; el estado del motor queda solo en el punto verde de la barra lateral.
- **Animación de la barra lateral al quitar el ratón**: breve periodo de gracia, las etiquetas se desvanecen primero y la barra se recoge con un movimiento suave; si el cursor vuelve a entrar continúa desde donde estaba, sin saltos.
- **Comprobación de actualizaciones menos frecuente**: una al abrir y después cada 6 horas.

## [0.3.0-alpha] - 2026-12-18
### Added
- **Barra lateral desplegable al pasar el ratón**: riel compacto de iconos (`64` px) que se despliega suavemente (`212` px, `CubicEase`) al acercar el cursor revelando las etiquetas y vuelve a contraerse al retirarlo, sin desplazar ni mover las tarjetas de la galería.
- **Ventanas modales animadas centradas**: todos los avisos, errores y alertas de actualización se despliegan en el centro con fondo atenuado, animación de escala/traslación fluida y botón `×` para cerrar.
- **Comprobación automática periódica de actualizaciones**: consulta GitHub Releases al iniciar y cada 10 minutos en segundo plano, mostrando automáticamente el modal centrado con **Actualizar ahora** y barra de progreso en vivo.
- **Nuevo icono dedicado para la bandeja del sistema (`AetherWallTray.ico`)**: luna creciente marfil con contorno negro grueso e insignia roja bermellón con la **A** de AetherWall.
- **Metadatos de resolución en tarjetas**: muestra el tipo y resolución real debajo de cada fondo (`Vídeo, 1920×1080`, `Imagen, 3840×2160`).

### Changed
- **Paleta obsidiana + coral (`#0E0F11` / `#0A0B0D` / `#F07D63`)** con cabecera limpia (`Biblioteca`, selector de pantallas, búsqueda, `+ Añadir`), fila de píldoras de colecciones, controles rápidos (`Pausar` / `Quitar fondo`) y tarjeta punteada `+ Añadir fondo`.

## [0.2.2-alpha] - 2026-12-18
### Changed
- **Nuevo diseño visual editorial (obsidiana + durazno cálido)**:
  - Cabecera superior minimalista con pestañas horizontales subrayadas (`Todos`, `Favoritos`, `Imágenes`, `Vídeos`, `Web`), búsqueda desplegable, botón `+ Añadir` y acceso directo a Configuración.
  - Banner superior **«En uso ahora»** con la obra activa de fondo, título editorial *serif* (`Georgia`), menú rápido **Cambiar fondo** y botón interactivo **Pausar / Reanudar** por IPC.
  - Galería agrupada por tipo (**Vídeos**, **Imágenes** con tarjeta `+ Añadir imagen`, **Web**) con títulos limpios debajo de cada miniatura, borde durazno e insignia **✓ En uso**, y barra de estado minimalista al pie.

## [0.2.1-alpha] - 2026-12-18
### Changed
- **Icono de marca más visible**: ampliado el icono lateral junto a «AetherWall» (`22×22` → `34×34` px) y ajustada la cabecera de la barra lateral (`58` px) para mayor presencia visual.

## [0.2.0-alpha] - 2026-12-18
Rediseño visual profesional oscuro, nueva identidad artesanal, miniaturas de vídeo con respaldo LibMPV y actualizaciones automáticas para el repositorio público.

### Added
- **Miniaturas de vídeo con respaldo LibMPV (`VideoThumbnailer`)**: cuando Windows Explorer no puede generar vista previa por falta de códec (HEVC/H.265, AV1, 10-bit, MKV), AetherWall decodifica un fotograma real en segundo plano con `libmpv-2.dll` y lo guarda en caché PNG (`cache\thumbnails\`).
- **Actualizador automático completo (instalado y portable)**: comprobación automática al iniciar y cada 45 minutos contra GitHub Releases público (`Alesimm/AetherWall`), banner superior claro «Actualización disponible» con botón **Actualizar ahora** y barra de progreso; en modo instalado aplica actualizaciones delta con Velopack y en modo portable descarga y lanza el instalador.
- **Nuevo icono artesanal (`AetherWall.ico` multiresolución `16`–`256` px + `AetherWallMark.png`)**: diseño de grabado en linóleo (marco marfil, luna creciente, viento y sello *hanko* terracota).

### Changed
- **Rediseño visual de estudio oscuro**: eliminados los degradados violeta/cian y los textos de relleno; nueva paleta mate carbón (`#0E1012` / `#131518`), tinta marfil (`#EAE6DC`) y acento terracota (`#C24D3A`).
- **Navegación y configuración reordenadas**: barra lateral fija (`Biblioteca`, `Colecciones`, `Configuración`, estado compacto del motor) y página dedicada de Configuración organizada en tarjetas (en lugar del *flyout* desplegable).

## [0.1.0-alpha] - 2026-12-15
Hito M5 (Distribución y actualizaciones — **MVP completo**): instalador por usuario sin administrador con Velopack, actualizaciones automáticas desde la interfaz y desinstalación limpia.

### Added
- **Instalador y actualizaciones con Velopack (`1.2.161`)**: integración de `VelopackApp` en `Program.cs` con *hooks* de ciclo de vida (detención limpia del motor por IPC antes de actualizar o desinstalar, actualización automática de la ruta de inicio con Windows y limpieza de `HKCU\...\Run` al desinstalar). ADR-0007.
- **Actualizador integrado en la UI (`UpdateConfig`, `UpdateService`)**: comprobación automática al abrir la app (cuando está instalada), sección *Actualizaciones* en el menú de Configuración con botón manual, barra de progreso de descarga y aviso interactivo «Actualizar y reiniciar». En modo portable informa limpiamente sin fallar.
- **Script de empaquetado `eng/pack.ps1` y herramienta local `vpk`**: genera `AetherWall-win-Setup.exe`, paquete `.nupkg`, `RELEASES`, `releases.win.json` y `.sha256` mediante `.config/dotnet-tools.json` sin instalaciones globales.
- **Pruebas unitarias de `UpdateConfig`**: resolución de origen (GitHub, URL HTTP/HTTPS, carpeta local, token por variable de entorno) y formato de versión (`114 pruebas` en verde).

## [0.0.6] - 2026-12-12
Hito M4 (Fondos web interactivos): soporte para fondos web (`.awp` y `.html`) en proceso WebView2 aislado, validación de seguridad y aprobación explícita de permisos.

### Added
- **Proceso aislado `--webhost` (`WebHostRunner`, WebView2 Composition)**: cada fondo web corre en un proceso hijo independiente con su propia carpeta de datos (`cache\webview2\<id>`), origen virtual HTTPS (`https://<id>.wallpaper.aetherwall.local`), navegación externa cancelada, popups/descargas/permisos de dispositivo denegados, red bloqueada (`403`) salvo hosts HTTPS aprobados y *watchdog* del proceso padre.
- **Formato de paquete `.awp` y validador seguro (`AwpPackage`, `WebManifest`, `WebSecurityPolicy`)**: extracción atómica con límites contra *zip bombs* (tamaño, nº de archivos y ratio de compresión), rechazo de *path traversal*, rutas absolutas, flujos alternativos (ADS) y enlaces simbólicos; también soporta archivos `.html`/`.htm` sueltos con permisos vacíos.
- **Aprobación explícita de permisos en la interfaz**: al aplicar un fondo web por primera vez se muestra un diálogo con los permisos solicitados; la aprobación se persiste en `state.json`. Añadido filtro *Web* y etiqueta `WEB` en la galería.
- **Suspensión real de Chromium**: en pausa suspende WebView2 (`TrySuspendAsync`); en suspensión profunda termina el proceso hijo `--webhost` liberando el 100 % de su RAM y lo relanza al volver al escritorio.
- **Suite automatizada de paquetes maliciosos y política web**: 17 nuevas pruebas en `Core.Tests` (total: **107 pruebas** en verde).

## [0.0.5] - 2026-12-11
Reproducción automática de HEVC (H.265) y códecs no nativos con LibMPV, y suspensión profunda sin pantalla en negro.

### Added
- **Respaldo automático con LibMPV (`Endpne.LibMPV.Windows`, LGPL-2.1)**: cuando Windows Media Foundation no puede reproducir un vídeo (por ejemplo **HEVC / H.265** sin la extensión de pago de Microsoft Store, perfiles 10-bit o contenedores MKV/AVI complejos), `VideoRenderer` cambia automáticamente a `MpvVideoPlayer` con decodificación por hardware (`hwdec=auto-copy`) sobre `Windows.UI.Composition`.
- ADR-0014 y pruebas automáticas de carga e inicialización del contexto de renderizado de `libmpv-2.dll`.

### Fixed
- **Suspensión profunda agresiva y pantalla en negro al estar mucho en pantalla completa**:
  - Se amplían los umbrales de suspensión profunda (`Eco`: 10 s → **60 s**, `Equilibrado`: 30 s → **5 min**, `Alto rendimiento`: **desactivada**).
  - Al suspender en profundidad, `VideoRenderer` (vía captura en la posición guardada o manteniendo el último fotograma de `LibMPV`) e `ImageRenderer` conservan visible el **fotograma pausado congelado** hasta que el reproductor reanuda por completo, evitando que el fondo parezca desaparecer o quedar en negro.

## [0.0.4] - 2026-12-11
Corrección de fallos con fondos animados/vídeos de alta resolución, detección exacta de códecs y mejoras al importar carpetas.

### Fixed
- **GIF y WebP animados mayores que el monitor**: los fotogramas se reducen automáticamente al tamaño objetivo del monitor con promedio de área (`BgraResampler`) antes de subirlos a la GPU (en 4K → 1080p pasan de 33,2 MB a 7,9 MB por fotograma, cabiendo ~4× más fotogramas en la caché de GPU sin caer a decodificación lenta en CPU ni superar límites de textura D3D11).
- **Errores silenciosos en imágenes/animaciones**: si `ImageRenderer.Present()` falla al crear o actualizar una superficie GPU, ahora informa del problema a la UI (`EngineNotice`) en lugar de quedar en negro solo en el log.
- **Diagnóstico exacto del códec en vídeos sin imagen**: `VideoCodecProbe` inspecciona las cabeceras MP4/MOV (`stsd`) y MKV/WebM (EBML) sin dependencias externas; cuando un vídeo falla o abre en `0×0`, la app indica el códec real (p. ej. `HEVC (H.265)` o `AV1`) y limpia `NoPictureTimer` al recibir el tamaño válido.
- **Arrastrar carpetas con subcarpetas**: al soltar una carpeta sobre la ventana ahora se recorren también sus subdirectorios.
- **Más formatos de vídeo reconocidos**: añadidas las extensiones `.mpeg`, `.mpg`, `.ts`, `.m2ts`, `.ogv` y `.3gp`.

## [0.0.3] - 2026-12-11
Tercer prototipo: cierre de mejoras del prototipo + arquitectura interna de Paso 3 (SQLite, colecciones, IPC, perfiles, suspensión profunda y WebP animado).

### Added
- **Biblioteca en SQLite (`data\library.db`, modo WAL)** con **colecciones** (crear, eliminar, filtrar y asignar fondos desde el menú contextual) y migración automática desde `library.json`.
- **Perfiles de rendimiento** (`Eco`, `Equilibrado`, `Alto rendimiento`) con tiempos configurables de suspensión profunda (10 s / 30 s / 120 s), EcoQoS (`ProcessPowerThrottling`) y presupuesto de caché de animaciones.
- **Suspensión profunda en pausas largas**: tras el tiempo del perfil, `VideoRenderer` guarda la posición y libera `MediaPlayer` y su superficie GPU; `ImageRenderer` libera el caché de fotogramas de animaciones. Al destapar el escritorio se reanudan automáticamente.
- **IPC por *named pipe* por usuario** (`PipeOptions.CurrentUserOnly`, JSON con longitud prefijada): recarga instantánea desde la UI y estado en tiempo real (monitores activos, suspensión profunda, RAM del motor y problemas).
- **WebP animado**: demultiplexor RIFF `VP8X`/`ANIM`/`ANMF` en C# puro que delega cada fotograma al códec WIC nativo de Windows, con composición alfa y *disposal*.
- **Ajustes por pantalla**: modo de ajuste (`FitMode`) y pausa (`PauseMode`) configurables de forma global o individual por monitor (`AppState` esquema 3 con migración automática desde v1 y v2).
- **Refresco automático de monitores** en la interfaz cuando se conectan, desconectan o cambian de resolución con la ventana abierta.
- Prioridad de proceso `BELOW_NORMAL`, EcoQoS y recorte de *working set* (`ProcessTuning`).
- 8 nuevas pruebas automáticas (total: **77 pruebas** en `Core.Tests` y `Engine.Tests`) y ADR-0013.

### Known issues
- Falta medir en escritorio interactivo la reducción real de RAM/VRAM en vídeo 4K durante suspensión profunda (en sesión sin `Progman` el motor inactivo marca ~10–12 MB privados / ~49 MB WS).
- La compilación del motor como binario **NativeAOT** independiente sigue pendiente de instalar Visual Studio Build Tools C++ (nivel B).
- Siguen pendientes las pruebas manuales de juegos reales, reinicio real con Windows, icono de bandeja, sonido, DPI ≠ 100 % y Windows 11 23H2.

## [0.0.2] - 2026-12-09
Segundo prototipo: calidad de imagen, pausa que funciona con ventanas normales y configuración.

### Added
- **GIF animados**: se reproducen a su velocidad. Tras la primera vuelta los fotogramas quedan en la GPU y no se decodifica más.
- **Iniciar con Windows** (opcional, desactivado por defecto): arranca el motor al iniciar sesión, sin abrir la ventana.
- **Modos de pausa**: cuando las ventanas tapan el escritorio (por defecto), solo a pantalla completa, o nunca.
- **Ajuste del fondo**: rellenar, ajustar, estirar o centrar, para imágenes, GIF y vídeos.
- **Favoritos, filtros** (todos, favoritos, imágenes, vídeos) **y búsqueda** por nombre en la biblioteca.
- **Avisos en la app** cuando un fondo no se puede mostrar: códec ausente (HEVC), archivo dañado o archivo que ya no está.
- Identificador estable de monitor: el fondo sigue a la pantalla física aunque Windows renumere las salidas.
- Pruebas del motor (20) y CI en GitHub Actions con las acciones fijadas por SHA. Total: 69 pruebas.
- ADR 0010 (escalado y GIF), 0011 (pausa por cobertura) y 0012 (inicio con Windows).

### Changed
- **Vídeo**: se compone a su resolución real y lo escala Windows, no Media Foundation. Un vídeo 4K en una pantalla 1080p gana nitidez (medido en `docs/BENCHMARKS.md`) y usa unos 150 MB más de memoria de vídeo.
- Las imágenes que hay que ampliar usan un filtro bicúbico.
- `state.json` pasa al esquema 2. Los ajustes de 0.0.1 se migran solos.
- Las instancias de desarrollo (`AETHERWALL_HOME`) ya no chocan con la instalación real.

### Fixed
- **El vídeo no se pausaba con una ventana maximizada**, solo con una que ocupara la pantalla entera incluida la barra de tareas. Tampoco con varias ventanas que juntas tapaban el escritorio.
- Una pausa pedida mientras el vídeo todavía se abría se perdía y el vídeo seguía reproduciéndose oculto.
- Las superposiciones invisibles a pantalla completa (la de la gráfica, por ejemplo) ya no cuentan como ventanas que tapan.
- Vídeos que informan su tamaño después de abrirse se quedaban con la forma equivocada.
- El motor se cerraba si Explorer aún no estaba listo; ahora reintenta durante 2 minutos.

### Known issues
- Los WebP animados muestran solo el primer fotograma.
- El consumo de RAM del motor sigue por encima del presupuesto.
- Sin probar: inicio con Windows en un reinicio real, reinicio de Explorer, escalado DPI distinto de 100 %, Windows 11 23H2 o anterior, juegos reales, sonido de los vídeos.

## [0.0.1] - 2026-12-09
Primer prototipo ejecutable.

### Added
- Fondos de **imagen** y de **vídeo** detrás de los iconos del escritorio, en Windows 11 24H2 o posterior (escritorio "raised").
- Un fondo por monitor o el mismo en todos; cambio en caliente sin reiniciar nada.
- Vídeo decodificado por GPU (Media Foundation) y compuesto por Windows, sin bucle de render propio.
- Pausa automática del vídeo cuando una ventana cubre el monitor por completo, al bloquear la sesión, al apagarse la pantalla y al suspender el equipo.
- Interfaz WinUI 3 oscura: galería con miniaturas, arrastrar y soltar, selector de pantalla, opciones de sonido y pausa.
- El motor sigue activo al cerrar la ventana, con icono en la bandeja (abrir, pausar, salir), y se cierra solo si no hay nada que mostrar.
- Ejecutable portable único (`eng/publish.ps1`).
- 23 pruebas unitarias de la lógica (formatos, encuadre, política de pausa, persistencia, biblioteca).
- Documentación inicial, ADR 0001–0009, licencia MIT.

### Known issues
- Los GIF/WebP animados muestran solo el primer fotograma.
- No hay inicio automático con Windows ni instalador.
- El consumo de RAM del motor supera el presupuesto (ver `docs/BENCHMARKS.md`).
- Sin probar: reinicio de Explorer, cambio de monitores en caliente, escalado DPI distinto de 100 %, Windows 11 23H2 o anterior, juegos reales.
