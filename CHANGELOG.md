# Changelog

Formato: [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/). Versionado: [SemVer](https://semver.org/lang/es/).

## [Unreleased]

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
