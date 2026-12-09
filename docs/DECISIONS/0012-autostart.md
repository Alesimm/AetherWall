# ADR-0012: Inicio con Windows mediante la clave Run del usuario

- Estado: Aceptado
- Fecha: 2026-12-09

## Contexto
Tras reiniciar había que abrir AetherWall a mano para recuperar los fondos. El inicio automático estaba previsto con el instalador (M5), pero se pidió como opción elegible ya en el prototipo portable. Es un cambio de configuración de Windows (nivel B en `AGENTS.md`), aprobado como opción que el usuario activa él mismo.

## Decisión
- Un valor `AetherWall` en `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` con `"<ruta>\AetherWall.exe" --engine`. Arranca el motor, nunca la ventana.
- **Desactivado por defecto.** Solo se escribe cuando el usuario activa el interruptor; al desactivarlo se borra.
- La fuente de verdad es el registro, no `state.json`: el interruptor muestra lo que Windows hará de verdad. Se respeta la marca de "deshabilitado" que deja el Administrador de tareas en `Explorer\StartupApproved\Run`; activar la opción desde la app la quita.
- Al abrir la app, si la entrada existe y apunta a otra ruta (el `.exe` portable se movió), se corrige.
- El motor reintenta engancharse al escritorio cada 2 s durante 2 minutos, porque al iniciar sesión Explorer puede no estar listo.

## Alternativas consideradas
- **Tarea programada**: permite retrasos y condiciones, pero es más opaca para el usuario y más difícil de limpiar.
- **Acceso directo en la carpeta Inicio**: equivalente, pero obliga a crear un `.lnk` por COM.
- **Servicio de Windows**: exige administrador y no puede dibujar en el escritorio del usuario.

## Consecuencias
+ Sin administrador, visible y reversible desde Windows, y se quita con un clic.
− Con el `.exe` portable, mover el archivo rompe el inicio hasta que se abra la app una vez.
− Con el ejecutable de un solo archivo, el primer arranque de cada versión tarda más porque se desempaqueta.
− **Sin probar en un inicio de sesión real**: está probado que el valor se escribe y se borra (pruebas automáticas y a través de la interfaz) y que esa misma línea de órdenes levanta los fondos, pero no se ha reiniciado el equipo.
