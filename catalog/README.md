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
     "category": "anime | cars | cyberpunk | space | nature | minimal",
     "tags": ["anime", "night", "loop", "animated"],
     "kind": "Video | Image | Web",
     "isAnimated": true,
     "downloadUrl": "https://.../archivo.mp4",
     "thumbnailUrl": "https://.../preview.jpg",
     "pageUrl": "https://.../pagina-original",
     "width": 1920,
     "height": 1080,
     "license": "CC0-1.0",
     "licenseUrl": "https://creativecommons.org/publicdomain/zero/1.0/",
     "fileExtension": ".mp4"
   }
   ```
3. Abre un Pull Request. Al fusionarse en `main`, **todas las apps instaladas verán el nuevo fondo inmediatamente** sin necesidad de publicar una nueva versión de AetherWall.
