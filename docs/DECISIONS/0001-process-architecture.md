# ADR-0001: Motor siempre activo + UI bajo demanda + WebHost aislado

- Estado: Propuesto
- Fecha: 2026-12-09

## Contexto
Un fondo de pantalla está activo 24/7. Una UI WinUI 3 cuesta ≈100–150 MB de RAM. El contenido web es la superficie de ataque más grande y la mayor fuente de consumo.

## Decisión
Tres ejecutables: `AetherWall.Engine` (NativeAOT, bandeja, renderizado, pausa), `AetherWall.App` (WinUI 3, se cierra al cerrar la ventana) y `AetherWall.WebHost` (un proceso por fondo web). IPC por named pipe con un DACL por usuario y JSON con source-gen. La biblioteca va en SQLite con WAL, compartida por la UI y el motor.

## Alternativas consideradas
- Proceso único: la RAM de la UI estaría permanente y un fallo de cualquier parte tumbaría los fondos.
- Servicio de Windows: requiere admin y la sesión 0 no puede dibujar en el escritorio del usuario.
- Microservicios o gRPC: complejidad injustificada y peor compatibilidad con AOT.

## Consecuencias
+ Huella mínima cuando la UI está cerrada; aislamiento de fallos; el WebHost se puede terminar para liberar memoria.
− Contratos IPC que versionar; dos modelos de despliegue (AOT y WinUI) en el mismo paquete.
