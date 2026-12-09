# Changelog

Formato: [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/). Versionado: [SemVer](https://semver.org/lang/es/).

## [Unreleased]

## [0.0.2] - 2026-12-09
Segundo prototipo: calidad de imagen, pausa que funciona con ventanas normales y configuración.

### Added
- **GIF animados**: se reproducen a su velocidad. Tras la primera vuelta los fotogramas quedan en la GPU y no se decodifica más.
- **Iniciar con Windows** (opcional, desactivado por defecto): arranca el motor al iniciar sesión, sin abrir la ventana.
- **Modos de pausa**: cuando las ventanas tapan el escritorio (por defecto), solo a pantalla completa, o nunca.
- **Ajuste del fondo**: rellenar, ajustar, estirar o centrar, para imágenes, GIF y vídeos.
- **Favoritos, filtros** (todos, favoritos, imágenes, vídeos) **y búsqueda** por nombre en la biblioteca.
- **Avisos en la app** cuando un fondo no se puede mostrar: códec ausente (HEVC), archivo dañado o archivo que ya no está.
- Identificador estable de monitor: el fondo sigue a la pantalla física aunque Windows renumere las salidas.
- Pruebas del motor (20) y CI en GitHub Actions con las acciones fijadas por SHA. Total: 69 pruebas.
- ADR 0010 (escalado y GIF), 0011 (pausa por cobertura) y 0012 (inicio con Windows).

### Changed
- **Vídeo**: se compone a su resolución real y lo escala Windows, no Media Foundation. Un vídeo 4K en una pantalla 1080p gana nitidez (medido en `docs/BENCHMARKS.md`) y usa unos 150 MB más de memoria de vídeo.
- Las imágenes que hay que ampliar usan un filtro bicúbico.
- `state.json` pasa al esquema 2. Los ajustes de 0.0.1 se migran solos.
- Las instancias de desarrollo (`AETHERWALL_HOME`) ya no chocan con la instalación real.

### Fixed
- **El vídeo no se pausaba con una ventana maximizada**, solo con una que ocupara la pantalla entera incluida la barra de tareas. Tampoco con varias ventanas que juntas tapaban el escritorio.
- Una pausa pedida mientras el vídeo todavía se abría se perdía y el vídeo seguía reproduciéndose oculto.
- Las superposiciones invisibles a pantalla completa (la de la gráfica, por ejemplo) ya no cuentan como ventanas que tapan.
- Vídeos que informan su tamaño después de abrirse se quedaban con la forma equivocada.
- El motor se cerraba si Explorer aún no estaba listo; ahora reintenta durante 2 minutos.

### Known issues
- Los WebP animados muestran solo el primer fotograma.
- El consumo de RAM del motor sigue por encima del presupuesto.
- Sin probar: inicio con Windows en un reinicio real, reinicio de Explorer, escalado DPI distinto de 100 %, Windows 11 23H2 o anterior, juegos reales, sonido de los vídeos.

## [0.0.1] - 2026-12-09
Primer prototipo ejecutable.

### Added
- Fondos de **imagen** y de **vídeo** detrás de los iconos del escritorio, en Windows 11 24H2 o posterior (escritorio "raised").
- Un fondo por monitor o el mismo en todos; cambio en caliente sin reiniciar nada.
- Vídeo decodificado por GPU (Media Foundation) y compuesto por Windows, sin bucle de render propio.
- Pausa automática del vídeo cuando una ventana cubre el monitor por completo, al bloquear la sesión, al apagarse la pantalla y al suspender el equipo.
- Interfaz WinUI 3 oscura: galería con miniaturas, arrastrar y soltar, selector de pantalla, opciones de sonido y pausa.
- El motor sigue activo al cerrar la ventana, con icono en la bandeja (abrir, pausar, salir), y se cierra solo si no hay nada que mostrar.
- Ejecutable portable único (`eng/publish.ps1`).
- 23 pruebas unitarias de la lógica (formatos, encuadre, política de pausa, persistencia, biblioteca).
- Documentación inicial, ADR 0001–0009, licencia MIT.

### Known issues
- Los GIF/WebP animados muestran solo el primer fotograma.
- No hay inicio automático con Windows ni instalador.
- El consumo de RAM del motor supera el presupuesto (ver `docs/BENCHMARKS.md`).
- Sin probar: reinicio de Explorer, cambio de monitores en caliente, escalado DPI distinto de 100 %, Windows 11 23H2 o anterior, juegos reales.
