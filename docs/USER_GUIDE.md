# Guía de usuario (prototipo 0.0.1)

## Poner un fondo
1. Abre `AetherWall.exe`.
2. Pulsa **Añadir** o arrastra imágenes y vídeos a la ventana. Los archivos se usan desde donde están: AetherWall no los copia ni los modifica.
3. Elige arriba a la derecha la pantalla de destino ("Todas las pantallas" o una concreta).
4. Haz clic en una tarjeta. El fondo aparece detrás de los iconos del escritorio y la tarjeta queda marcada.

Clic derecho en una tarjeta: aplicar, mostrar en el Explorador o quitar de la biblioteca (el archivo no se borra).

Puedes **cerrar la ventana**: el fondo sigue. Queda un icono de AetherWall en la bandeja del sistema (junto al reloj).

## Quitar el fondo
- **Quitar fondo** en la app: vuelve el fondo normal de Windows en la pantalla elegida.
- Icono de la bandeja → **Salir**: detiene AetherWall. Al abrir la app otra vez se recuperan los fondos que tenías.

## Icono de la bandeja
Clic derecho: *Abrir AetherWall*, *Pausar fondos / Reanudar fondos*, *Salir*. Doble clic: abre la app.

## Opciones (botón del engranaje)
- **Sonido de los vídeos**: silenciado por defecto.
- **Pausar con juegos y apps a pantalla completa**: activado por defecto. El vídeo de una pantalla se detiene mientras una ventana la tapa por completo.

Además, los vídeos se pausan solos al bloquear la sesión, al apagarse la pantalla y al suspender el equipo.

## Formatos
- Imágenes: JPG, PNG, BMP, GIF, WebP, AVIF, HEIC, TIFF. Los GIF y WebP animados muestran **solo el primer fotograma** en esta versión.
- Vídeos: MP4, M4V, MOV, MKV, WebM, AVI, WMV. Depende de los códecs de Windows: H.265 necesita la extensión HEVC de Microsoft Store.
- Los fondos siempre rellenan la pantalla (se recortan los bordes si la proporción no coincide).

## Limitaciones conocidas
- No se inicia con Windows: tras reiniciar hay que abrir AetherWall para recuperar los fondos.
- Sin fondos web, buscador ni shaders todavía.
- Si algo falla: engranaje → *Abrir carpeta de registros*.
