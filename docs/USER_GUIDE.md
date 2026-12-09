# Guía de usuario (prototipo 0.0.2)

## Poner un fondo
1. Abre `AetherWall.exe`.
2. Pulsa **Añadir** o arrastra imágenes, GIF y vídeos a la ventana. Los archivos se usan desde donde están: AetherWall no los copia ni los modifica.
3. Elige arriba a la derecha la pantalla de destino ("Todas las pantallas" o una concreta).
4. Haz clic en una tarjeta. El fondo aparece detrás de los iconos del escritorio y la tarjeta queda marcada.

Clic derecho en una tarjeta: aplicar, mostrar en el Explorador, añadir o quitar de favoritos, o quitar de la biblioteca (el archivo no se borra).

Puedes **cerrar la ventana**: el fondo sigue. Queda un icono de AetherWall en la bandeja del sistema (junto al reloj).

## Encontrar un fondo
- **Estrella** de cada tarjeta: lo marca como favorito.
- **Todos / Favoritos / Imágenes / Vídeos**: filtra la biblioteca.
- **Buscar por nombre**: filtra mientras escribes.

## Quitar el fondo
- **Quitar fondo** en la app: vuelve el fondo normal de Windows en la pantalla elegida.
- Icono de la bandeja → **Salir**: detiene AetherWall. Al abrir la app otra vez se recuperan los fondos que tenías.

## Icono de la bandeja
Clic derecho: *Abrir AetherWall*, *Pausar fondos / Reanudar fondos*, *Salir*. Doble clic: abre la app.

## Configuración (botón del engranaje)
Los cambios se aplican al momento, sin reiniciar nada.

- **Iniciar con Windows**: desactivado por defecto. Al activarlo, AetherWall arranca al iniciar sesión y vuelve a poner los fondos elegidos, sin abrir la ventana. Aparece en la pestaña *Aplicaciones de arranque* del Administrador de tareas, y también se puede desactivar desde ahí. Si mueves el `.exe` portable a otra carpeta, abre la app una vez para que la entrada apunte al sitio nuevo.
- **Sonido de los vídeos**: silenciado por defecto.
- **Pausar vídeos y GIF**:
  - *Cuando las ventanas tapan el escritorio* (por defecto): se pausa en cuanto el fondo de esa pantalla deja de verse, sea por un juego, una ventana maximizada o varias ventanas que juntas lo cubren. Se reanuda al volver a verse.
  - *Solo a pantalla completa*: se pausa solo si una ventana ocupa la pantalla entera, barra de tareas incluida.
  - *Nunca*.
- **Ajuste del fondo a la pantalla**:
  - *Rellenar* (por defecto): cubre toda la pantalla y recorta lo que sobra.
  - *Ajustar*: se ve entero, con bandas negras si la proporción no coincide.
  - *Estirar*: ocupa toda la pantalla aunque se deforme.
  - *Centrar*: tamaño original, sin escalar.

Cada pantalla se pausa por separado. Además, todo se pausa al bloquear la sesión, al apagarse la pantalla y al suspender el equipo. Las imágenes fijas no gastan nada, así que no hay nada que pausar.

## Calidad con fondos más grandes que la pantalla
- **Imágenes**: se reducen una sola vez a los píxeles exactos de la pantalla con un filtro de promediado, sin dientes de sierra. Una imagen 8K en una pantalla 1080p queda igual de limpia que una 1080p.
- **Vídeos**: se decodifican a su resolución real y Windows los reduce al componer. Un vídeo 4K en una pantalla 1080p se ve más nítido que en la versión 0.0.1, a cambio de más memoria de vídeo (ver `docs/BENCHMARKS.md`).
- **Fondos más pequeños que la pantalla**: se amplían con suavizado. No se puede recuperar detalle que el archivo no tiene.

## Formatos
- Imágenes: JPG, PNG, BMP, WebP, AVIF, HEIC, TIFF. Se respeta la rotación de las fotos hechas con el móvil.
- GIF animados: se reproducen a su velocidad. Los **WebP animados** muestran solo el primer fotograma (el decodificador de Windows no entrega el resto).
- Vídeos: MP4, M4V, MOV, MKV, WebM, AVI, WMV. Depende de los códecs de Windows: H.265 necesita la extensión HEVC de Microsoft Store.

## Si un fondo no aparece
La app muestra un aviso rojo con el motivo: falta el códec del vídeo, el archivo está dañado o ya no está donde estaba. Para más detalle: engranaje → *Abrir carpeta de registros*.

## Limitaciones conocidas
- Sin fondos web, buscador, colecciones ni shaders todavía.
- No hay instalador ni actualizaciones automáticas.
- Un GIF muy largo o muy grande (más de 384 MB de fotogramas) se decodifica mientras se reproduce y usa bastante CPU.
- El ajuste y el modo de pausa son los mismos para todas las pantallas.
