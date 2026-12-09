# ADR-0002: C# / .NET 10 con WinUI 3 (Windows App SDK 2.x)

- Estado: Propuesto
- Fecha: 2026-12-09

## Contexto
Necesitamos una UI premium nativa de Windows 11 (Fluent, Mica), acceso intensivo a Win32/D3D/MF, mantenibilidad y una base para la comunidad.

## Decisión
C# sobre .NET 10 LTS (soporte hasta nov. 2028) para todo el código. WinUI 3 (Windows App SDK 2.x, sin empaquetar, self-contained) para la UI. CsWin32 para P/Invoke y Vortice.Windows para D3D11/DXGI/MF. El motor se publica con NativeAOT.

## Alternativas consideradas
C++/WinRT (productividad, seguridad), Rust (sin UI nativa madura para Windows 11 y mezcla de toolchains), WPF (aspecto de Windows 11 incompleto, modo mantenimiento), Electron/Tauri (consumo). Detalle en RESEARCH §2.

## Consecuencias
+ Un solo lenguaje y una sola toolchain, UI de primera clase y AOT para el proceso residente.
− NativeAOT exige código libre de reflexión (source generators para JSON y P/Invoke). Hacen falta las C++ Build Tools para publicar.
