# ADR-0009: Proveedores de contenido solo con licencia verificable

- Estado: Propuesto
- Fecha: 2026-12-09

## Contexto
Los términos de API de Unsplash y Pexels **prohíben explícitamente las apps de fondos de pantalla**. Ver RESEARCH §7.

## Decisión
Conectores `IContentProvider` que declaran licencia, límites de uso y atribución. Fase inicial: Openverse, Wikimedia Commons y NASA. Pixabay, solo tras revisar sus términos (descarga obligatoria, caché de 24 h, atribución). Wallhaven, solo como conector opcional con la clave del usuario y SFW por defecto, pendiente de revisión legal. Se excluyen Unsplash, Pexels y Steam Workshop. Cada elemento guarda procedencia, autor, licencia SPDX y URL original.

## Consecuencias
Catálogo inicial más pequeño pero legalmente limpio. A medio plazo se propone un catálogo propio curado.
