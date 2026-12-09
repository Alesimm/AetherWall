# ADR-0003: Direct3D 11 + Media Foundation + WIC

- Estado: Propuesto
- Fecha: 2026-12-09

## Decisión
- Render: D3D11 con un dispositivo compartido por adaptador y un swap chain flip-model por monitor con objeto de espera de latencia.
- Vídeo: `IMFMediaEngine` en modo *frame server*, con decodificación por hardware y transferencia a textura solo cuando hay fotograma nuevo.
- Imágenes: WIC más las extensiones de códec del sistema.
- Formatos no soportados por el SO: módulo opcional libmpv (LGPL, enlazado dinámicamente) en M8.

## Alternativas
D3D12 o Vulkan (complejidad sin beneficio para este caso), Win2D (depende de WinUI y es pesado en el motor), libmpv como motor principal (+30–80 MB, licencias), LibVLC.

## Consecuencias
+ Sin dependencias pesadas, decodificación por hardware y consumo mínimo.
− Cobertura de formatos atada a los códecs instalados (p. ej., HEVC requiere la extensión de pago, AVI con códecs antiguos no va). Hay que detectarlo y comunicarlo.
− Spike necesario: compatibilidad de ventanas `WS_EX_LAYERED` (24H2+) con flip-model; alternativa: DirectComposition.
