# ADR-0009: Proveedores de contenido solo con licencia verificable

- Estado: Aceptado
- Fecha: 2026-12-18

## Contexto
Los términos de API de Unsplash y Pexels **prohíben explícitamente las apps de fondos de pantalla**. Ver RESEARCH §7.

## Decisión
Conectores `IContentProvider` que declaran licencia, límites de uso y atribución. Actualización **`v0.6.0-alpha`** tras retirar NASA y ampliar el catálogo animado del Workshop:
- **AetherWall Workshop (`WorkshopCatalogProvider`, `catalog/workshop.json`)**: catálogo propio ligero servido desde GitHub (`raw.githubusercontent.com/Alesimm/AetherWall/main/catalog/workshop.json`) con respaldo local offline. En `v0.6.0-alpha` incluye **14 fondos animados MP4 (`1920×1080`) con licencia MIT** procedentes de [`javiermmdev/livewallpapers-pro`](https://github.com/javiermmdev/livewallpapers-pro) (autos, anime, retro/Minecraft, cyberpunk, paisajes, fantasía, sci-fi y espacio). Las miniaturas se generan y cachean automáticamente con `libmpv` cuando `thumbnailUrl` es `null`.
- **Wallhaven (`WallhavenProvider`, API oficial v1)**: fuente principal de fondos de escritorio panorámicos (`16:9`/`16:10`/`21:9`, `>=1080p`), categorías **Anime**, **Autos**, **Retro**, **Cyberpunk**, **Paisajes**, **Minimal** y **Espacio**, **SFW por defecto (`purity=100`)**, sin clave obligatoria (`45 req/min`) y clave opcional vía `AETHERWALL_WALLHAVEN_API_KEY`.
- **NASA (`NasaMediaProvider`)**: retirado de **Descubrir** y de `catalog/workshop.json` en `v0.6.0-alpha`. Permanece en `AetherWall.Core` solo con sus pruebas de compatibilidad.
- **Openverse (`OpenverseProvider`) y Wikimedia Commons (`WikimediaCommonsProvider`)**: permanecen en `AetherWall.Core` con sus pruebas, pero salen del flujo por defecto tras comprobar sus límites reales (Openverse limita búsquedas anónimas a `10/día` y Wikimedia devuelve `cirrussearch-too-busy-error` en picos de carga).

Se excluyen explícitamente Unsplash, Pexels, Pixabay (sus términos también prohíben distribuir contenido como fondos digitales), Steam Workshop y cualquier *scraping* o evasión de protecciones anti-bot (p. ej. `wallsflow.com` devuelve HTTP 403 Cloudflare; `desktophut.com` no ofrece API pública).

## Consecuencias
+ Catálogo legalmente limpio, sin necesidad de claves API y completamente verificable mediante pruebas automáticas offline.
+ Protección contra descargas truncadas, errores transitorios y archivos duplicados.
− El filtro **Animados** depende de `catalog/workshop.json` (actualmente 14 loops MIT) y de contribuciones por PR; Wallhaven solo sirve imágenes fijas.
