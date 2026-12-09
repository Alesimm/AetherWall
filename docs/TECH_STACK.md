# Stack tecnológico

Resumen de las decisiones. La justificación detallada está en `docs/RESEARCH.md` y en los ADR.

| Área | Elección | Alternativa descartada | ADR |
|---|---|---|---|
| Lenguaje | C# 14 / **.NET 10 LTS** | C++, Rust | 0002 |
| UI | **WinUI 3 / Windows App SDK 2.x**, sin empaquetar, self-contained | WPF, Electron, Tauri | 0002 |
| Modelo de procesos | UI bajo demanda + **motor NativeAOT** + WebHost por fondo web | Proceso único | 0001 |
| Win32 interop | **CsWin32** (generador de P/Invoke, compatible con AOT) | P/Invoke manual | 0002 |
| Gráficos | **Direct3D 11 + DXGI flip-model** vía **Vortice.Windows** | D3D12, Vulkan, Win2D | 0003 |
| Vídeo | **Media Foundation `IMFMediaEngine`** con salida a textura D3D11 | libmpv (módulo opcional futuro), LibVLC | 0003 |
| Imágenes | **WIC** (+ extensiones de códec del sistema) | ImageSharp, SkiaSharp | 0003 |
| Web | **WebView2** en un proceso aislado | CEF, Electron | 0004 |
| Integración con el escritorio | WorkerW/Progman con estrategias Legacy/Raised (24H2+) | — | 0005 |
| Persistencia | **SQLite** (Microsoft.Data.Sqlite) + JSON para los ajustes | LiteDB, EF Core (pesado con AOT) | 0001 |
| IPC | Named pipe con ACL del usuario + JSON con source-gen | gRPC, StreamJsonRpc (no AOT) | 0001 |
| Logging | `Microsoft.Extensions.Logging` + sumidero a archivo propio con rotación | Serilog (posible después) | — |
| Tests | **xUnit v3**, FlaUI (UI), BenchmarkDotNet | MSTest, WinAppDriver (abandonado) | 0006 |
| Análisis | Analizadores .NET (`AnalysisLevel=latest-recommended`), nullable activado, `TreatWarningsAsErrors` en CI, **CodeQL**, Dependabot, `dotnet list package --vulnerable` | — | 0006 |
| Instalador/actualizaciones | **Velopack** (por usuario, sin admin, delta y firma) | MSIX (Store más adelante), Inno, WiX | 0007 |
| Inicio automático | Clave `HKCU\...\Run` (opcional, desactivada por defecto) | Tarea programada, servicio | 0007 |
| Licencia | **MIT** (repositorio privado, uso propio y de amigos) | MPL-2.0, Apache-2.0, GPL-3.0 | 0008 |

## Versiones fijadas

Se fijan en `Directory.Packages.props` (Central Package Management) y en `global.json` cuando se cree la solución.
