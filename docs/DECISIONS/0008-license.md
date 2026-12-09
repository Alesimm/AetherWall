# ADR-0008: Licencia del proyecto: MIT

- Estado: **Aceptado**
- Fecha: 2026-12-09

## Contexto
El equipo quiere un proyecto de código abierto, pero en un repositorio **privado** para uso propio y de amigos invitados. Prioridad: simplicidad. Alternativas evaluadas: MIT, Apache-2.0, MPL-2.0 y GPL-3.0 (RESEARCH §9).

## Decisión
**MIT**: la licencia más simple y corta, que no impone nada a los amigos que usen o modifiquen el código y es compatible con todas las dependencias previstas. El titular es "AetherWall contributors".

## Consecuencias
+ Cero fricción para usar, compartir y modificar.
− Permite forks cerrados. Si algún día se publica y se quiere proteger el núcleo, los titulares del copyright pueden relicenciar versiones futuras (p. ej., a MPL-2.0).
