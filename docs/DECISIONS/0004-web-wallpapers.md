# ADR-0004: Fondos web con WebView2 en un proceso aislado

- Estado: Aceptado (implementado en `0.0.6` como proceso hijo `--webhost`)
- Fecha: 2026-12-09

## Decisión
WebView2 Evergreen alojado en `AetherWall.WebHost.exe`, un proceso por fondo con carpeta de datos propia. Origen virtual HTTPS, navegación y red bloqueadas por defecto, sin host objects y permisos web denegados. Los permisos que declara el manifiesto requieren aprobación del usuario.

## Alternativas
CEF (+150 MB por app y mantenimiento propio de Chromium), WebView2 dentro del motor (un fondo podría arrastrar la memoria y la estabilidad del motor).

## Consecuencias
+ Runtime ya presente en Windows 11 y actualizado por Microsoft; aislamiento real; liberación total de memoria al pausar.
− Coste base de Chromium (≈100+ MB por fondo web). Se documenta como el tipo de fondo "más caro".
