# AetherWall Workshop (`catalog/workshop.json`)

Catálogo curado y ultraligero (sin servidor propio) que alimenta el apartado **Descubrir** de AetherWall con fondos animados (`.mp4`, `.webm`, `.gif`), imágenes de alta resolución y futuros paquetes web interactivos (`.awp`).

La app lee la versión más reciente directamente desde:
```
https://raw.githubusercontent.com/Alesimm/AetherWall/main/catalog/workshop.json
```
Si no hay conexión, usa automáticamente la copia local incluida con la app.

## Cómo añadir un fondo al Workshop
1. Asegúrate de que el archivo sea **de dominio público, Creative Commons o propio con permiso explícito** (ADR-0009; no enlazar Unsplash, Pexels ni obras protegidas sin licencia).
2. Añade una entrada en `items` dentro de `workshop.json`:
   ```json
   {
     "id": "mi-fondo-01",
     "title": "Nombre corto",
     "author": "Autor",
     "category": "anime | cars | retro | cyberpunk | space | nature | minimal | fantasy | scifi | city",
     "tags": ["anime", "night", "loop", "animated"],
     "kind": "Video | Image | Web",
     "isAnimated": true,
     "downloadUrl": "https://.../archivo.mp4",
     "thumbnailUrl": null,
     "pageUrl": "https://.../pagina-original",
     "width": 1920,
     "height": 1080,
     "license": "MIT | CC0-1.0",
     "licenseUrl": "https://creativecommons.org/publicdomain/zero/1.0/",
     "fileExtension": ".mp4"
   }
   ```
   Si `thumbnailUrl` es `null` en un vídeo, la app extrae y almacena automáticamente un fotograma real de vista previa en caché con `libmpv`.

## Fuentes incluidas actualmente (`v0.6.0-alpha`)
- 14 vídeos animados MP4 (`1920×1080`) con licencia **MIT** desde [`javiermmdev/livewallpapers-pro`](https://github.com/javiermmdev/livewallpapers-pro) cubriendo autos (BMW M4, Nissan GT-R R34, Mazda RX-7), anime (One Piece Gear 5, Girl with Dog), retro/pixel (Minecraft Snowy Campfire), cyberpunk, paisajes (Rainy Forest, Urban Life Street), fantasía, sci-fi y espacio.
- Se retiraron las entradas de NASA por petición del proyecto.
3. Abre un Pull Request. Al fusionarse en `main`, **todas las apps instaladas verán el nuevo fondo inmediatamente** sin necesidad de publicar una nueva versión de AetherWall.
