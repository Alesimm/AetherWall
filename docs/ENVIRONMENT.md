# Diagnóstico del entorno de desarrollo

> Recopilado el 2026-12-09 mediante consultas de solo lectura (CIM/WMI, `EnumDisplaySettings`, `--version`). No se modificó ninguna configuración.

## Hardware

| Componente | Valor detectado | Implicación para AetherWall |
|---|---|---|
| CPU | AMD Ryzen 5 5600G (6C/12T, 3.9 GHz) | CPU de gama media: buen banco de pruebas para el presupuesto de CPU. |
| iGPU | Radeon Vega 7 (integrada en el 5600G) | **No aparece** en `Win32_VideoController` → probablemente desactivada en BIOS. No podemos probar escenarios de iGPU / híbridos en este equipo. |
| GPU | NVIDIA GeForce RTX 4060 (driver 32.0.16.2114) | NVDEC con H.264, HEVC, VP9 y AV1 por hardware. Equipo "alto" para benchmarks. |
| RAM | 32 GB | Holgada; los presupuestos de memoria deben fijarse pensando en equipos de 8 GB. |
| Almacenamiento | NVMe WD SN570 500 GB (C:, 88 GB libres) + SATA Kingston A400 480 GB (D:, 219 GB libres) | Biblioteca por defecto en `%LOCALAPPDATA%`; ofrecer ubicación configurable (D:). |
| Batería | No | No podemos probar la política "pausar con batería" en hardware real → requiere pruebas simuladas + equipo portátil externo. |

## Monitores

| Pantalla | Resolución | Frecuencia | Posición | Panel |
|---|---|---|---|---|
| `\\.\DISPLAY1` (principal) | 1920×1080 | **165 Hz** | (0,0) | ~27" (HKM2700) |
| `\\.\DISPLAY2` | 1920×1080 | **60 Hz** | (-1920,0), a la izquierda | ~15" (NCS2275) |

Configuración ideal para probar: **frecuencias mixtas** (165/60), monitor secundario con coordenadas negativas. Escalado DPI: no verificado (pendiente en el spike de monitores).

## Sistema operativo

- Windows 11 Pro **26H2**, build **26300.9974**, x64.
- Plan de energía: "W11AS Optimized" (personalizado).
- WebView2 Runtime **158.0.4370.61** (Evergreen) presente.
- Windows App Runtime presente: 1.2, 1.4–1.8 y **2.x**.
- Extensiones de códec instaladas: VP9, AV1, MPEG-2, Web Media (WebM/Matroska), WebP, HEIF, RAW.
- **No instalada**: HEVC Video Extension (es de pago). Los vídeos HEVC/H.265 no se reproducirán con Media Foundation hasta que el usuario la instale → debe detectarse y comunicarse en la UI.

## Herramientas instaladas

| Herramienta | Estado |
|---|---|
| git 2.53 | ✅ |
| GitHub CLI 2.103.3 | ✅ autenticado como cuenta del usuario, permisos `repo`, `workflow`, `gist`, `read:org` |
| .NET | ⚠️ solo **runtimes** 6.0, 8.0 y 10.0.15. **No hay SDK** de .NET |
| Visual Studio / Build Tools | ❌ (no hay `vswhere`, MSBuild ni MSVC) |
| Windows SDK | ❌ (no existe `Windows Kits\10\Include`) |
| Rust 1.100 / cargo | ✅ (no se usará en el producto, ver ADR-0002) |
| Node 24.16, Python 3.13 | ✅ (útiles para herramientas de wallpapers web y scripts) |
| VS Code | ✅ |
| winget | ✅ (`Microsoft.DotNet.SDK.10` 10.0.405 disponible) |
| ffmpeg, mpv, CMake, WiX, signtool, Velopack (`vpk`) | ❌ |

## Herramientas de compilación instaladas para el proyecto (2026-12-09)

Todo vive en **`D:\AetherWall-dev`** (≈3,4 GB), fuera del repositorio y fuera de C:. No se instaló nada global ni se tocó el `PATH` del sistema.

| Ruta | Contenido |
|---|---|
| `D:\AetherWall-dev\dotnet` | .NET SDK 10.0.405, descargado en zip desde `builds.dotnet.microsoft.com` y verificado con su SHA-512 oficial |
| `D:\AetherWall-dev\nuget` | Caché de paquetes NuGet |
| `D:\AetherWall-dev\artifacts` | Salida de compilación (`bin`, `obj`, `portable`) |
| `D:\AetherWall-dev\samples` | Imagen y vídeo de prueba (`flower.mp4`, CC0, de MDN) |

Para usarlo en una terminal: `. .\eng\env.ps1`. Para desinstalarlo todo: borrar `D:\AetherWall-dev`.

**No instalado (a propósito):** Visual Studio Build Tools. Solo hacen falta para NativeAOT, que el prototipo no usa. Tampoco `vpk` (Velopack), que llegará con el instalador (M5).

## Perfiles de hardware objetivo

El equipo de desarrollo es de **gama alta**. Para validar los perfiles Eco o Equilibrado necesitamos al menos una medición de referencia en hardware modesto, por ejemplo con la iGPU del 5600G activada o en un portátil con gráfica integrada y batería. Queda pendiente en `docs/BENCHMARKS.md`.
