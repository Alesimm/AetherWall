# TASKS

Leyenda: [ ] pendiente · [~] en curso · [x] hecho y verificado · [!] bloqueado o con reservas

## Misión 1: Auditoría, investigación y plan maestro
- [x] Diagnóstico del entorno, investigación, arquitectura, roadmap, ADR 0001–0009
- [x] Licencia MIT; enfoque: uso propio y de amigos
- [x] Repo privado en GitHub; alertas de Dependabot activadas
- [!] Protección de `main`: no disponible en GitHub Free con repo privado. Se trabaja en ramas y PR por convención

## Prototipo 0.0.1 (adelanta lo esencial de M0–M3)
- [x] .NET SDK 10.0.405 en `D:\AetherWall-dev` (sin Visual Studio ni instalaciones globales)
- [x] Solución con `Core`, `Engine`, `App` y pruebas; `dotnet build` sin avisos
- [x] Integración con el escritorio "raised" (probado en 26H2, dos monitores)
- [x] Fondo de imagen (probado: PNG 2560×1440 → 1080p)
- [x] Fondo de vídeo por GPU (probado: H.264 MP4 en ambos monitores)
- [x] Cambio en caliente al modificar el estado (probado)
- [x] Pausa por ventana a pantalla completa (probado con una ventana de prueba)
- [x] Interfaz: galería, aplicar y quitar fondo (probado mediante UI Automation), instancia única (probado)
- [x] El motor sigue al cerrar la interfaz y se cierra solo sin fondos (probado)
- [x] Ejecutable portable único (probado desde una carpeta limpia)
- [x] Mediciones reales en `docs/BENCHMARKS.md`

### Implementado pero SIN probar (no marcar como hecho hasta probarlo)
- [ ] Icono y menú de la bandeja (requiere ratón: probar a mano)
- [ ] Selector de archivos y arrastrar y soltar (probar a mano)
- [ ] Sonido de los vídeos
- [ ] Pausa por bloqueo de sesión, pantalla apagada y suspensión
- [ ] Recuperación tras reiniciar Explorer y tras perder el dispositivo gráfico
- [ ] Conexión y desconexión de monitores, DPI distinto de 100 %
- [ ] Estrategia "legacy" (Windows 11 23H2 o anterior)
- [ ] Imágenes WebP/AVIF/HEIC/JPG con rotación EXIF; vídeos MKV/WebM/MOV, 1080p y 4K

## Siguiente
- [ ] Probar a mano la lista anterior y corregir lo que falle
- [ ] Reducir la RAM del motor (ver ideas en `docs/BENCHMARKS.md`)
- [ ] GIF/WebP animados
- [ ] CI en GitHub Actions (build + test), acciones fijadas por SHA
- [ ] Identificador estable de monitor
- [ ] Inicio automático opcional (nivel B: pedir aprobación)
- [ ] Instalador con Velopack (M5)
- [ ] Favoritos, colecciones, búsqueda; modos de ajuste además de "rellenar"
- [ ] Fondos web aislados (M4)
