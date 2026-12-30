<div align="center">

<img src="src/AetherWall.App/Assets/AetherWallMark.png" alt="Logo de AetherWall" width="96" height="96" />

# AetherWall

**Fondos de pantalla animados para Windows 11: ligeros, seguros y 100 % gratis.**

Imágenes · GIF y WebP animados · Vídeos · Shaders · Fondos web aislados · Varios monitores

<p>
  <a href="https://github.com/Alesimm/AetherWall/releases/latest"><strong>Descargar última versión</strong></a>
  ·
  <a href="SECURITY.md">Seguridad</a>
  ·
  <a href="LICENSE">Licencia MIT</a>
</p>

</div>

---

## Qué es AetherWall

AetherWall muestra imágenes, GIF, WebP animados, vídeos o escenas web **detrás de los iconos del escritorio** en Windows 11, en uno o varios monitores.

- **Simple:** eliges un fondo (o arrastras tus archivos) y se aplica al instante.
- **No molesta:** se pausa automáticamente cuando juegas, usas apps a pantalla completa, bloqueas el PC o se apaga la pantalla.
- **Seguro con tus juegos:** es una app normal de Windows por usuario. No pide permisos de administrador, no inyecta código, no usa hooks ni drivers y no interfiere con anticheats.
- **Siempre gratis:** sin suscripciones, cuentas ni servicios de pago.

---

## Instalación y actualizaciones

1. Abre la sección [**Releases**](https://github.com/Alesimm/AetherWall/releases/latest) (fijada en el panel derecho del repositorio).
2. Descarga **`AetherWall-win-Setup.exe`**.
3. Ábrelo: se instala solo para tu usuario (sin administrador) y se actualiza solo desde GitHub Releases mediante Velopack.

**Requisitos:** Windows 11 (x64).

---

## Guía rápida de uso

- **Añadir fondos:** pulsa el botón para añadir archivos o arrastra imágenes, GIF, WebP, vídeos o shaders (`.hlsl`) o paquetes web (`.awp` / `.html`) directamente a la ventana.
- **Vista previa:** deja el ratón sobre cualquier tarjeta medio segundo (`550 ms`) para ver un panel ampliado con reproducción real en bucle.
- **Varios monitores:** puedes aplicar el mismo fondo en todas las pantallas o elegir uno y un modo de ajuste distinto (*Rellenar*, *Ajustar*, *Estirar* o *Centrar*) para cada monitor.
- **Descubrir:** busca por categoría o por nombre entre los fondos incluidos, el Workshop, Wallhaven y Pixabay (con tu clave gratuita). También puedes llevar tu búsqueda a MotionBGs, MoeWalls, DesktopHut, Pixabay, Coverr o Mixkit en el navegador.
- **Pausa y bandeja:** cerrar la ventana no quita tus fondos; el motor queda en la bandeja del sistema con acceso rápido para abrir la app, pausar, pasar al siguiente fondo, silenciar o salir.
- **Rotación automática:** en *Configuración* puedes cambiar de fondo cada cierto tiempo (toda la biblioteca, favoritos o una colección), en orden o al azar. El fondo nuevo aparece con un fundido suave cuando ya está listo, sin pasar por negro; puedes elegir la duración.
- **Perfiles de energía:** elige entre *Eco*, *Equilibrado* y *Alto rendimiento* según cuánto quieras priorizar el ahorro.
- **Fondos web:** antes de ejecutar cualquier `.html` o `.awp` por primera vez, la app te pide confirmación explícita.

---

## Qué incluye (`v1.3.0`)

| Área | Estado | Detalle |
|---|---|---|
| Imágenes | ✅ | JPG, PNG, WebP, AVIF, BMP, TIFF |
| Animaciones | ✅ | GIF y WebP animados con caché en GPU |
| Vídeos | ✅ | MP4, WebM, MKV, MOV, AVI (Media Foundation y `libmpv` directo en GPU D3D11) |
| Vista previa | ✅ | Panel flotante ampliado con reproducción en bucle tras `550 ms` |
| Fondos web | ✅ | `.awp` y `.html` aislados en WebView2 aparte |
| Varios monitores | ✅ | Fondo, pausa y ajuste independientes por pantalla |
| Pausa inteligente | ✅ | Ventanas cubiertas, pantalla completa, bloqueo, suspensión y pantalla apagada |
| Biblioteca | ✅ | SQLite local con favoritos, filtros, búsqueda y colecciones |
| Descubrir | ✅ | Resultados por secciones (animados, interactivos e imágenes) y búsqueda en páginas externas desde el navegador |
| Audio | ✅ | Control de silencio y volumen (`0–100 %`, por defecto `35 %`) para vídeos en Media Foundation y `libmpv` |
| Motor nativo | ✅ | `AetherWallEngine.exe` separado (NativeAOT, ~6 MB) + animación de bienvenida |
| Barra de tareas | ✅ | Enlace seguro en *Configuración* a **TranslucentTB** oficial (Microsoft Store), sin inyección ni hooks |
| Shaders HLSL | ✅ | Shaders `.hlsl` nativos en Direct3D 11 con interacción del ratón (*Aurora Waves*, *Obsidian Flow*, *Coral Ripples*, *Starfield*, *Neon Grid*, *Night Drive*, *Sakura Breeze*, *Neon Rain*, *Sunset Ocean*, *Nebula Drift* y *Pixel Hills* incluidos) |
| Descargas | ✅ | Detección discreta de fondos nuevos en *Descargas* para importarlos con un clic |
| Plugins | 🔜 | Extensiones declarativas de contenido (paquetes `.awp` y shaders `.hlsl`, sin DLLs arbitrarias) |

---

## Rendimiento aproximado

AetherWall separa la ventana de configuración del motor de escritorio (**`AetherWallEngine.exe`** compilado con NativeAOT), así que cuando cierras la app solo queda un proceso liviano en segundo plano.

Valores orientativos medidos en Windows 11 a 1080p:

| Uso | CPU | RAM (WS / privada) | GPU 3D |
|---|---:|---:|---:|
| Imagen fija 4K | ~0 % | ~1 / 68 MB | 0 % |
| Shader HLSL 1080p activo (Direct3D 11) | ~0 % | ~5 / 60 MB | < 1 % |
| Vídeo 1080p en pausa | ~0 % | ~7 / 123 MB | 0 % |
| Vídeo 1080p activo (Media Foundation) | < 1 % | ~41 / 157 MB | < 1 % |
| Vídeo 4K activo (Media Foundation) | < 1 % | ~75 / 323 MB | < 1 % |
| Vídeo HEVC 4K activo (`libmpv` GPU D3D11) | ~1 % | ~115 / 360 MB | ~1 % |

*(Los valores exactos varían según la resolución, el códec, el número de monitores y la tarjeta gráfica.)*

---

## Seguridad y compatibilidad con juegos

- **Sin privilegios elevados:** todo se guarda en tu perfil (`%LOCALAPPDATA%` y `HKCU`).
- **Sin técnicas intrusivas:** cero inyección de DLL, cero hooks globales en otros procesos, cero drivers y cero overlays sobre juegos.
- **Fondos web aislados:** cada fondo web corre en un proceso WebView2 separado con permisos restringidos, requiere aprobación manual y se cierra al entrar en suspensión profunda para liberar toda su memoria.
- **Reportar vulnerabilidades:** consulta [SECURITY.md](SECURITY.md).

---

## Compilar desde el código

Requiere el SDK de **.NET 10** en Windows 11:

```powershell
dotnet build AetherWall.slnx -c Release -warnaserror
dotnet test --solution AetherWall.slnx -c Release --no-build
```

Estructura principal: `src/AetherWall.Core` (lógica y biblioteca), `src/AetherWall.Engine` (motor de render y pausa), `src/AetherWall.Engine.Host` (binario NativeAOT) y `src/AetherWall.App` (interfaz WinUI 3 y host WebView2).

---

## Licencia y créditos

- **AetherWall:** código abierto bajo licencia [MIT](LICENSE).
- **Dependencias de terceros:** `libmpv` (LGPL-2.1, enlazado dinámicamente como `libmpv-2.dll`), `Velopack` (MIT), `Vortice.Windows` (MIT) y `Microsoft.Data.Sqlite` (MIT).
