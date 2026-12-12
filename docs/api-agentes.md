# API para agentes (v1)

Rodaje se puede manejar con órdenes, sin tocar la pantalla. Las órdenes pasan por los mismos comandos con deshacer que usa la interfaz: lo que hace un agente se ve en el historial («Agente · …») y se deshace con Ctrl+Z. La decisión es [D-068](decisiones.md); la guía de conexión para cada agente (`guia/agentes.md`) llega con `--mcp`.

`apiVersion`: **1**. Una orden nueva o un argumento opcional nuevo no cambian la versión; quitar o cambiar el sentido de algo, sí.

## Formas de entrar

| Forma | Para qué |
|---|---|
| `Rodaje.exe --guion archivo.jsonl` | Pruebas: corre un guion de fondo y sale. Exige `RODAJE_DATOS`. |
| `Rodaje.exe --cli` | Una orden o un lote, con salida JSON. Con un Rodaje abierto y la puerta activa, los cambios se ven en vivo. |
| `Rodaje.exe --mcp` | **Todavía no existe.** Servidor MCP por stdio. |

La puerta de la app abierta es una tubería con nombre que solo existe si se activa en Preferencias. Está apagada por defecto.

## Reglas comunes

- Los tiempos son segundos (número) en el tiempo de la secuencia y se ajustan al cuadro más cercano, también `entrada` y `salida` de `clip.anadir`, que son tiempos del origen: deben delimitar un tramo dentro del medio, y una `salida` que al ajustarse pase de su duración por menos de un cuadro se recorta a ella.
- Todo se nombra por id (`clip-…`, `media-…`, `track-…`). Ninguna orden usa la selección ni el cursor.
- Las rutas de entrada y salida deben caer en una carpeta autorizada (Preferencias; de fondo, las de `--carpeta` cuando existan `--cli` y `--mcp`); si no, `fuera-de-carpeta`. Las rutas que solo se muestran se devuelven enteras si están autorizadas; en caso contrario, `ruta` es `null` y `nombre` contiene solo el nombre del archivo. Consultar nunca falla por una ruta oculta. `proyecto.abrir` comprueba también las rutas internas del proyecto; `exportar` solo comprueba la salida y usa los medios del proyecto abierto.
- El agente trabaja sobre el proyecto que está abierto, también si lo abrió la persona con medios de fuera de las carpetas autorizadas: puede editarlo y exportarlo (el contenido sale en el video; las rutas, no). Guardarlo como otro archivo sí exige que todos sus medios estén en carpetas autorizadas.
- `simular: true` aplica la orden sobre una copia del proyecto y devuelve `descripcion` y el número de clips y la duración `antes` y `despues`, sin tocar nada ni dar ids. Solo vale para las órdenes de edición.
- Las ediciones aparecen en el historial como «Agente · …». Las acciones que dejan un paso (importar, quitar un medio) aparecen con su nombre de siempre, pero `deshacer` también las alcanza.
- Una carpeta autorizada no vale a través de enlaces ni uniones, y eso incluye los archivos «a petición» de OneDrive o Dropbox que aún no se bajaron.
- Quitar un medio y escribir sobre un archivo que ya existe (`exportar`, `proyecto.guardar`) piden confirmación; guardar en el archivo del proyecto abierto no la pide. Con la app abierta decide siempre la persona, en un diálogo, y `confirmar` no cuenta; de fondo hay que mandar `confirmar: true` en esa llamada.
- Cada llamada queda en `<datos>\agentes\registro.jsonl`.

## Órdenes

Clases: **consulta** (no cambia nada), **edición** (un paso del historial, admite `simular`), **acción** (archivos o historial).

| Orden | Clase | Argumentos | Devuelve |
|---|---|---|---|
| `estado` | consulta | — | `proyecto` (`nombre` del proyecto, o del archivo si la ruta está oculta; `ruta`, `modificado`), `secuencia` (id, ancho, alto, fps, duración), `puedeDeshacer`, `puedeRehacer`, `ocupado`, `apiVersion` |
| `secuencia` | consulta | — | `pistas[]` con `id`, `tipo`, `clips[]` (`id`, `medio`, `inicio`, `fin`, `efectos[]`) y `transiciones[]`; `medios[]` (`id`, `ruta`, `nombre` si la ruta está oculta, `duracion`) |
| `ordenes` | consulta | — | Este catálogo: `nombre`, `clase`, `resumen`, `argumentos` |
| `efectos` | consulta | — | Efectos y transiciones: `tipo`, `transicion` y `parametros` (`nombre`, `defecto`, `minimo`, `maximo`, `animable`; un límite abierto va como `null`) |
| `proyecto.nuevo` | acción | `nombre?` | `proyecto` |
| `proyecto.abrir` | acción | `ruta` | `proyecto` |
| `proyecto.guardar` | acción | `ruta?` (obligatoria si el proyecto no tiene archivo) | `ruta`, `nombre` si la ruta está oculta |
| `medios.importar` | acción | `rutas[]` | `medios[]` (`id`, `ruta`, `nombre` si la ruta está oculta, `duracion`), `omitidos[]` (`ruta`, `nombre` si la ruta está oculta, `motivo`) |
| `medios.quitar` | acción, confirma | `medio` | — |
| `clip.anadir` | edición | `medio`, `entrada?`, `salida?` (segundos del origen; `salida` no pasa de la duración del medio) | `creados[]` |
| `clip.cortar` | edición | `clip`, `t` | `creados[]` (la mitad derecha) |
| `clip.recortar` | edición | `clip`, `inicio?`, `fin?` (al menos uno) | — |
| `clip.mover` | edición | `clip`, `t`, `pista?` | — |
| `clip.borrar` | edición | `clips[]` (no vacío, sin repetidos), `ripple` (obligatorio: `true` cierra el hueco) | — |
| `transicion.poner` | edición | `clip` (corte sin hueco al final de ese clip), `duracion?` (al menos un cuadro), `tipo?` (también actualizan una transición existente) | `creados[]` (transición creada o actualizada) |
| `efecto.anadir` | edición | `clip`, `efecto` (tipo del registro) | `creados[]` |
| `efecto.parametro` | edición | `clip`, `efecto` (id), `parametro`, `valor` (acotado a los límites del parámetro), `t?` (con `t` pone un keyframe; sin `t`, si ya está animado, lo pone al inicio del clip) | — |
| `titulo.insertar` | edición | `texto`, `t`, `duracion`, `estilo?` (el mismo JSON que `TextStyle` en el `.rodaje`) | `creados[]` |
| `exportar` | acción, confirma si existe | `ruta`, `codec?` (`h264`, `hevc`, `av1`, `vp9`, `prores`, `dnxhr`, `cineform`), `ancho?`, `alto?` (pares, de 16 a 16384), `entrada?`, `salida?`, `esperar?` (booleano, por defecto `true`) | `ruta`, `nombre` si la ruta está oculta; `cuadros`, `duracion` al esperar, o `trabajo` |
| `trabajo.estado` | consulta | `id` | `trabajo`, `estado`, `progreso`, `ruta`, `nombre` si la ruta está oculta; `cuadros`, `duracion` si terminó; `mensaje` si falló |
| `trabajos` | consulta | — | `trabajos[]`, con los mismos campos de `trabajo.estado`, en orden de creación |
| `trabajo.cancelar` | acción | `id` | El estado del trabajo cancelado |
| `deshacer` | acción | — | `descripcion` (solo deshace pasos del agente) |
| `rehacer` | acción | — | `descripcion` |

`transicion.poner` devuelve `no-se-pudo` si no hay un corte sin hueco después del clip o si la transición ya tiene los valores pedidos; no deja un paso vacío en el historial. `medios.importar` devuelve `no-se-pudo` si no hay medios importados ni omitidos. `exportar` devuelve `no-se-pudo` si la secuencia está vacía.

Toda orden de edición devuelve además `descripcion` (el texto del historial).

## Trabajos

`exportar` con `esperar: false` valida los mismos argumentos, permisos de salida y confirmaciones, arranca la exportación y devuelve enseguida `trabajo` (`t1`, `t2`… por proceso) y la ruta como siempre. Usa una copia del proyecto: las ediciones posteriores no la alteran ni queda la sesión ocupada. Sin `esperar`, o con `true`, espera al archivo verificado y conserva la respuesta habitual. `simular` sigue devolviendo `no-simulable`, sin crear trabajo.

`trabajo.estado {id}` devuelve `estado` (`en-curso`, `terminado`, `fallido` o `cancelado`) y `progreso` de 0 a 1. Al terminar añade `cuadros` y `duracion`; si falla, un `mensaje` genérico, con el detalle solo en la auditoría. `trabajos` enumera los trabajos en orden de creación; se conservan hasta 20 acabados y se olvidan los más viejos.

Solo se admite una exportación en curso: otra llamada a `exportar`, con o sin espera, devuelve `ocupado`. `trabajo.cancelar {id}` cancela el trabajo en curso y devuelve su estado; si ya acabó, `no-se-pudo`. Un id inexistente u olvidado devuelve `argumentos`, como los demás ids del catálogo. Cada final deja una línea `trabajo.fin` con id, estado y ruta depurada en el registro.

Sin app abierta, el proceso espera al trabajo antes de salir, sin añadir líneas a stdout. Con la app abierta, cerrar la ventana (que avisa antes), apagar la puerta o cambiar sus carpetas cancela el trabajo en curso; que el cliente se desconecte, no. Una cancelación que llega con el archivo ya escrito no lo deshace: el trabajo queda `terminado`. Los ids y los resultados viven solo durante ese proceso.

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

- `"como": "x"` guarda el primer id que devuelve la orden (`creados[0]` o `medios[0].id`); `"$x"` lo cita después. No vale junto a `"simular"`. Solo `$` seguido de letras, cifras, `_` o `-` es un alias: `"$5 de descuento"` es texto.
- `$MEDIOS` y `$SALIDA` son las carpetas de medios de prueba y de resultados de esa corrida; las dos están autorizadas.
- `"falla": "codigo"` en una línea dice que esa orden debe fallar con ese código.
- `"espera": {…}` comprueba el estado: `clips`, `duracion`, `pistas`, `transiciones`, `efectos`.
- El guion termina con código 0 si todas las líneas hicieron lo esperado, 1 si alguna no, 2 si saltó una excepción. Al acabar escribe `guion.txt` (una línea por paso) y `estado-final.json` (la respuesta de `secuencia` con los ids normalizados por orden de aparición) en `RODAJE_DATOS`.

## `--cli`

Manda órdenes a un Rodaje abierto que tenga la puerta activa. No abre ventana ni usa la GPU, y sale al terminar.

```
Rodaje.exe --cli <orden> [--args <json>] [--simular] [--confirmar] [--instancia <pid>]
Rodaje.exe --cli --lote [--seguir] [--instancia <pid>]
Rodaje.exe --cli --instancias
```

- `<orden>` es un nombre del catálogo (`estado`, `clip.cortar`…). `--args` lleva un objeto JSON; sin él, `{}`.
- `--lote` lee de la entrada estándar una orden por línea, con la forma de un paso de guion sin `como`, `falla` ni `espera`: `{"orden": "…", "args": {…}, "simular": false, "confirmar": false}`. Las líneas vacías se saltan. Se detiene en el primer error, salvo con `--seguir`.
- `--instancias` lista los Rodaje abiertos con la puerta activa: `{"ok": true, "resultado": {"instancias": [{"pid": 1234, "apiVersion": 1}]}}`.
- Si hay un solo Rodaje con la puerta activa, se usa ese. Si hay varios, hay que elegir con `--instancia`.

Por la salida estándar sale **una línea JSON por orden** y nada más (los avisos van a la salida de errores):

```
{"ok": true, "resultado": {…}}
{"ok": false, "error": {"codigo": "no-se-pudo", "mensaje": "…"}}
```

| Salida | Significa |
|---|---|
| 0 | Todas las órdenes salieron bien. |
| 1 | Alguna orden falló; el código está en su línea. |
| 2 | Mal uso: argumentos de `--cli` o JSON de entrada inválidos, o una orden de más de 1 MiB (`codigo`: `uso`). En un lote es el error de esa línea. |
| 3 | No hay ningún Rodaje con la puerta activa o no se pudo conectar (`sin-puerta`: no se hizo nada); o la conexión se cortó o la app dejó de responder con una orden en curso (`conexion-perdida`: **no se sabe si se aplicó**; consulta `estado` antes de repetirla). También un fallo del propio cliente (`interno`). |
| 4 | Hay varios y falta `--instancia`, o esa instancia no existe (`elige-instancia`). |

`--cli` busca la puerta en `<datos>\agentes\puerta-<pid>.json` (respeta `RODAJE_DATOS`) y descarta los archivos de procesos que ya no existen. El token no se imprime nunca, y solo se manda a una tubería con el nombre de la puerta.

- Una orden no tiene plazo total (una exportación puede tardar), pero mientras espera el cliente comprueba cada pocos segundos que la app sigue respondiendo; si calla 30 s, sale con `conexion-perdida`.
- Los dos `Rodaje.exe` son programas de ventana: hay que lanzarlos con la salida canalizada o redirigida, como hace cualquier agente (`Rodaje.exe --cli estado | Out-String` en PowerShell). Escrito a secas en una consola, no muestra nada ni espera.
- Las rutas dentro del JSON admiten `/` (`"C:/Videos/clip.mp4"`), que ahorra duplicar barras invertidas. Si el shell estropea las comillas de `--args` (pasa en PowerShell 5.1 y en Git Bash), manda la orden por la entrada con `--lote`, una orden JSON por línea.
- Solo en Windows. En otros sistemas responde `uso` con «no disponible». Lanzado por el `Rodaje.exe` de fuera de la carpeta `app`, la entrada, la salida y el código de salida pasan tal cual.

### Sin Rodaje abierto

Con `--proyecto` o `--carpeta`, `--cli` no busca ningún Rodaje abierto: arranca la app de fondo (sin ventana a la vista, como `--autoprueba`), atiende las órdenes en ese mismo proceso y sale. No abre ninguna tubería ni depende del interruptor de Preferencias.

```
Rodaje.exe --cli --proyecto <archivo.rodaje> [--carpeta <carpeta>]... <orden> [--args <json>] [--simular] [--confirmar]
Rodaje.exe --cli [--proyecto <archivo.rodaje>] --carpeta <carpeta>... --lote [--seguir]
```

- `--proyecto` abre ese proyecto antes de la primera orden. Si no se puede abrir, sale una sola línea con el error y no se ejecuta nada (salida 1). Sin `--proyecto` se parte de un proyecto vacío.
- **Carpetas autorizadas:** la del proyecto y cada `--carpeta` (se puede repetir). Las de Preferencias no cuentan aquí. Todo archivo que entra o sale debe caer en una de ellas.
- **Nada se guarda solo:** el proyecto solo se escribe con `proyecto.guardar`. Los ajustes, los recientes, la cola de exportación y la recuperación de sesión del usuario no se tocan.
- **Si el proyecto cambió en disco** desde que se abrió (otro Rodaje u otro agente lo guardó), `proyecto.guardar` sobre ese archivo devuelve `requiere-confirmacion` en vez de pisarlo.
- **Confirmaciones:** no hay persona delante; lo que pide confirmación exige `confirmar` en esa orden.
- **Registro:** cada orden queda en `<datos>\agentes\registro.jsonl`, igual que con la app abierta. Si ese archivo no se puede escribir, no se atiende nada (`interno`, salida 3).
- Lo normal es un `--lote`: cada arranque carga la app (unos segundos), y el proyecto no sobrevive entre arranques si no se guarda.
- `--instancia` e `--instancias` no valen con `--proyecto` ni `--carpeta` (`uso`). Si la app de fondo no llega a arrancar, `interno` y salida 3.

## Protocolo de la puerta

La puerta usa el marco del [protocolo de módulos](protocolo-modulos.md) con los papeles invertidos: la app atiende y el agente llama. El nombre de la tubería y el token están en `<datos>\agentes\puerta-<pid>.json`, que solo puede leer el usuario y se borra al cerrar.

| Función | Parámetros | |
|---|---|---|
| `autenticar` | `token` | La primera, en 3 s. Hay que esperar su respuesta antes de llamar a otra. |
| `ordenes` | — | El catálogo. |
| `consultar` | `que`, `args?` | Una consulta. |
| `ejecutar` | `orden`, `args?`, `simular?`, `confirmar?` | Una edición o una acción. |

## Órdenes previstas

Salen de pasar un proyecto real de 245 clips a otro editor por su API (9-dic). No existen todavía; entran con las demás familias de órdenes:

- `clip.anadir` con `pista` y `t`; `pista.anadir` y `pista.cambiar`.
- `efecto.parametros` (varios valores, todo o nada, el error nombra el parámetro), `efecto.quitar` y quitar un keyframe.
- `clip.fundidos`, `clip.volumen`, `titulo.cambiar`, `marcador.poner` y `marcador.quitar`.
- `proyecto.nuevo` con `ancho`, `alto`, `fps` y `muestreo`.
- `secuencia` con los efectos y sus parámetros.
- `cuadro.exportar {t, ruta}`, para comprobar un resultado sin renderizar.
- Exportar e importar OTIO con la tabla de ids.
- Análisis largos (estabilizar) como trabajo con estado y cancelación, igual que `exportar` de fondo.
