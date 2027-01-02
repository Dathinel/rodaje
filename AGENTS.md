# Coordinación de trabajo en Rodaje

Para encargos amplios, planifica y separa tareas independientes. Usa las herramientas nativas de delegación y equipos de T3 cuando estén disponibles. Busca primero recursos y resultados existentes. El líder coordina, revisa evidencias, integra solo cambios verificados y reasigna bloqueos. Evita trabajos duplicados y vigila cuota y espacio en disco.

Reserva modelos de frontera para planificación y validación compleja, y modelos económicos para tareas rutinarias. Cualquier modelo disponible en T3, también los de DeepSeek («Deep»), puede leer, editar, ejecutar pruebas y corregir dentro del proyecto con los permisos normales de T3 (decisión de Daniel, 1-ene-2027; sustituye a la que limitaba Deep a rastrear una copia de solo lectura). Confirma los resultados reales de cada delegación y no afirmes haber delegado sin evidencia.

Límites para todos los agentes:

- No exponer secretos (claves, tokens, `.env`, credenciales) ni ponerlos en un encargo.
- No activar «Extra Usage» ni gastar dinero o saldo de pago por uso sin aprobación de Daniel. Si un plan se queda sin cuota, se usa otro modelo ya incluido o gratuito y se dice.
- No publicar ni hacer push sin autorización. Única excepción: llevar `test` a `main` en `Dathinel/rodaje` con las pruebas verificadas (ver «De `test` a `main`»).

## Selección de modelos y coste en T3 (verificado 2027-01-01)

Antes de delegar, consulta el catálogo real de T3 por equipo y el uso de cada proveedor. El identificador completo proveedor/modelo, no el nombre comercial, determina qué cuota se consume. Usa primero modelos con capacidad y coste marginal cero; reserva frontera para planificación, decisiones difíciles y auditoría. Deep y los demás pueden implementar y probar según las reglas del proyecto.

- OpenCode Console gratuito (IDs vistos en Bestia y precio cero confirmado en la documentación oficial): `opencode/deepseek-v4.1-flash-free`, `opencode/hy4-flash-free`, `opencode/mimo-v2.6-flash-free`, `opencode/muse-ember-1.1-free`, `opencode/nemotron-3.5-lightning-free`, `opencode/nemotron-3.5-super-vl-free`, `opencode/flint-v1.1-free`, `opencode/crux-alpha-free`, `opencode/iceman-free` y `opencode/big-pickle`. Son promociones sujetas a disponibilidad y límites, independientes del cupo Go; revisa precio y catálogo antes de usarlas. Preferir DeepSeek Free para código y Nemotron Super VL Free para visión cuando la capacidad esté disponible. Los términos de retención/entrenamiento varían: enviar solo código público o material autorizado, sin datos privados ni secretos.
- OpenCode Go (`opencode-go/*`): plan incluido de pago mensual; DeepSeek normal/Fast, GLM, Kimi, Qwen, MiniMax, Luna, Haiku, etc. comparten límites del plan. Agotado Go no significa agotado todo OpenCode. Fast consume más cuota; preferir normal para lotes. No activar Use balance / Extra Usage.
- OpenCode Console sin sufijo Free: puede facturar por tokens aunque el mismo modelo exista en Go o NVIDIA. No usar crédito de pago por uso sin autorización.
- NVIDIA (`nvidia/*`): catálogo local incluye `nvidia/z-ai/glm-5.3-flash`, `nvidia/moonshotai/kimi-k3.1-pro`, `nvidia/qwen/qwen4-35b-a3b`, `nvidia/minimaxai/minimax-m3.1-flash`, `nvidia/nvidia/nemotron-3.5-super-vl-120b-a12b`. Son candidatos del endpoint de desarrollo gratuito si la cuenta conserva acceso y cuota; no asumir acceso ilimitado ni que todos los endpoints son gratuitos. Verificar el endpoint y sus términos.
- Gemini API (`google/*`): comprobar nivel y facturación del proyecto de AI Studio, y cuota gratuita por modelo; no confundir API directa con Antigravity o con Gemini en Go. Usar únicamente el nivel gratuito confirmado o créditos ya autorizados.
- Codex/ChatGPT, Claude, Antigravity, Copilot y Kiro: usar la cuenta y quota incluidas que T3 tiene conectadas; comprobar modelos disponibles y ventanas de uso. Luna en razonamiento bajo para tareas rutinarias; modelos frontera para el líder cuando el encargo lo justifique. No confundir el catálogo con disponibilidad efectiva.
- Al recibir 429/quota agotada, registrar proveedor/modelo y ventana de recuperación, reasignar a otro proveedor legítimamente disponible, no insistir en bucle. Mantener contexto mediante diffs, casos de prueba y handoff corto. No crear cuentas adicionales para eludir límites. No abrir tareas duplicadas; el líder elige equipo y modelo y verifica que el resultado se produjo.
- Fuentes vivas: https://opencode.ai/docs/console/models (precio y privacidad), https://opencode.ai/docs/console/go (cuotas y Use balance), https://build.nvidia.com/explore (NVIDIA) y https://ai.google.dev/gemini-api/docs/pricing (Gemini). Consultar catálogo local con `opencode models` o herramientas T3, sin lanzar inferencia para averiguar precios.

### Familias distintas para revisar

Daniel usa varias IA para tener enfoques distintos (1-ene-2027): los modelos de una misma familia tienden a pasar por alto los mismos errores.

- La familia la da el modelo, no la aplicación ni el proveedor. Kiro puede ejecutar Claude Sonnet, y Antigravity ofrece Gemini y también Claude: otro Claude no cuenta como segunda opinión para el trabajo de Claude. Mira el identificador completo del modelo antes de delegar.
- Lo delicado (guardado, borrado de archivos, concurrencia, seguridad, exportación) lo revisa un modelo de otra familia que la de quien lo escribió y la de quien lo integra. También cuentan los retoques del líder.
- El encargo de revisión no incluye la conclusión del líder. Pide archivo y línea, la secuencia que provoca el fallo, la prueba que fallaría y si está confirmado o es probable.
- Un hallazgo se comprueba antes de arreglarlo, y la revisión no sustituye a las pruebas.
- Si no queda otra familia con cuota, se dice; no se presenta como independiente una revisión de la misma familia.

## Ramas

Solo hay dos ramas permanentes:

- `main`: releases estables. Solo cambia al llevarle un `test` con las pruebas verificadas, nunca con un commit directo.
- `test`: desarrollo, integración y validación. Todo el trabajo sale de `test` y vuelve a `test`.

Una tarea usa una rama temporal corta (`area/tarea`) creada desde `test`, con su propio worktree si corre a la vez que otras. El líder la une a `test` cuando sus pruebas pasan y la retira en el mismo momento. Nadie deja ramas de respaldo, de revisión ni de agente.

Para retirar una rama o un worktree:

1. Comprobar que no hay cambios sin confirmar, archivos sin seguimiento que valgan, commits propios del submódulo `externo/sala` ni una sesión abierta en esa carpeta.
2. Comprobar que su trabajo está en `test`, en `main` o en la punta de un PR unido.
3. Borrar sin forzar (`git branch -d`, `git worktree remove`). Si Git se niega, se investiga la causa. No se usa `-D` ni `--force` sin autorización de Daniel.
4. Borrar ramas remotas, etiquetas, releases o cualquier cosa que no se pueda recuperar exige autorización de Daniel.

### De `test` a `main`

Daniel autoriza llevar `test` a `main` sin pedirle aprobación cada vez (1-ene-2027), con estas condiciones:

- Solo en el repositorio propio `Dathinel/rodaje`. No vale para `.proceso`, Sala, los módulos, el catálogo, los complementos ni ningún otro repositorio.
- Solo con pruebas verificadas sobre el mismo commit que se sube: suite completa, autoprueba del exe AOT, caos y la CI del PR en verde. Un cambio sin probar, una prueba en rojo sin explicar o una comprobación omitida lo impiden.
- Con `CHANGELOG.md` al día y por un PR de `test` a `main`, sin saltarse protecciones ni forzar. Después `test` se pone al día con `main`.

Lo hace el líder, no un agente delegado. Todo lo demás sigue necesitando autorización: crear la etiqueta y la release con sus instaladores, firmar o publicar el catálogo y borrar ramas, etiquetas o releases remotas.
