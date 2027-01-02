# Coordinación de trabajo en Rodaje

Para encargos amplios, planifica y separa tareas independientes. Usa las herramientas nativas de delegación y equipos de T3 cuando estén disponibles. Busca primero recursos y resultados existentes. El líder coordina, revisa evidencias, integra solo cambios verificados y reasigna bloqueos. Evita trabajos duplicados y vigila cuota y espacio en disco.

Reserva modelos de frontera para planificación y validación compleja, y modelos económicos para tareas rutinarias. Cualquier modelo disponible en T3, también los de DeepSeek («Deep»), puede leer, editar, ejecutar pruebas y corregir dentro del proyecto con los permisos normales de T3 (decisión de Daniel, 1-ene-2027; sustituye a la que limitaba Deep a rastrear una copia de solo lectura). Confirma los resultados reales de cada delegación y no afirmes haber delegado sin evidencia.

Límites para todos los agentes:

- No exponer secretos (claves, tokens, `.env`, credenciales) ni ponerlos en un encargo.
- No activar «Extra Usage» ni gastar dinero o saldo de pago por uso sin aprobación de Daniel. Si un plan se queda sin cuota, se usa otro modelo ya incluido o gratuito y se dice.
- No publicar ni hacer push sin autorización. Única excepción: llevar `test` a `main` en `Dathinel/rodaje` con las pruebas verificadas (ver «De `test` a `main`»).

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
