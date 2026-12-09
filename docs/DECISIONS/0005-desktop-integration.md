# ADR-0005: Integración con el escritorio mediante estrategias versionadas

- Estado: Aceptado. Estrategia *Raised* validada en Windows 11 26H2 (build 26300) el 2026-12-09; estrategia *Legacy* implementada pero **sin probar**
- Fecha: 2026-12-09

## Contexto
No hay API pública para dibujar detrás de los iconos. El método WorkerW cambió en Windows 11 24H2 ("raised desktop": WorkerW hija de Progman). Ver RESEARCH §1.

## Decisión
`IDesktopHostStrategy` con implementaciones `LegacyWorkerW` y `RaisedDesktop` (hija de Progman bajo SHELLDLL_DefView, ventana layered alfa 255 antes de SetParent, `0x052C` con wParam 0xD y lParam 1, enviado una sola vez). Selección por **detección de estructura**, no por número de build. Se vigila `TaskbarCreated` para reconectar. Si se detecta fallo, se restaura el fondo nativo de Windows y se informa al usuario.

## Consecuencias
+ Resistente a variaciones entre builds y fácil de añadir una estrategia nueva (p. ej., una futura API oficial).
− Dependencia de comportamiento no documentado de Explorer: riesgo permanente que exige probar cada versión de Windows (incluidas las Insider).

## Resultado de la validación (2026-12-09)
Funciona en los dos monitores. Hallazgo clave: bajo `Progman` solo se muestra contenido de composición; GDI y `UpdateLayeredWindow` no (detalle en RESEARCH §1). Pendiente de probar: reinicio de Explorer y cambio de monitores en caliente.

## Actualización 0.0.2 (2026-12-09)
Si Explorer todavía no está listo (inicio de sesión con *Iniciar con Windows*), el motor reintenta cada 2 s durante 2 minutos antes de rendirse. Sin probar en un inicio de sesión real.
