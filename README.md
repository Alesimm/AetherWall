<div align="center">

# AetherWall

**Fondos de pantalla vivos para Windows 11: bonitos, ligeros y fáciles de usar.**

Imágenes · GIF animados · Vídeos · Fondos web y shaders · Varios monitores

`Estado: en desarrollo temprano. Todavía no hay versión ejecutable.`

</div>

---

## La idea

AetherWall es una aplicación de escritorio para Windows 11 que convierte tu escritorio en algo vivo: pones un vídeo, una animación, un GIF o una escena web como fondo, **detrás de los iconos**, en uno o en todos tus monitores.

Tiene tres pilares:

1. **Fácil de usar.** Abres la app, ves tu galería de fondos, haces clic en uno y se aplica. Arrastras un archivo para añadirlo. Sin menús complicados.
2. **No molesta.** Si abres un juego o una app a pantalla completa, bloqueas el PC o se apaga el monitor, el fondo **se detiene de verdad** y libera memoria y GPU. Cerrar la ventana de la app no detiene los fondos: queda un proceso mínimo en la bandeja del sistema.
3. **Seguro con los juegos.** Es una app normal de Windows: no inyecta nada en otros procesos, no usa hooks ni drivers y no interfiere con los anticheats.

## Qué podrá hacer

| | Funcionalidad | Fase |
|---|---|---|
| 🖼️ | Imágenes (JPG, PNG, WebP, AVIF, BMP) y GIF/WebP animados | MVP |
| 🎬 | Vídeos (MP4, WebM, MKV, MOV) con decodificación por GPU | MVP |
| 🖥️ | Un fondo distinto por monitor, o el mismo en todos | MVP |
| ⏸️ | Pausa inteligente: juegos, pantalla completa, bloqueo, batería | MVP |
| 📚 | Biblioteca con favoritos, colecciones y búsqueda | MVP |
| ⚡ | Perfiles Eco / Equilibrado / Alto rendimiento | MVP |
| 🌐 | Fondos web (HTML/CSS/JS/WebGL) en un entorno aislado | MVP |
| 📦 | Instalador sin permisos de administrador y actualizaciones automáticas | MVP |
| 🔎 | Buscador de fondos en fuentes con licencia libre | Después |
| ✨ | Shaders nativos y fondos interactivos con el ratón | Después |
| 🧩 | Plugins | Futuro |

## Cómo está hecho

- **C# / .NET 10**: un único lenguaje para todo el proyecto.
- **WinUI 3**: interfaz nativa de Windows 11, minimalista y en modo oscuro.
- **Direct3D 11 + Media Foundation**: render y vídeo acelerados por GPU sin dependencias pesadas.
- **WebView2**: fondos web, cada uno en un proceso aislado.
- **Velopack**: instalador y actualizaciones.

Hay dos piezas principales: el **motor**, un proceso mínimo que siempre está activo y dibuja los fondos, y la **app**, la ventana que solo se abre cuando quieres elegir o configurar algo. Los detalles están en [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Documentación

- [Roadmap](docs/ROADMAP.md) · [Tareas](TASKS.md) · [Changelog](CHANGELOG.md)
- [Arquitectura](docs/ARCHITECTURE.md) · [Stack](docs/TECH_STACK.md) · [Investigación](docs/RESEARCH.md) · [Decisiones (ADR)](docs/DECISIONS/)
- [Rendimiento](docs/PERFORMANCE.md) · [Seguridad](docs/SECURITY.md) · [Compatibilidad con juegos](docs/GAMING_COMPATIBILITY.md)
- [Compilar](docs/BUILDING.md) · [Instalar](docs/INSTALLATION.md) · [Guía de usuario](docs/USER_GUIDE.md)

## Licencia

Código abierto bajo licencia [MIT](LICENSE). El repositorio es privado: se comparte con amigos invitados.
