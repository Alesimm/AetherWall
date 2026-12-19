<div align="center">

<img src="src/AetherWall.App/Assets/AetherWallMark.png" alt="Logo de AetherWall" width="96" height="96" />

# AetherWall

**Fondos de pantalla animados para Windows 11: ligeros, seguros y 100 % gratis.**

Imágenes · GIF y WebP animados · Vídeos (GPU / HEVC / WebM / MKV) · Fondos web aislados · Varios monitores

<p>
  <a href="https://github.com/Alesimm/AetherWall/releases/latest"><strong>Descargar última versión (v0.7.0-alpha)</strong></a>
  ·
  <a href="docs/USER_GUIDE.md">Guía de uso</a>
  ·
  <a href="docs/BENCHMARKS.md">Rendimiento medido</a>
  ·
  <a href="SECURITY.md">Seguridad</a>
</p>

</div>

---

## Qué es AetherWall

AetherWall pone imágenes, GIF, WebP animados, vídeos o escenas web **detrás de los iconos del escritorio** en Windows 11, en uno o en varios monitores.

La idea es simple:

- **Fácil de usar:** abres la app, eliges un fondo (o arrastras archivos) y se aplica al instante.
- **No estorba:** cuando juegas, pones una ventana a pantalla completa, bloqueas el PC o apagas el monitor, el fondo se pausa y libera recursos.
- **Seguro con tus juegos:** es una aplicación normal de Windows por usuario. No pide administrador, no inyecta código, no usa hooks ni drivers y no choca con anticheats.
- **Siempre gratis:** sin suscripciones, sin cuentas y sin servicios de pago.

---

## Descarga e instalación

1. Ve a la sección de [**Releases**](https://github.com/Alesimm/AetherWall/releases/latest) (también visible en el panel derecho del repositorio).
2. Descarga **`AetherWall-win-Setup.exe`**.
3. Ábrelo: se instala solo para tu usuario (sin permisos de administrador) y recibe actualizaciones automáticas mediante Velopack.

**Requisitos:** Windows 11 (x64).

---

## Qué incluye ahora (`v0.7.0-alpha`)

| Área | Estado | Detalle |
|---|---|---|
| Imágenes | ✅ Listo | JPG, PNG, WebP, AVIF, BMP, TIFF |
| Animaciones | ✅ Listo | GIF y WebP animados con caché en GPU |
| Vídeos | ✅ Listo | MP4, WebM, MKV, MOV, AVI vía Media Foundation o `libmpv` en GPU directa (D3D11) |
| Vista previa | ✅ Listo | Panel flotante tras `550 ms` con reproducción real en bucle (`libmpv`) para vídeos, GIF y WebP |
| Fondos web | ✅ Listo | `.awp` y `.html` aislados en proceso WebView2 aparte con aprobación previa |
| Varios monitores | ✅ Listo | Fondo y modo de ajuste distinto por pantalla (rellenar, ajustar, estirar, centrar) |
| Pausa inteligente | ✅ Listo | Por ventanas cubiertas, pantalla completa, bloqueo, suspensión y pantalla apagada |
| Biblioteca | ✅ Listo | SQLite local, favoritos, filtros, búsqueda y colecciones |
| Descubrir | ✅ Listo | Catálogo Workshop gratuito (14 MP4 MIT) + Wallhaven SFW |
| Rendimiento | ✅ Listo | Motor separado **`AetherWallEngine.exe` (NativeAOT, 6,04 MB)** y perfiles Eco / Equilibrado / Alto rendimiento |
| Interfaz | ✅ Listo | WinUI 3 oscura (obsidiana/coral), barra lateral desplegable, modales y animación de bienvenida |
| Actualizaciones | ✅ Listo | Instalador y feed automático de Velopack en GitHub Releases |
| Shaders HLSL / Plugins | 🔜 Futuro | Planeados para próximas etapas (M7–M8) |

---

## Rendimiento real medido

Mediciones tomadas en `DEV-1` (Ryzen 5 5600G, RTX 4060, monitor 1080p60). Detalles completos en [docs/BENCHMARKS.md](docs/BENCHMARKS.md).

| Escenario (`AetherWallEngine.exe` NativeAOT) | CPU | RAM (WS / privada) | GPU 3D | Hilos |
|---|---:|---:|---:|---:|
| Imagen PNG 4K | 0,00 % | 1 / 68 MB | 0,00 % | 54 |
| Vídeo H.264 1080p en pausa | 0,01 % | 7 / 123 MB | 0,00 % | 33 |
| Vídeo H.264 1080p activo (MF) | 0,46 % | 41 / 157 MB | 0,07 % | 45 |
| Vídeo H.264 4K activo (MF) | 0,47 % | 75 / 323 MB | 0,55 % | 45 |
| Vídeo HEVC 4K activo (`libmpv` GPU D3D11) | 0,73 % | 115 / 360 MB | 1,17 % | 72 |

*(En HEVC 4K, pasar `libmpv` a D3D11 directo bajó la CPU de **10,79 % → 0,73 %** y la GPU 3D de **12,04 % → 1,17 %**.)*

---

## Cómo está organizado

- **`src/AetherWall.Core`** — lógica compartida sin Win32 (biblioteca SQLite, configuración, IPC, proveedores de contenido). Compatible con NativeAOT.
- **`src/AetherWall.Engine`** — motor de escritorio (`Progman`/Composition, Media Foundation, `libmpv` D3D11, GIF/WebP, pausa inteligente).
- **`src/AetherWall.Engine.Host`** — binario nativo **`AetherWallEngine.exe`** (NativeAOT) para minimizar consumo en segundo plano.
- **`src/AetherWall.App`** — interfaz WinUI 3 bajo demanda y host WebView2 aislado (`--webhost`).
- **`tests/`** — 135 pruebas automatizadas en `AetherWall.Core.Tests` y `AetherWall.Engine.Tests`.

---

## Compilar desde el código

Necesitas el SDK de **.NET 10** en Windows 11 (y Visual Studio Build Tools C++ solo si quieres generar `AetherWallEngine.exe` en NativeAOT):

```powershell
dotnet build AetherWall.slnx -c Release -warnaserror
dotnet test --solution AetherWall.slnx -c Release --no-build
```

Más detalles en [docs/BUILDING.md](docs/BUILDING.md) y [CONTRIBUTING.md](CONTRIBUTING.md).

---

## Documentación útil

- **Uso e instalación:** [Guía de usuario](docs/USER_GUIDE.md) · [Instalación](docs/INSTALLATION.md) · [Changelog](CHANGELOG.md)
- **Diseño:** [Arquitectura](docs/ARCHITECTURE.md) · [Decisiones (ADR)](docs/DECISIONS/) · [Roadmap](docs/ROADMAP.md)
- **Calidad y seguridad:** [Seguridad](SECURITY.md) · [Política detallada](docs/SECURITY.md) · [Compatibilidad con juegos](docs/GAMING_COMPATIBILITY.md) · [Modelo de amenazas](docs/THREAT_MODEL.md) · [Benchmarks](docs/BENCHMARKS.md)

---

## Licencia y terceros

- **AetherWall:** código abierto bajo licencia [MIT](LICENSE).
- **Componentes de terceros:** `libmpv` (LGPL-2.1, enlazado dinámicamente como `libmpv-2.dll`), `Velopack` (MIT), `Vortice.Windows` (MIT) y `Microsoft.Data.Sqlite` (MIT).
- **Contribuciones:** revisa [CONTRIBUTING.md](CONTRIBUTING.md) y [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).
