# Rodaje

Editor de video nativo para Windows (.NET 10, Native AOT, WinUI 3), versión 1.0.9 (publicada el 30-dic-2026). Repositorio público `Dathinel/rodaje`, GPLv3 con términos adicionales de atribución y permiso para complementos (D-032); marca en `TRADEMARK.md`. Lo abierto está en `docs/pendientes.md`. Las notas de trabajo, los informes y los relevos entre agentes van en `.proceso\` (privado e ignorado, si está clonado), nunca aquí.

## Cómo se trabaja aquí

- **.NET:** siempre con `build\dotnet-local.cmd <args>` (SDK 10.0.403 en `.entorno\dotnet`, FFmpeg LGPL 9.0.2 en `.entorno\ffmpeg`; los dos con `build\preparar-entorno.ps1`, con huellas fijadas). `RODAJE_ENTORNO` apunta a otro `.entorno`, por ejemplo desde un worktree.
- **`Rodaje.bat`:** publica con AOT en `dist\Rodaje\` si cambió `src\` y abre la app (`build\app.ps1`; `-Medir N`, `-Autoprueba`, `-SoloPublicar`). Detalle en `docs/arranque-y-distribucion.md`.
- **Autoprueba y medidas de fondo:** `--autoprueba`, `--medir` y `--arranque` no se ven ni toman el foco; `--visible` las muestra (`docs/variables-entorno.md`).
- **`Probar.bat`:** pruebas (`cobertura`, `aot`, `aceptacion`, `preparar-entorno`). Las largas y de hardware solo con `RODAJE_PRUEBAS_LARGAS=1`. Variables en `docs/variables-entorno.md`.
- **Versión y publicación:** la versión única está en `Directory.Build.props`; `build\distribuir.ps1` arma instalador, zip y notas (`build\instalador\notas-version.md`) y `build\publicar-release.ps1` los sube. Antes de publicar, `docs/legal/pendientes-legales.md`.
- **Estructura:** `src/` (capas), `modules/` (módulos de IA), `tests/` (pruebas y bibliotecas de apoyo), `build/` (scripts), `docs/` (índice en `docs/README.md`; lo legal en `docs/legal/`, las fases de Linux en `docs/linux-y-mac/`), `schema/` (esquemas del `.rodaje`). Carpetas e identificadores en inglés (D-011); `.md`, mensajes y scripts que se ejecutan a mano, en español.
- **Atribución:** el aviso del término 1 de `LICENSE` y `src/Rodaje.App/Services/UpstreamAttribution.cs` deben coincidir literalmente (lo comprueba `UpstreamAttributionTests`).
- **Ramas:** solo `main` (releases) y `test` (desarrollo y validación) son permanentes; reglas en `AGENTS.md`. Los worktrees temporales salen de `test` y se unen a `test` con `git merge`, un commit por tarea.
- **Espacios de nombres en las pruebas:** `Rodaje.X.Tests.Timing` tapa a `Rodaje.Core.Timing`: nombre completo o `using`.
- **Complementos:** contenido en `Dathinel/rodaje-transiciones`, `-filtros`, `-fuentes`, `-titulos`, `-zonas`, `-camaras`, `-sonidos`, `-preajustes-pro` y `-360` (CC0/OFL); módulos en `Dathinel/modulo-*` (GPLv3, `build\empaquetar-modulo.ps1`); x264/x265 en `Dathinel/rodaje-codificadores-gpl` (GPL, `build\armar-codificadores-gpl.ps1`, D-034); descarga firmada desde `Dathinel/rodaje-catalogo` (release `v10`; `docs/descarga.md`). Un índice nuevo parte siempre del catálogo vigente, nunca solo de `distribuir.ps1 -SoloIndice`.
- **Decisiones:** `docs/decisiones.md` (D-001 a D-069). Un cambio de fondo que contradiga una decisión vigente se registra como decisión nueva.
- **Agentes:** el reparto, las revisiones y qué se puede publicar sin preguntar están en `AGENTS.md` (D-069).
- **Lo terminado sale de las listas:** al cerrar un punto se quita de `docs/pendientes.md` y entra en `CHANGELOG.md`; las ramas, worktrees y archivos temporales se retiran en ese momento. Este archivo no lleva historial: para eso están `CHANGELOG.md` y Git.

## Linux y macOS

`src/Rodaje.App.Desktop` compila el mismo código con Uno (`*.Windows.cs` y `*.Desktop.cs` para lo que cambia). En Linux arranca y pasa la autoprueba en la CI (`build/app-linux.sh`), pero no se ha publicado: faltan las fases 9 (GPU de punta a punta) y 10 (AppImage). macOS está aparcado, porque exige registro de Apple. Detalle en `docs/linux-y-mac/`.

@AGENTS.md
