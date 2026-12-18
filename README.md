<div align="center">

# AetherWall

**Fondos de pantalla vivos para Windows 11: bonitos, ligeros y fáciles de usar.**

Imágenes · GIF animados · Vídeos · Fondos web y shaders · Varios monitores

`Estado: v0.6.0-alpha (M0–M6 completos). Imágenes, GIF/WebP animados, vídeos (incluyendo HEVC/H.265 con vistas previas), fondos web aislados (.awp/.html), Descubrir con Workshop animado (14 MP4 MIT) + Wallhaven SFW, vista previa al pasar el ratón e instalador Velopack con actualizaciones automáticas.`

</div>

---

## La idea

AetherWall es una aplicación de escritorio para Windows 11 que convierte tu escritorio en algo vivo: pones un vídeo, una animación, un GIF o una escena web como fondo, **detrás de los iconos**, en uno o en todos tus monitores.

Tiene tres pilares:

1. **Fácil de usar.** Abres la app, ves tu galería de fondos, haces clic en uno y se aplica. Arrastras un archivo para añadirlo. Sin menús complicados.
2. **No molesta.** Si abres un juego o una app a pantalla completa, bloqueas el PC o se apaga el monitor, el fondo **se detiene de verdad** y libera memoria y GPU. Cerrar la ventana de la app no detiene los fondos: queda un proceso mínimo en la bandeja del sistema.
3. **Seguro con los juegos.** Es una app normal de Windows: no inyecta nada en otros procesos, no usa hooks ni drivers y no interfiere con los anticheats.

## Instalar o probar

Descarga **`AetherWall-win-Setup.exe`** (instalador por usuario sin permisos de administrador, con actualizaciones automáticas) o **`AetherWall.exe`** (versión portable sin instalación) desde *Releases*, ábrelo, añade una imagen, vídeo o fondo web y haz clic en él. Detalles y limitaciones: [docs/INSTALLATION.md](docs/INSTALLATION.md) y [docs/USER_GUIDE.md](docs/USER_GUIDE.md).

## Qué podrá hacer

| | Funcionalidad | Fase |
|---|---|---|
| 🖼️ | Imágenes (JPG, PNG, WebP, AVIF, BMP) | ✅ Prototipo |
| 🎞️ | GIF y WebP animados | ✅ Prototipo |
| 🎬 | Vídeos (MP4, WebM, MKV, MOV) con decodificación por GPU | ✅ Prototipo |
| 🖥️ | Un fondo distinto por monitor, o el mismo en todos | ✅ Prototipo |
| ⏸️ | Pausa inteligente y suspensión profunda: ventanas, pantalla completa, bloqueo, pantalla apagada | ✅ Prototipo |
| 📐 | Ajuste y pausa por pantalla o global (rellenar, ajustar, estirar, centrar) | ✅ Prototipo |
| 🚀 | Inicio con Windows (opcional) | ✅ Prototipo |
| 📚 | Biblioteca en SQLite (añadir, quitar, aplicar, colecciones) | ✅ Prototipo |
| ⭐ | Favoritos, filtros, colecciones y búsqueda | ✅ Prototipo |
| ⚡ | Perfiles Eco / Equilibrado / Alto rendimiento (EcoQoS + suspensión profunda) | ✅ Prototipo |
| 🌐 | Fondos web (HTML/CSS/JS/WebGL y paquetes `.awp`) en un entorno aislado | ✅ Prototipo |
| 📦 | Instalador sin permisos de administrador y actualizaciones automáticas | ✅ MVP (`0.1.0-alpha`) |
| 🔎 | Descubrir y Workshop integrado (Wallhaven SFW + 14 vídeos animados MIT + preview 2 s) | ✅ M6 (`0.6.0-alpha`) |
| ✨ | Shaders nativos y fondos interactivos con el ratón | Después |
| 🧩 | Plugins | Futuro |

## Cómo está hecho

- **C# / .NET 10**: un único lenguaje para todo el proyecto.
- **WinUI 3**: interfaz nativa de Windows 11, minimalista y en modo oscuro.
- **Windows.UI.Composition + Media Foundation + Direct3D 11**: la GPU decodifica el vídeo y Windows lo compone; no hay bucle de render.
- **WebView2**: fondos web, cada uno en un proceso aislado.
- **Velopack**: instalador y actualizaciones.

Hay dos piezas principales: el **motor**, un proceso en segundo plano que muestra los fondos, y la **app**, la ventana que solo se abre cuando quieres elegir o configurar algo. En el prototipo son el mismo `AetherWall.exe` en dos modos. Los detalles están en [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Documentación

- [Roadmap](docs/ROADMAP.md) · [Tareas](TASKS.md) · [Changelog](CHANGELOG.md)
- [Arquitectura](docs/ARCHITECTURE.md) · [Stack](docs/TECH_STACK.md) · [Investigación](docs/RESEARCH.md) · [Decisiones (ADR)](docs/DECISIONS/)
- [Rendimiento](docs/PERFORMANCE.md) · [Seguridad](docs/SECURITY.md) · [Compatibilidad con juegos](docs/GAMING_COMPATIBILITY.md)
- [Compilar](docs/BUILDING.md) · [Instalar](docs/INSTALLATION.md) · [Guía de usuario](docs/USER_GUIDE.md)

## Licencia

Código abierto bajo licencia [MIT](LICENSE). El repositorio es privado: se comparte con amigos invitados.
