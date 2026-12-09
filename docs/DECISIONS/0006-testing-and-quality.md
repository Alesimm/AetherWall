# ADR-0006: Pruebas y calidad

- Estado: Propuesto
- Fecha: 2026-12-09

## Decisión
- xUnit v3 para pruebas unitarias y de integración. La lógica (pausa, perfiles, manifiestos, descargas) va en proyectos sin Win32 para que se pueda probar en CI.
- FlaUI (UI Automation) para pruebas funcionales de la UI.
- BenchmarkDotNet + arnés propio de proceso para rendimiento; los benchmarks de GPU son manuales y se documentan.
- `Nullable` y `TreatWarningsAsErrors` en CI, `AnalysisLevel=latest-recommended`, `.editorconfig`, CodeQL, Dependabot y `dotnet list package --vulnerable`.
- Central Package Management + lock files.

## Consecuencias
Los runners de GitHub no tienen GPU ni escritorio interactivo fiable: las pruebas de Platform/Rendering se marcan `[Trait("Category","Interactive")]` y se ejecutan en local antes de cada hito.
