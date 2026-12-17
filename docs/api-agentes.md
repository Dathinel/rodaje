# API para agentes (v1)

Rodaje se puede manejar con órdenes, sin tocar la pantalla. Las ediciones pasan por los mismos comandos que usa la interfaz, aparecen en el historial («Agente · …») y se deshacen con Ctrl+Z. Consulta la [guía de conexión](guia/agentes.md) y la [decisión D-068](decisiones.md).

`apiVersion`: **1**. Una orden nueva o un argumento opcional nuevo no cambian la versión; quitar o cambiar el sentido de algo, sí.

## Formas de entrar

| Forma | Para qué |
|---|---|
| `Rodaje.exe --guion archivo.jsonl` | Pruebas: corre un guion de fondo y sale. Exige `RODAJE_DATOS`. |
| `Rodaje.exe --cli` | Una orden o un lote, con salida JSON. Con un Rodaje abierto y la puerta activa, los cambios se ven en vivo. |
| `Rodaje.exe --mcp` | Servidor MCP por stdio. Publica una herramienta por orden y admite los modos en vivo y de fondo. |

La puerta de la app abierta es una tubería con nombre que solo existe si se activa en Preferencias. Está apagada por defecto.

## Reglas comunes

- Los tiempos son segundos (número) en el tiempo de la secuencia y se ajustan al cuadro más cercano, también `entrada` y `salida` de `clip.anadir`, que son tiempos del origen: deben delimitar un tramo dentro del medio, y una `salida` que al ajustarse pase de su duración por menos de un cuadro se recorta a ella.
- Todo se nombra por id (`clip-…`, `media-…`, `track-…`). Ninguna orden usa la selección ni el cursor.
- `estado` incluye `proyecto.id`. Si puede cambiar el proyecto mientras decides qué editar, envía ese id con la orden. Si ya hay otro id, Rodaje responde `proyecto-cambiado` sin aplicar la orden. Las copias de un mismo proyecto pueden compartir id.
- Las rutas de entrada y salida deben caer en una carpeta autorizada. En vivo se usan las de Preferencias. De fondo se usan las de `--carpeta` y la carpeta de `--proyecto`. Las rutas que solo se muestran se devuelven enteras si están autorizadas. En caso contrario, `ruta` es `null` y `nombre` contiene solo el nombre del archivo. Consultar nunca falla por una ruta oculta. `proyecto.abrir` comprueba también las rutas internas del proyecto. `exportar` solo comprueba la salida y usa los medios del proyecto abierto.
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
| `estado` | consulta | — | `proyecto` (`id`, `nombre` del proyecto o del archivo si la ruta está oculta, `ruta`, `modificado`), `secuencia` (id, ancho, alto, fps, duración), `puedeDeshacer`, `puedeRehacer`, `ocupado`, `apiVersion` |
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
Rodaje.exe --cli <orden> [--args <json>] [--simular] [--confirmar] [--instancia <pid>] [--proyecto-id <id>]
Rodaje.exe --cli --lote [--seguir] [--instancia <pid>]
Rodaje.exe --cli --instancias
```

- `<orden>` es un nombre del catálogo (`estado`, `clip.cortar`…). `--args` lleva un objeto JSON; sin él, `{}`.
- `--lote` lee de la entrada estándar una orden por línea, con la forma de un paso de guion sin `como`, `falla` ni `espera`: `{"orden": "…", "args": {…}, "simular": false, "confirmar": false}`. Las líneas vacías se saltan. Se detiene en el primer error, salvo con `--seguir`.
- `--instancias` lista los Rodaje abiertos con la puerta activa: `{"ok": true, "resultado": {"instancias": [{"pid": 1234, "apiVersion": 1}]}}`.
- Si hay un solo Rodaje con la puerta activa, se usa ese. Si hay varios, hay que elegir con `--instancia`.
- Para comprobar el id antes de la operación, usa `--proyecto-id <id>` en una orden o `"proyectoId": "…"` junto a `orden` en una línea del lote. No confundir con `--proyecto`, que abre un archivo de fondo.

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

## `--mcp`

```
Rodaje.exe --mcp [--instancia <pid>]
Rodaje.exe --mcp [--proyecto <archivo.rodaje>] [--carpeta <carpeta>]...
```

El cliente inicia el proceso y se comunica por [stdio](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports/stdio). Cada línea es un mensaje JSON-RPC 2.0 en UTF-8. Solo las respuestas salen por stdout. Los fallos de arranque se informan por stderr. Al cerrar stdin se terminan las llamadas pendientes y se sale. De fondo también se espera a los trabajos de exportación.

- Para [MCP 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/basic/versioning), cada petición incluye en `params._meta` los campos `io.modelcontextprotocol/protocolVersion` e `io.modelcontextprotocol/clientCapabilities`. Se admite `server/discover`. Los clientes anteriores negocian con `initialize` y `notifications/initialized` (2025-11-25, 2025-06-18, 2025-03-26 y 2024-11-05).
- `tools/list` devuelve el catálogo en una página. `tools/call` recibe `name` y `arguments`. El nombre sustituye los puntos por guiones bajos, por ejemplo `clip_cortar`. Los argumentos de la tabla van directamente en `arguments`. Las ediciones admiten `simular`. Solo de fondo, `medios_quitar`, `proyecto_guardar` y `exportar` admiten `confirmar`.
- Las ediciones y acciones admiten `proyectoId` en `arguments`. Usa el valor de `proyecto.id` recibido de `estado` para evitar aplicar cambios a un proyecto distinto.
- El resultado de la orden va en `structuredContent` y como JSON en `content[0].text`. Un error de Rodaje trae `isError: true`, `codigo` y `mensaje`. Un método inexistente, una herramienta desconocida o una petición mal formada producen un error JSON-RPC.
- Cada mensaje de entrada y cada orden de la puerta tienen un límite de 1 MiB. Hasta 16 llamadas a herramientas pendientes, en orden. Se atienden `ping` y `notifications/cancelled` durante la ejecución. Cancelar una petición no deshace una edición ya aplicada. Para cancelar un trabajo independiente usa `trabajo_cancelar` con su id.
- En vivo la conexión se abre al llamar a la primera herramienta. El servidor puede anunciar sus herramientas antes de abrir Rodaje. Una vez conectado, si se cierra la puerta hay que reiniciar el servidor MCP. Ante un corte, comprueba `estado` antes de repetir una edición.

### Ejemplo de una simulación por stdio

Cada línea es una petición del cliente. Espera la respuesta de `initialize` antes de enviar `notifications/initialized`. La notificación no devuelve una respuesta.

```jsonl
{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"ejemplo","version":"1"}}}
{"jsonrpc":"2.0","method":"notifications/initialized"}
{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"estado","arguments":{}}}
{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"secuencia","arguments":{}}}
```

Sustituye los dos identificadores de ejemplo por los que devuelven `estado` y `secuencia`. Elige un clip que pase por el segundo 2 de la línea de tiempo. Coloca `simular` y `proyectoId` **dentro de `arguments`**. Si los pones directamente en `params` o en la raíz, se descarta la petición con el error `-32602`.

```jsonl
{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"clip_cortar","arguments":{"clip":"clip-a","t":2,"simular":true,"proyectoId":"proyecto-1"}}}
```

Comprueba que `result.isError` sea `false` y que `result.structuredContent.simulado` sea `true`. Los campos `antes` y `despues` permiten comparar el recuento de clips y la duración sin cambiar el montaje.

Para probar la app compilada, ejecuta `pwsh -File build/probar-mcp.ps1` en Windows con PowerShell 7.2 o posterior y el entorno del proyecto preparado. El script ejecuta las herramientas con medios sintéticos, verifica la exportación con ffprobe y reabre el proyecto por CLI. Deja el proyecto, los videos y el registro en una carpeta nueva de `TestResults/mcp`.

## Protocolo de la puerta

La puerta usa el marco del [protocolo de módulos](protocolo-modulos.md) con los papeles invertidos: la app atiende y el agente llama. El nombre de la tubería y el token están en `<datos>\agentes\puerta-<pid>.json`, que solo puede leer el usuario y se borra al cerrar.

| Función | Parámetros | |
|---|---|---|
| `autenticar` | `token` | La primera, en 3 s. Hay que esperar su respuesta antes de llamar a otra. |
| `ordenes` | — | El catálogo. |
| `consultar` | `que`, `args?`, `proyecto?` | Una consulta. El campo `proyecto` es el id esperado. |
| `ejecutar` | `orden`, `args?`, `simular?`, `confirmar?`, `proyecto?` | Una edición o una acción. El campo `proyecto` es el id esperado. |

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
