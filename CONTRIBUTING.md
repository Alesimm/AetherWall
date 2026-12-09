# Contribuir a AetherWall

El proyecto es privado durante el desarrollo; estas pautas preparan su apertura.

1. Lee `docs/ARCHITECTURE.md` y `AGENTS.md` (contiene las reglas técnicas no negociables).
2. Crea una rama `feat/…` o `fix/…` desde `main`.
3. Commits con [Conventional Commits](https://www.conventionalcommits.org/).
4. Antes del PR: `dotnet build` sin warnings, `dotnet test` en verde, documentación y `CHANGELOG.md` actualizados.
5. Si tocas el rendimiento, adjunta mediciones antes y después (`docs/PERFORMANCE.md`).
6. Si tocas `Platform`, confirma en el PR que no se usan técnicas prohibidas (`docs/GAMING_COMPATIBILITY.md`).
7. Las decisiones arquitectónicas requieren un ADR.

Al contribuir aceptas el [Código de conducta](CODE_OF_CONDUCT.md).
