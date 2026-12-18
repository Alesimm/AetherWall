# ADR-0009: Proveedores de contenido solo con licencia verificable

- Estado: Aceptado
- Fecha: 2026-12-18

## Contexto
Los términos de API de Unsplash y Pexels **prohíben explícitamente las apps de fondos de pantalla**. Ver RESEARCH §7.

## Decisión
Conectores `IContentProvider` que declaran licencia, límites de uso y atribución. Fase inicial implementada en M6 (`v0.4.0-alpha`):
- **NASA Image and Video Library** (`NasaMediaProvider`): dominio público, imágenes y vídeos `.mp4` resueltos bajo demanda desde `collection.json`.
- **Openverse** (`OpenverseProvider`): imágenes con licencias Creative Commons / Dominio Público, con filtro `mature=false`.
- **Wikimedia Commons** (`WikimediaCommonsProvider`): imágenes, GIF animados y vídeos WebM/OGV con extracción de autor y licencia SPDX desde `extmetadata` y tolerancia a respuestas temporales de `cirrussearch-too-busy-error`.

Cada descarga en `%LOCALAPPDATA%\AetherWall\library\downloads` usa `WallpaperDownloader`: progreso en streaming, cancelación, reanudación HTTP `Range` sobre `.part`, reintentos acotados con *backoff*, deduplicación por hash SHA-256 y archivo adjunto `.attribution.json` con procedencia, autor, licencia SPDX y URL original.

Se excluyen explícitamente Unsplash, Pexels y Steam Workshop. Pixabay y Wallhaven quedan como posibles conectores futuros tras revisión legal.

## Consecuencias
+ Catálogo legalmente limpio, sin necesidad de claves API y completamente verificable mediante pruebas automáticas offline.
+ Protección contra descargas truncadas, errores transitorios y archivos duplicados.
− Wikimedia Commons puede responder ocasionalmente `cirrussearch-too-busy-error`; el agregador aísla el fallo y muestra resultados de NASA y Openverse con un aviso discreto.
