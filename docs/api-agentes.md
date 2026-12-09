# API para agentes (v1)

Rodaje se puede manejar con órdenes, sin tocar la pantalla. Las órdenes pasan por los mismos comandos con deshacer que usa la interfaz: lo que hace un agente se ve en el historial («Agente · …») y se deshace con Ctrl+Z. La decisión es [D-068](decisiones.md); la conexión para cada agente se explica en `guia/agentes.md`.

`apiVersion`: **1**. Una orden nueva o un argumento opcional nuevo no cambian la versión; quitar o cambiar el sentido de algo, sí.

## Formas de entrar

| Forma | Para qué |
|---|---|
| `Rodaje.exe --guion archivo.jsonl` | Pruebas: corre un guion de fondo y sale. Exige `RODAJE_DATOS`. |
| `Rodaje.exe --cli` | Una orden o un lote, con salida JSON. Con un Rodaje abierto y la puerta activa, los cambios se ven en vivo. |
| `Rodaje.exe --mcp` | Servidor MCP por stdio. |

La puerta de la app abierta es una tubería con nombre que solo existe si se activa en Preferencias. Está apagada por defecto.

## Reglas comunes

- Los tiempos son segundos (número) en el tiempo de la secuencia y se ajustan al cuadro más cercano.
- Todo se nombra por id (`clip-…`, `media-…`, `track-…`). Ninguna orden usa la selección ni el cursor.
- Toda ruta debe caer en una carpeta autorizada (Preferencias, o `--carpeta` de fondo); si no, `fuera-de-carpeta`.
- `simular: true` aplica la orden sobre una copia del proyecto y devuelve `descripcion` y el número de clips y la duración `antes` y `despues`, sin tocar nada ni dar ids. Solo vale para las órdenes de edición.
- Las ediciones aparecen en el historial como «Agente · …». Las acciones que dejan un paso (importar, quitar un medio) aparecen con su nombre de siempre, pero `deshacer` también las alcanza.
- Una carpeta autorizada no vale a través de enlaces ni uniones, y eso incluye los archivos «a petición» de OneDrive o Dropbox que aún no se bajaron.
- Quitar un medio y escribir sobre un archivo que ya existe (`exportar`, `proyecto.guardar`) piden confirmación. Con la app abierta decide siempre la persona, en un diálogo, y `confirmar` no cuenta; de fondo hay que mandar `confirmar: true` en esa llamada.
- Cada llamada queda en `<datos>\agentes\registro.jsonl`.

## Órdenes

Clases: **consulta** (no cambia nada), **edición** (un paso del historial, admite `simular`), **acción** (archivos o historial).

| Orden | Clase | Argumentos | Devuelve |
|---|---|---|---|
| `estado` | consulta | — | `proyecto` (nombre, ruta, modificado), `secuencia` (id, ancho, alto, fps, duración), `puedeDeshacer`, `puedeRehacer`, `ocupado`, `apiVersion` |
| `secuencia` | consulta | — | `pistas[]` con `id`, `tipo`, `clips[]` (`id`, `medio`, `inicio`, `fin`, `efectos[]`) y `transiciones[]`; `medios[]` (`id`, `ruta`, `duracion`) |
| `ordenes` | consulta | — | Este catálogo: `nombre`, `clase`, `resumen`, `argumentos` |
| `proyecto.nuevo` | acción | `nombre?` | `proyecto` |
| `proyecto.abrir` | acción | `ruta` | `proyecto` |
| `proyecto.guardar` | acción | `ruta?` (obligatoria si el proyecto no tiene archivo) | `ruta` |
| `medios.importar` | acción | `rutas[]` | `medios[]` (`id`, `ruta`, `duracion`), `omitidos[]` |
| `medios.quitar` | acción, confirma | `medio` | — |
| `clip.anadir` | edición | `medio`, `entrada?`, `salida?` (segundos del origen) | `creados[]` |
| `clip.cortar` | edición | `clip`, `t` | `creados[]` (la mitad derecha) |
| `clip.recortar` | edición | `clip`, `inicio?`, `fin?` (al menos uno) | — |
| `clip.mover` | edición | `clip`, `t`, `pista?` | — |
| `clip.borrar` | edición | `clips[]`, `ripple` (obligatorio: `true` cierra el hueco) | — |
| `transicion.poner` | edición | `clip` (al final de ese clip), `duracion?`, `tipo?` | `creados[]` |
| `efecto.anadir` | edición | `clip`, `efecto` (tipo del registro) | `creados[]` |
| `efecto.parametro` | edición | `clip`, `efecto` (id), `parametro`, `valor`, `t?` (con `t` pone un keyframe) | — |
| `titulo.insertar` | edición | `texto`, `t`, `duracion`, `estilo?` (el mismo JSON que `TextStyle` en el `.rodaje`) | `creados[]` |
| `exportar` | acción, confirma si existe | `ruta`, `codec?` (`h264`, `hevc`, `av1`, `vp9`, `prores`, `dnxhr`, `cineform`), `ancho?`, `alto?`, `entrada?`, `salida?` | `ruta`, `cuadros`, `duracion` |
| `deshacer` | acción | — | `descripcion` (solo deshace pasos del agente) |
| `rehacer` | acción | — | `descripcion` |

Toda orden de edición devuelve además `descripcion` (el texto del historial).

## Errores

Cada error lleva un código estable y un mensaje para personas.

| Código | Cuándo |
|---|---|
| `sin-autenticar` | Falta `autenticar` o el token no vale. La conexión se cierra. |
| `orden-desconocida` | La orden no está en el catálogo. |
| `argumentos` | Falta un argumento, sobra uno o tiene mal tipo; o un id no existe. |
| `no-se-pudo` | La orden no es posible (el mensaje dice por qué) o la persona no dio permiso. No cambió nada. |
| `ocupado` | Hay un gesto de la persona o una operación de archivo en curso. No cambió nada; se puede reintentar. |
| `en-sala` | Hay una sala de colaboración: la puerta no escribe. |
| `proyecto-cambiado` | El proyecto abierto ya no es el que vio el agente. Hay que volver a pedir `estado`. |
| `fuera-de-carpeta` | La ruta no está en una carpeta autorizada. |
| `requiere-confirmacion` | De fondo: borra medios o sobrescribe un archivo; repetir con `confirmar: true`. |
| `no-simulable` | `simular` en una orden que no es de edición. |
| `tiempo-agotado` | La app no llegó a empezar la orden a tiempo. No cambió nada. |
| `no-disponible` | El modo no existe en este sistema. |
| `interno` | Fallo inesperado. Si la edición llegó a aplicarse, el resultado lo dice con `aplicado: true`. |

## Guiones

Un guion es un archivo JSONL: una orden por línea, en orden. Líneas vacías y las que empiezan por `#` se saltan.

```jsonl
{"orden": "proyecto.nuevo", "args": {"nombre": "corte"}}
{"orden": "medios.importar", "args": {"rutas": ["$MEDIOS/clip-prueba.mp4"]}, "como": "m"}
{"orden": "clip.anadir", "args": {"medio": "$m"}, "como": "a"}
{"orden": "clip.cortar", "args": {"clip": "$a", "t": 1.0}, "como": "b"}
{"orden": "exportar", "args": {"ruta": "$SALIDA/corte.mp4", "codec": "h264"}}
{"espera": {"clips": 2, "duracion": 2.0}}
```

- `"como": "x"` guarda el primer id que devuelve la orden (`creados[0]` o `medios[0].id`); `"$x"` lo cita después.
- `$MEDIOS` y `$SALIDA` son las carpetas de medios de prueba y de resultados de esa corrida; las dos están autorizadas.
- `"falla": "codigo"` en una línea dice que esa orden debe fallar con ese código.
- `"espera": {…}` comprueba el estado: `clips`, `duracion`, `pistas`, `transiciones`, `efectos`.
- El guion termina con código 0 si todas las líneas hicieron lo esperado, 1 si alguna no, 2 si saltó una excepción. Al acabar escribe `guion.txt` (una línea por paso) y `estado-final.json` (la respuesta de `secuencia` con los ids normalizados por orden de aparición) en `RODAJE_DATOS`.

## Protocolo de la puerta

La puerta usa el marco del [protocolo de módulos](protocolo-modulos.md) con los papeles invertidos: la app atiende y el agente llama. El nombre de la tubería y el token están en `<datos>\agentes\puerta-<pid>.json`, que solo puede leer el usuario y se borra al cerrar.

| Función | Parámetros | |
|---|---|---|
| `autenticar` | `token` | La primera, en 3 s. Hay que esperar su respuesta antes de llamar a otra. |
| `ordenes` | — | El catálogo. |
| `consultar` | `que`, `args?` | Una consulta. |
| `ejecutar` | `orden`, `args?`, `simular?`, `confirmar?` | Una edición o una acción. |
