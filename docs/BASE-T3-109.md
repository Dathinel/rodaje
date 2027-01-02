# Base local para T3 · Rodaje 1.0.9

Partir de cb4dd720470a039aea4bfb14f79c4482b32a657d, confirmado mediante ls-remote de origin/main. Rama local codex/base-t3-109. Sala queda fijada en 33f5b6c7. Inicializar el submódulo en esta copia cuando se prepare el entorno de compilación.

## Consolidación

El commit cb4dd720 incorpora las correcciones de guardado, autoguardado, agentes y colaboración del lote anterior. Están presentes ProjectSerializer.SaveIfUnchanged, SaveAcquisitionTimeoutException, los controles SaveTimeoutTests y SaveOnDiskTests y las pruebas AutosaveWriteFailureRecoveryTests y AutosaveCorruptFallbackDotTests. Los parches de los laboratorios anteriores parten de 37d667e0 y deben considerarse históricos. No aplicarlos encima de 1.0.9.

La rama codex/rodaje-linux en 37d667e0 es ancestro de main. La rama claude/depuracion-1.0.9 en 83161123 conserva dos commits sin equivalencia de patch-id en main. Revisar su contenido frente al resultado integrado antes de archivarla. No se han fusionado esos commits. Los nombres y fechas no demuestran equivalencia de parches.

El checkout C:\Programas de uso libre\Rodaje sigue en 50fadb67 con externo/sala modificado. Se conserva íntegro. No se han alterado las ramas previas ni se ha publicado nada.

## Evidencia y límites

DOT-1300-ausencia contiene RED 4/5 y GREEN 6 pases y 3 omitidas Windows para el candidato anterior. CODEX-1300-Core-Linux contiene la cadena de parches de laboratorio y su verificación textual. Los informes posteriores del propietario deben consultarse para resultados de 1.0.9. Las pruebas históricas no certifican este checkout. No se ejecutó compilación ni suite nueva durante esta consolidación.

Para validar en un entorno preparado, ejecutar los filtros SaveOnDiskTests, SaveTimeoutTests, AutosaveRecoveryServiceTests y las pruebas Autosave de Core. Verificar también CollabConvergenceTests y AgentCatalogCorrectionsTests con las dependencias de Sala fijadas. Las pruebas de interfaz y transporte requieren su propio entorno.

## Restos candidatos para revisión posterior

D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\temp-*
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\p2-exacto
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\evidencias-ui\20261229-0830\temp-compilar

Verificar que cada ruta exista y esté libre antes de limpiar. Son candidatos de compilación o prueba. Conservar informes, TRX, capturas, manifiestos, proyectos sintéticos y cambios únicos. No borrar ramas ni laboratorios completos.

## Rutas exactas observadas para revisión
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\temp-base
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\temp-cohorte
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\temp-control
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\temp-control2
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\temp-green
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\temp-green2
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\temp-green3
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\temp-green4
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\temp-offline
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\temp-p2
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\temp-preparar
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\temp-red
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\DOT\p2-exacto
D:\Nexo-IA\Pruebas\Rodaje-Editor-P1-20261229-0525\evidencias-ui\20261229-0830\temp-compilar
