# ADR-0009: Proveedores de contenido solo con licencia verificable

- Estado: Aceptado
- Fecha: 2026-12-18

## Contexto
Los términos de API de Unsplash y Pexels **prohíben explícitamente las apps de fondos de pantalla**. Ver RESEARCH §7.

## Decisión
Conectores `IContentProvider` que declaran licencia, límites de uso y atribución. Actualización **`v0.5.0-alpha`** tras verificar límites reales en producción:
- **AetherWall Workshop (`WorkshopCatalogProvider`, `catalog/workshop.json`)**: catálogo propio ligero servido desde GitHub (`raw.githubusercontent.com/Alesimm/AetherWall/main/catalog/workshop.json`) con respaldo local offline. Permite añadir fondos animados `.mp4`/`.webm`/`.gif` y paquetes `.awp` por Pull Request sin servidor propio ni actualizar el binario.
- **Wallhaven (`WallhavenProvider`, API oficial v1)**: fuente principal de fondos de escritorio panorámicos (`16:9`/`16:10`/`21:9`, `>=1080p`), categorías **Anime**, **Autos**, **Cyberpunk**, **Espacio**, **Minimal** y **Naturaleza**, **SFW por defecto (`purity=100`)**, sin clave obligatoria (`45 req/min`) y clave opcional vía `AETHERWALL_WALLHAVEN_API_KEY`.
- **NASA Image and Video Library (`NasaMediaProvider`)**: dominio público, imágenes y vídeos `.mp4` resueltos desde `collection.json` (con codificación de espacios en URL).
- **Openverse (`OpenverseProvider`) y Wikimedia Commons (`WikimediaCommonsProvider`)**: permanecen en `AetherWall.Core` con sus pruebas, pero salen del flujo por defecto tras comprobar sus límites reales (Openverse limita búsquedas anónimas a `10/día` y Wikimedia devuelve `cirrussearch-too-busy-error` en picos de carga).

Se excluyen explícitamente Unsplash, Pexels, Steam Workshop y cualquier *scraping* o evasión de protecciones anti-bot (p. ej. `wallsflow.com` devuelve HTTP 403 Cloudflare; `desktophut.com` no ofrece API pública).

## Consecuencias
+ Catálogo legalmente limpio, sin necesidad de claves API y completamente verificable mediante pruebas automáticas offline.
+ Protección contra descargas truncadas, errores transitorios y archivos duplicados.
− Wikimedia Commons puede responder ocasionalmente `cirrussearch-too-busy-error`; el agregador aísla el fallo y muestra resultados de NASA y Openverse con un aviso discreto.
