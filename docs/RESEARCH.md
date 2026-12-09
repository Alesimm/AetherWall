# Informe de investigación

Fecha: 2026-12-09. Este documento recoge **lo investigado y sus conclusiones**. Las decisiones vinculantes están en `docs/DECISIONS/`. Si algo ya está aquí y sigue siendo válido, no lo repitas: actualízalo.

---

## 1. Integración del fondo en el escritorio de Windows

### Mecanismo clásico (Windows 7 – 11 23H2)
1. `FindWindow("Progman")`.
2. `SendMessageTimeout(progman, 0x052C, ...)`: mensaje no documentado que hace que Explorer cree una ventana `WorkerW` **detrás** de los iconos (`SHELLDLL_DefView`).
3. Enumerar las ventanas de nivel superior, localizar la `WorkerW` hermana de la que contiene `SHELLDLL_DefView` y hacer `SetParent(nuestraVentana, workerW)`.

Lo usan Wallpaper Engine, Lively y la mayoría de alternativas. **No es una API documentada**: es el principal riesgo técnico del producto.

### Cambio en Windows 11 24H2 / 25H2 / 26H2 ("raised desktop")
- La `WorkerW` ya **no es hermana** de nivel superior: se crea como **hija de `Progman`**. El método antiguo de búsqueda falla.
- Microsoft bloqueó temporalmente la actualización a 24H2 en equipos con apps de fondos hasta que estas se actualizaron (abril de 2025). Fuentes: The Register, heise, Betanews.
- Patrón actual que usan los proyectos corregidos (Lively #2074 y otros):
  - Enviar `0x052C` con `wParam = 0xD`, `lParam = 1` (en 24H2+ los ceros ya no generan la capa de forma fiable).
  - Insertar nuestra ventana como **hija de `Progman`**, justo **debajo de `SHELLDLL_DefView`** en el orden Z. Hay que marcarla como `WS_EX_LAYERED` con alfa 255 **antes** de `SetParent`.
  - Detectar la disposición a partir del estilo `WS_EX_NOREDIRECTIONBITMAP` en `Progman` y mantener una ruta alternativa para builds antiguas.
  - Explorer lleva un recuento de referencias del "split": no envíes el mensaje repetidamente.
- **Conclusión:** implementar un `DesktopHostLocator` con **estrategias versionadas** (Legacy / Raised) y detección por estructura de ventanas, no por número de build. Habrá **pruebas de integración manuales** en cada versión de Windows y se vigilará la reaparición de Explorer (`TaskbarCreated`) para reconectar.

### Verificado en este equipo (Windows 11 26H2, build 26300) el 2026-12-09
- Antes de enviar `0x052C`: `Progman` tiene `WS_EX_NOREDIRECTIONBITMAP` y un único hijo, `SHELLDLL_DefView` (con `WS_EX_LAYERED`). Tras enviarlo con `wParam = 0xD`, `lParam = 1` aparece un `WorkerW` hijo de `Progman`, sin `WS_EX_LAYERED`.
- Nuestra ventana (`WS_EX_LAYERED`, alfa 255 fijado antes de `SetParent`), hija de `Progman` e insertada justo debajo de `SHELLDLL_DefView`, queda **detrás de los iconos y delante del fondo de Windows**, en los dos monitores (incluido el de coordenadas negativas).
- **Solo se muestra contenido de composición.** En esa ventana, el contenido de `Windows.UI.Composition` (un `DesktopWindowTarget`) se ve perfectamente. En cambio, lo pintado con GDI en `WM_PAINT` (`SetDIBitsToDevice`, `GdiAlphaBlend`) y lo entregado con `UpdateLayeredWindow` **no se ve**, aunque las llamadas devuelven éxito. Consecuencia: todos los renderizadores deben salir por composición (o por un swap chain de composición).
- Al terminar el proceso, las ventanas desaparecen y vuelve el fondo normal de Windows. El `WorkerW` hijo permanece hasta que Explorer se reinicia; no tiene efecto visible.
- Sin probar todavía: reinicio de Explorer, cambio de monitores en caliente, escalado DPI distinto de 100 % y la ruta "legacy" (23H2 o anterior).

### Alternativa oficial emergente
Windows 11 está probando fondos de vídeo nativos (`.mp4`/`.mkv` en el selector de fondo, función experimental que se activa con ViveTool en 24H2/25H2). No tiene API pública para terceros. **Riesgo/oportunidad:** si Microsoft publica una API, la adoptaremos como estrategia adicional del localizador.

Fuentes: github.com/lively-community/lively/issues/2074 · github.com/77worldd/Intonaco/pull/5 · github.com/youllook/VibingWrapper/pull/7 · github.com/rexxpaper/rexpaper/pull/2 · theregister.com/2025/04/14/windows_11_24h2_hold/ · pureinfotech.com/enable-new-video-wallpaper-windows-11/

---

## 2. Lenguaje y framework

| Opción | Pros | Contras | Veredicto |
|---|---|---|---|
| **C# / .NET 10 + WinUI 3** | UI Fluent/Mica nativa de Windows 11; productividad alta; NativeAOT para procesos ligeros; ecosistema maduro (CsWin32, Vortice); LTS hasta nov. 2028 | Proceso WinUI pesado (≈100–150 MB) | ✅ **Elegido**, con la UI **separada** del motor para que el peso de WinUI no cuente cuando la UI está cerrada |
| C++ / WinUI 3 (C++/WinRT) | Máximo control y huella mínima | Productividad baja, C++/WinRT en mantenimiento, seguridad de memoria | ❌ coste/beneficio malo para la UI |
| Rust (windows-rs) | Seguridad de memoria, binarios pequeños | Sin UI de primera clase para Windows 11 (WinUI desde Rust es inmaduro); mezclar lenguajes duplica toolchains | ❌ para el producto; posible en módulos aislados en el futuro |
| WPF (.NET 10, tema Fluent) | Maduro, algo más ligero | Aspecto Windows 11 incompleto (Mica y controles parcial); tecnología en modo mantenimiento | ❌ |
| Electron / Tauri | Desarrollo web rápido | Electron: >150 MB por proceso. Tauri: WebView2 para toda la UI y Rust | ❌ contrario a la prioridad de rendimiento |
| Avalonia / Uno | Multiplataforma | No necesitamos multiplataforma; menos integración con Windows 11 | ❌ |

Windows App SDK: **2.0 GA el 29 de abril de 2026** (versionado semántico); la última línea estable investigada es 2.3.x/2.4. Incluye `ApplicationData` para apps sin empaquetar y una API de *Video Super Resolution* (posible mejora futura de escalado de vídeo).

---

## 3. Motor gráfico

- **Direct3D 11 + DXGI** mediante **Vortice.Windows** (MIT, bindings .NET compatibles con AOT).
  - D3D11 basta para composición 2D, texturas de vídeo, shaders de píxel y escenas sencillas. Es la API con mejor compatibilidad de drivers e interoperabilidad directa con Media Foundation (`IMFDXGIDeviceManager`) y WebView2.
  - D3D12/Vulkan no aportan ventajas a un fondo de pantalla y multiplican la complejidad. Se reevaluará solo si llegan escenas 3D pesadas.
- Swap chain **flip-model** (`FLIP_DISCARD`) con **objeto de espera** (`FrameLatencyWaitableObject`) para no adelantarnos a la GPU y dormir el hilo sin consumir CPU.
- Contenido estático: **presentar una vez y no volver a renderizar** (0 FPS reales). Solo se vuelve a presentar al cambiar el tamaño, el DPI o el contenido.
- **Spike obligatorio:** comprobar la compatibilidad entre una ventana hija `WS_EX_LAYERED` (requisito de 24H2) y un swap chain flip-model. Si hay conflicto, usar `CreateSwapChainForComposition` con DirectComposition sobre una ventana `WS_EX_NOREDIRECTIONBITMAP`.

## 4. Motor multimedia

| Opción | Formatos | Decodificación por hardware | Licencia/peso | Veredicto |
|---|---|---|---|---|
| **Media Foundation `IMFMediaEngine`** | MP4, MOV (H.264), MKV/WebM (con la extensión Web Media), VP9/AV1 (extensiones), HEVC (extensión de pago) | ✅ DXVA/D3D11 nativo y salida directa a textura | Parte del SO, 0 MB extra | ✅ **Motor principal** |
| libmpv / FFmpeg | Prácticamente todo (AVI con códecs antiguos, ProRes, etc.) | ✅ (d3d11va) | LGPL (construcción sin GPL) y ≈30–80 MB de DLLs | ⏳ **Módulo opcional** posterior para formatos no cubiertos |
| LibVLC | Todo | ✅ | LGPL, pesado | ❌ |
| `Windows.Media.Playback.MediaPlayer` | = MF | ✅ | WinRT, menos control de la textura | ❌ |

Imágenes: **WIC** (Windows Imaging Component) para JPG, PNG, BMP, GIF y TIFF, y para WebP, AVIF y HEIF mediante las extensiones del sistema (WebP/HEIF/AV1 están instaladas en el equipo de desarrollo). Para GIF animado y WebP animado se decodifican los fotogramas con WIC y se respeta el retardo de cada uno. Si falta el códec de un formato, se detecta y se avisa al usuario.

## 5. Fondos web, shaders y 3D

- **WebView2** (Evergreen, ya presente en Windows 11): HTML, CSS, JS, WebGL/WebGPU. Se aloja en un **proceso hijo dedicado** (`AetherWall.WebHost`), así el motor puede terminarlo para liberar toda la memoria al pausar y un fondo malicioso o defectuoso no derriba el motor.
  - Contenido local servido con `SetVirtualHostNameToFolderMapping` (origen virtual `https://wallpaper.aetherwall.local`), sin `file://`.
  - Navegación bloqueada (`NavigationStarting` → cancelar todo lo externo), `NewWindowRequested` → denegar, red **desactivada por defecto** (`WebResourceRequested` filtrado) salvo permiso declarado en el manifiesto y aceptado por el usuario.
  - Sin `AddHostObjectToScript`: la comunicación con el motor se hace solo por `postMessage` con un esquema validado.
- **Shaders:** primero mediante WebGL dentro de WebView2 (coste cero de implementación). Después, un **renderizador nativo HLSL** (D3D11 pixel shader, uniforms `time`, `resolution`, `mouse`) que consume mucho menos que un navegador.
- **3D:** fase tardía. Al principio, escenas Three.js/Babylon en WebView2. Un motor 3D nativo solo si hay demanda real.

## 6. Pausa inteligente: mecanismos de Windows (sin hooks ni inyección)

| Situación | Mecanismo |
|---|---|
| Juego/app a pantalla completa | `SHQueryUserNotificationState` (`QUNS_RUNNING_D3D_FULL_SCREEN`, `QUNS_BUSY`, `QUNS_PRESENTATION_MODE`) + geometría de la ventana en primer plano frente a los límites de su monitor (`MonitorFromWindow`, `GetWindowRect`, DWM `DWMWA_EXTENDED_FRAME_BOUNDS`), evaluado **por monitor** |
| Cambio de ventana en primer plano | `SetWinEventHook(EVENT_SYSTEM_FOREGROUND, WINEVENT_OUTOFCONTEXT)`: notificación **fuera de proceso**, sin inyectar nada en otros procesos |
| Ventana maximizada que tapa el fondo | Misma evaluación geométrica (opcional según el perfil) |
| Escritorio bloqueado / cambio de sesión | `WTSRegisterSessionNotification` (`WTS_SESSION_LOCK/UNLOCK`, `WTS_CONSOLE_DISCONNECT`, `REMOTE_CONNECT`) |
| Monitor apagado | `RegisterPowerSettingNotification(GUID_CONSOLE_DISPLAY_STATE / GUID_SESSION_DISPLAY_STATUS)` |
| Suspensión / reanudación | `WM_POWERBROADCAST` (`PBT_APMSUSPEND`, `PBT_APMRESUMEAUTOMATIC`) |
| Batería / ahorro de energía | `GUID_ACDC_POWER_SOURCE`, `GUID_POWER_SAVING_STATUS` (*Energy Saver*) |
| Monitor conectado/desconectado | `WM_DISPLAYCHANGE` + `QueryDisplayConfig` para identificadores estables |
| Explorer reiniciado | `RegisterWindowMessage("TaskbarCreated")` → volver a localizar el host del escritorio |

Niveles de suspensión: **Pausa** (sin presentar fotogramas y con el decodificador en pausa, reanudación instantánea) → **Suspensión profunda** tras N segundos (se liberan decodificador, texturas y swap chain, y se termina el proceso WebHost; solo se guarda la posición de reproducción).

## 7. Proveedores de contenido (búsqueda y descarga)

Hallazgo crítico: **dos de los proveedores más obvios prohíben explícitamente las apps de fondos de pantalla.**

| Proveedor | ¿Permitido para AetherWall? | Notas |
|---|---|---|
| **Unsplash API** | ❌ **No.** Sus guías prohíben "replicar la experiencia principal de Unsplash (clientes no oficiales, **aplicaciones de fondos de pantalla**, etc.)" | help.unsplash.com/api-guidelines/guideline-replicating-unsplash |
| **Pexels API** | ❌ **No.** Sus términos de API excluyen expresamente las "**Wallpaper apps**" | pexels.com/api/documentation, help.pexels.com |
| **Pixabay API** | ✅ con condiciones: caché de 24 h de las respuestas, **prohibido el hotlinking permanente** (hay que descargar), atribución visible, ≈100 peticiones/60 s, nada de descargas masivas | pixabay.com/api/docs. Revisar sus términos con el usuario antes de integrarlo |
| **Openverse** (WordPress, contenido CC) | ✅ API abierta, anónima o registrada, límites por niveles, prohibido el scraping. **La licencia es por obra** (CC0/BY/BY-SA/NC…) y hay que conservarla y mostrarla | api.openverse.org |
| **Wikimedia Commons** (API MediaWiki) | ✅ licencias libres por archivo, user-agent identificable (genérico, sin datos personales) | — |
| **NASA Image and Video Library / APOD** | ✅ mayoritariamente dominio público (con excepciones marcadas) | api.nasa.gov |
| **Wallhaven** | ⚠️ tiene API v1 (búsqueda por categorías y pureza sfw/sketchy/nsfw), pero **no hemos podido verificar los términos oficiales** y el contenido subido incluye material con copyright de terceros (capturas de juegos o anime) | Solo como **conector opcional que el usuario active con su propia clave**, con filtro SFW forzado por defecto. Requiere revisión legal |
| Steam Workshop / contenido de Wallpaper Engine | ❌ | Términos de Valve/Wallpaper Engine; fuera de alcance |
| Shadertoy | ⚠️ licencia por defecto CC BY-NC-SA | Solo importación manual por parte del usuario, con atribución |

**Conclusión:** el buscador se diseña como **conectores independientes** (`IContentProvider`) que declaran licencia, límites y requisitos de atribución. El catálogo inicial se basa en fuentes con licencia libre y verificable (Openverse, Wikimedia, NASA y, tras revisar los términos, Pixabay). A medio plazo conviene un **catálogo propio de AetherWall** (repositorio de contenido curado y firmado), que además resuelve el problema de las claves de API.

**Claves de API en un proyecto open source:** no se pueden incrustar secretos en el binario. Opciones: (a) el usuario introduce su propia clave, guardada con DPAPI (`ProtectedData`, ámbito usuario); (b) un proxy propio (coste e infraestructura; decisión del usuario). Recomendación: (a) en el MVP y sin proveedores que requieran clave por defecto.

## 8. Distribución

| Opción | Admin | Actualizaciones | Notas |
|---|---|---|---|
| **Velopack** (sucesor de Squirrel; NuGet 1.2.161 de sept. 2026) | No (instalación por usuario en `%LOCALAPPDATA%`) | Delta, desde GitHub Releases, firmadas | ✅ Recomendado |
| MSIX | No | App Installer/Store | La instalación lateral exige un certificado de confianza; para la Store, más adelante |
| Inno Setup / WiX | Configurable | Manual | Sin sistema de actualización integrado |

WinUI 3 sin empaquetar requiere el Windows App Runtime: se publica **self-contained** (`WindowsAppSDKSelfContained=true`) para no instalar componentes globales.

## 9. Licencias candidatas del proyecto

| Licencia | Efecto | Encaje |
|---|---|---|
| MIT | Permisiva, sin patentes | Máxima adopción; permite clones cerrados |
| Apache-2.0 | Permisiva + concesión de patentes | Muy usada; permite clones cerrados |
| **MPL-2.0** | Copyleft **por archivo**: las modificaciones de nuestros archivos deben seguir abiertas, los plugins y las obras combinadas pueden tener otra licencia, incluye concesión de patentes y es compatible con GPL | **Recomendada**: protege el núcleo sin asfixiar el ecosistema de plugins |
| GPL-3.0 | Copyleft fuerte (Lively usa GPL-3.0) | Protege mucho pero complica plugins de terceros y el uso comercial |

Dependencias previstas y sus licencias: Vortice.Windows (MIT), CsWin32 (MIT), Microsoft.Data.Sqlite (MIT), Velopack (MIT), WebView2 SDK (BSD-style/MS), Windows App SDK (MIT + términos de redistribución). Todas compatibles con MIT y con MPL-2.0. **Decisión final: MIT (ADR-0008).**
