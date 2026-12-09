# TASKS

Leyenda: [ ] pendiente · [~] en curso · [x] hecho y verificado · [!] bloqueado

## Misión 1: Auditoría, investigación y plan maestro
- [x] Diagnóstico del entorno (`docs/ENVIRONMENT.md`)
- [x] Investigación técnica (`docs/RESEARCH.md`)
- [x] Arquitectura, stack, rendimiento, seguridad, compatibilidad, roadmap
- [x] ADR 0001–0009 (propuestos)
- [x] Repositorio git local con estructura inicial
- [x] Licencia decidida: MIT (ADR-0008)
- [x] Enfoque: uso propio y de amigos; prioridad en el ejecutable y una UI simple (M0–M5)

## M0: Fundaciones (tras la aprobación)
- [ ] Instalar el .NET 10 SDK y las VS 2026 Build Tools (C++) — nivel B
- [x] Crear el repo privado `AetherWall` en GitHub y hacer push
- [ ] Solución `AetherWall.slnx`, `Directory.Build.props`, `Directory.Packages.props`, `global.json`
- [ ] Proyectos vacíos según `docs/ARCHITECTURE.md` + test de humo
- [ ] CI: build + test + CodeQL + Dependabot
- [x] Dependabot alerts + security updates activados
- [!] Protección de `main`: no disponible (GitHub Free + repo privado requiere Pro). Mitigación: trabajar en ramas y PR por convención

## M1: Spike de integración con el escritorio
- [ ] Localizador WorkerW, estrategias Legacy y Raised
- [ ] Ventana por monitor + D3D11 swap chain (verificar layered + flip-model)
- [ ] Imagen estática en los 2 monitores
- [ ] Vídeo MF con decodificación por hardware
- [ ] Recuperación tras reiniciar Explorer
- [ ] Mediciones reales en `docs/BENCHMARKS.md` + informe Go/No-Go
