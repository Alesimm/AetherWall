# Modelo de amenazas (STRIDE, versión inicial)

## Activos
1. Integridad del equipo del usuario (no ejecutar código malicioso).
2. Privacidad (archivos personales, claves de API, historial de uso).
3. Disponibilidad del escritorio (un fondo no debe bloquear ni degradar el sistema).
4. Integridad de las actualizaciones de AetherWall.

## Fronteras de confianza
- **TB1**: Internet ↔ conectores de contenido / gestor de descargas.
- **TB2**: archivos de fondo (paquetes) ↔ motor y WebHost.
- **TB3**: contenido web en WebView2 ↔ el resto del sistema.
- **TB4**: UI ↔ motor (IPC local).
- **TB5**: servidor de actualizaciones ↔ instalador.

## Amenazas y mitigaciones

| # | STRIDE | Amenaza | Mitigación | Estado |
|---|---|---|---|---|
| T1 | Elevation | Un fondo web escapa del sandbox de Chromium | Proceso aislado, WebView2 Evergreen actualizado, sin host objects, permisos denegados | Diseñado |
| T2 | Info disclosure | Un fondo web exfiltra datos (fingerprinting, entrada del teclado) | Red bloqueada por defecto, sin acceso a archivos fuera de su carpeta, sin foco de teclado (la ventana no es activable) | Diseñado |
| T3 | Tampering | Un paquete con *path traversal* sobrescribe archivos | Extracción segura (`ARCHITECTURE`, `SECURITY`) | Diseñado |
| T4 | DoS | Bomba de descompresión, imagen gigante o vídeo malformado | Límites de tamaño, dimensiones y ratio; vigilancia de memoria; reinicio del renderizador | Diseñado |
| T5 | DoS | Un fondo web que consume 100 % de la GPU | Límite de FPS, vigilancia de recursos y terminación del WebHost | Diseñado |
| T6 | Spoofing | Otro proceso local se conecta al pipe y controla el motor | DACL por SID, `REJECT_REMOTE_CLIENTS`, validación de mensajes | Diseñado |
| T7 | Tampering | Actualización maliciosa (MITM / cuenta comprometida) | HTTPS + firma de paquetes Velopack + Authenticode + 2FA en GitHub | Pendiente (certificado) |
| T8 | Info disclosure | Fuga de claves de API en logs o diagnósticos | DPAPI, redacción en el logger, revisión del informe de diagnóstico antes de compartirlo | Diseñado |
| T9 | Repudiation/legal | Contenido descargado sin licencia válida | Conectores solo de fuentes autorizadas; licencia y procedencia guardadas por elemento | Diseñado |
| T10 | Tampering | Vulnerabilidad en un códec del SO explotada mediante un archivo | Actualizaciones del SO; fase futura: decodificación de miniaturas en AppContainer | Riesgo aceptado (MVP) |
| T11 | DoS | Cambios de Explorer rompen la integración y dejan el escritorio negro | Detección de fallo y restauración del fondo nativo; vigilancia de `TaskbarCreated` | Diseñado |
| T12 | Elevation | Plugin de terceros malicioso | Plugins fuera de proceso, con permisos y firma (fase futura) | Futuro |

Este modelo se revisa en cada hito que añade una superficie nueva (web, descargas, plugins).
