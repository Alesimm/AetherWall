# Estrategia de seguridad

Ver también: `docs/THREAT_MODEL.md` (análisis de amenazas) y `SECURITY.md` en la raíz (cómo reportar vulnerabilidades).

## Principios

- **Mínimo privilegio**: nunca se pide elevación. Instalación por usuario, datos en `%LOCALAPPDATA%` y registro solo en `HKCU`.
- **El contenido descargado es hostil por defecto.**
- **Nada se ejecuta automáticamente**: un fondo web nuevo requiere que el usuario lo apruebe explícitamente, viendo los permisos que solicita.
- **Sin telemetría** salvo decisión explícita futura (nivel B), y en ese caso opcional (*opt-in*).

## Contenido multimedia (imagen y vídeo)

- Lo decodifican componentes del SO (WIC/Media Foundation), que se actualizan con Windows Update.
- Validación previa: tipo real por **firma de bytes** (no por extensión), tamaño máximo, dimensiones máximas (evita bombas de descompresión) y extensión en la lista permitida.
- La decodificación ocurre en el proceso del motor. *Mejora futura evaluable*: decodificar miniaturas de archivos no confiables en un proceso de bajo privilegio (AppContainer).

## Fondos web

| Control | Implementación |
|---|---|
| Aislamiento de proceso | `AetherWall.WebHost.exe` por fondo, con su propia carpeta de datos de usuario de WebView2 (sin compartir cookies ni almacenamiento entre fondos) |
| Origen | `https://<id>.wallpaper.aetherwall.local` (mapeo virtual a carpeta), nunca `file://` |
| Navegación | Toda navegación fuera del origen se cancela. Las ventanas nuevas se deniegan |
| Red | Bloqueada por defecto (`AddWebResourceRequestedFilter` + respuesta 403). Solo se permiten los hosts declarados en `permissions` y aprobados |
| Puente nativo | Sin `AddHostObjectToScript`. Solo `postMessage` con esquema validado y lista de mensajes permitidos |
| APIs sensibles | Permisos de WebView2 (cámara, micrófono, geolocalización, notificaciones, portapapeles) → **denegados** siempre |
| Descargas | Desactivadas (`DownloadStarting` → cancelar) |
| CSP | Se inyecta `Content-Security-Policy` restrictiva en las respuestas del host virtual |
| DevTools | Desactivadas en Release |
| Recursos | El motor vigila la memoria del WebHost y lo termina si supera el límite del perfil |

## Paquetes `.awp`

- Extracción segura: se rechazan rutas absolutas, `..`, enlaces simbólicos y *alternate data streams*. Límite de número de archivos, tamaño total y ratio de compresión (*zip bomb*).
- Se valida el manifiesto con un esquema estricto (campos desconocidos → advertencia; tipos inválidos → rechazo).
- Hash SHA-256 de cada archivo registrado en la biblioteca, que permite detectar manipulaciones.
- Firma opcional (fase posterior): firma Ed25519 de autores o del catálogo oficial.

## Descargas

- Solo HTTPS. Sin redirecciones a HTTP. Lista de hosts permitida por conector.
- Verificación de `Content-Length`, del tipo real y del hash si el proveedor lo publica. Siempre se calcula el SHA-256 local.
- Se escribe en `.partial` y se mueve atómicamente. Cuota de disco configurable.
- Se marca con **Mark-of-the-Web** (`Zone.Identifier`) para que el resto de Windows trate el archivo como descargado.

## Secretos

- Las claves de API del usuario se cifran con **DPAPI** (ámbito usuario). Nunca se guardan en texto plano, logs ni informes de diagnóstico.
- El repositorio tiene escaneo de secretos (GitHub *secret scanning* + push protection cuando esté disponible en el plan).

## IPC

- Pipe con nombre que incluye el SID del usuario y un DACL que solo concede acceso a ese SID. Se rechazan clientes remotos (`PIPE_REJECT_REMOTE_CLIENTS`).
- Todos los mensajes se validan (tamaño máximo, esquema). La UI no puede pedir al motor que ejecute rutas arbitrarias: solo elementos de la biblioteca por id.

## Cadena de suministro

- Central Package Management con versiones fijadas y archivo de bloqueo (`packages.lock.json`).
- Dependabot + `dotnet list package --vulnerable` en CI + CodeQL.
- Las GitHub Actions se fijan por SHA.
- Las releases se firman (Authenticode, cuando haya certificado) y llevan las sumas SHA-256 publicadas.
