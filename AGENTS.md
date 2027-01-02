# Coordinación de trabajo en Rodaje

Para encargos amplios, planifica y separa tareas independientes. Usa las herramientas nativas de delegación y equipos de T3 cuando estén disponibles. Busca primero recursos y resultados existentes. El líder coordina, revisa evidencias, integra solo cambios verificados y reasigna bloqueos. Evita trabajos duplicados y vigila cuota y espacio en disco.

Reserva modelos de frontera para planificación y validación compleja, y modelos económicos para tareas rutinarias. Deep se limita al rastreo de una copia sanitizada de solo lectura, sin consola, escritura ni secretos. La ejecución queda con los agentes autorizados. Confirma los resultados reales de cada delegación y no afirmes haber delegado sin evidencia. No publiques ni hagas push sin autorización.

## Ramas

Solo hay dos ramas permanentes:

- `main`: releases estables. Solo cambia al publicar una versión validada en `test` y con autorización de Daniel.
- `test`: desarrollo, integración y validación. Todo el trabajo sale de `test` y vuelve a `test`.

Una tarea usa una rama temporal corta (`area/tarea`) creada desde `test`, con su propio worktree si corre a la vez que otras. El líder la une a `test` cuando sus pruebas pasan y la retira en el mismo momento. Nadie deja ramas de respaldo, de revisión ni de agente.

Para retirar una rama o un worktree:

1. Comprobar que no hay cambios sin confirmar, archivos sin seguimiento que valgan, commits propios del submódulo `externo/sala` ni una sesión abierta en esa carpeta.
2. Comprobar que su trabajo está en `test`, en `main` o en la punta de un PR unido.
3. Borrar sin forzar (`git branch -d`, `git worktree remove`). Si Git se niega, se investiga la causa. No se usa `-D` ni `--force` sin autorización de Daniel.
4. Borrar ramas remotas, etiquetas, releases o cualquier cosa que no se pueda recuperar exige autorización de Daniel.

Para publicar: `test` en verde (suite completa, autoprueba del exe AOT y caos), versión y `CHANGELOG.md` al día, autorización de Daniel, PR de `test` a `main` y release desde `main`. Después `test` se pone al día con `main`.
