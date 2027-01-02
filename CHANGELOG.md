# Historial de cambios de Rodaje

Todas las novedades, mejoras y correcciones de cada versión de Rodaje. Las fechas siguen la convención AAAA-MM-DD.

El formato sigue los principios de [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y este proyecto se adhiere a [Semantic Versioning](https://semver.org/lang/es/).

---

## [Sin publicar]

### Corregido

- **Guardar y abrir.** «Guardar encima» en un aviso de un proyecto anterior ya no escribe el proyecto nuevo sobre ese archivo. Si otra ventana guarda mientras se abre el mismo proyecto, al guardar se pregunta antes de pisarlo. Un fallo al empezar a guardar ya no deja bloqueados los guardados siguientes. Recuperar un proyecto de nombre muy largo pide otro destino.
- **Títulos.** «Convertir en keyframes» también funciona con varios títulos elegidos si solo algunos se pueden convertir, y el botón se apaga si ninguno puede. La conversión ya no pierde el desplazamiento que solo aparece a mitad de un giro.
- **Reenlazar.** Un medio con código de tiempo de otra tasa, también con drop frame, se coloca en su momento en vez de quedarse sin ajustar.
- **Subtítulos y sincronía.** Dividir por una palabra o corregirla funciona aunque el texto retocado lleve puntuación, que se conserva. Sincronizar por el sonido ya no falla por un clip que ya estaba en su sitio en una pista bloqueada.
- **Keyframes.** Acortar o mover clips ya no cambia la forma de la automatización de la pista que queda cortada por un borde. Invertir un clip conserva los valores retenidos (Hold).
- **Audio.** Cambiar la saturación mientras suena ya no da un chasquido.
- **Paquetes y módulos.** Un paquete que esconde entradas detrás de su índice se rechaza antes de abrirlo, y si falta `paquete.json` se dice así. Una tarea de CPU ya no retiene la memoria de video de un módulo que se está cerrando.
- **Agentes.** Al apagar la puerta se espera a que terminen las órdenes en curso: ninguna puede lanzar otro trabajo después del cierre.
- **Transcripción.** Tras reenlazar un medio transcrito a un archivo de otra duración, el panel avisa de que el texto puede no coincidir.
- **Estabilidad.** Un fallo al pintar el avance de una descarga se informa en vez de cerrar la aplicación. Si Windows falla al rehacer las cabeceras de las pistas, ya no quedan sin dibujar hasta el siguiente cambio de pistas.
- **Recuperar.** Dos ventanas que recuperan a la vez ya no eligen el mismo nombre ni se reemplazan la copia recuperada.
- **Colaboración.** Si el registro de la sala no se puede guardar por un momento, los cambios recuperados de otra copia se avisan y se entregan en cuanto se guarda, sin esperar a la siguiente reconexión.
- **Render en caché.** «Borrar el render en caché» y la limpieza periódica ya no traban la ventana mientras se borran los archivos.
- **Intercambio.** Un OTIO con una cantidad desmedida de objetos se rechaza con su aviso en vez de agotar la memoria.
- **Temas.** Con un tema claro, los avisos de éxito, advertencia y error ya se leen: salían con fondo oscuro y letra oscura. También la advertencia de las herramientas de IA, que iba en amarillo.
- **Línea de tiempo.** Los clips y sus nombres salen con su color entero. Windows los mezclaba a la mitad con el fondo de la pista por la tira que espera a las miniaturas. En los temas claros el nombre del clip va ahora en blanco, y también se leen la duración sobre las miniaturas de la biblioteca, la velocidad del clip, el nombre de un clip con etiqueta bajo un fundido y la barra de pantalla completa. «Sin conexión», «Antes» y «Después» se leen con cualquier tema e imagen.
- **Narrador.** Los medios, filtros, marcadores, trabajos y las demás filas de las listas se leen por su nombre.
- **Procesos.** Un `ffmpeg.exe` o un módulo dañado da su aviso al momento. Antes, una ventana de Windows esperaba un clic y nada más podía arrancar mientras tanto.

## [1.0.9] - 2026-12-30

### Corregido

- **Guardar y recuperar.** Dos ventanas ya no se pisan el guardado y, si no se puede guardar, Rodaje lo avisa. La recuperación conserva el proyecto y la ruta de cada copia. «Guardar como» no escribe otro proyecto al volver del selector.
- **Confirmaciones.** Los cambios hechos mientras hay un diálogo abierto ya no se pierden al confirmarlo.
- **Curvas y fotogramas clave.** Invertir un clip refleja sus curvas. Pegar reemplaza todo el tramo pegado. Seguir una máscara conserva el valor fijo fuera del tramo seguido. Devolver el deslizador de velocidad a su sitio conserva la curva. Un fotograma clave que queda fuera del recorte ya no cuenta como el del cursor.
- **Subtítulos y selección.** Partir o unir un subtítulo editado a mano conserva las palabras añadidas. Borrar con desplazamiento ya no solapa las palabras. Supr no borra un clip por una selección de palabras que ya no vale. WebVTT no descarta un subtítulo llamado «NOTEBOOK» o parecido.
- **Intercambio.** Correcciones en EDL, FCPXML y OTIO: transiciones, carriles conectados, archivos con varios eventos, velocidad inversa, compuestos sin marca y líneas que no se entienden.
- **Exportación e imagen.** Un fallo real ya no queda oculto si coincide con cancelar. Vaciar la cola de exportación en una ventana no borra la de otra. Una transición sin cuadro de entrada mantiene el clip que sale. Los videos con transparencia, como ProRes 4444, ya no acumulan memoria de video.
- **Archivos propios.** Grabar una voz en off ya no pisa otra toma. Guardar o renombrar un tema no reemplaza otro. Los metadatos de video 360 se escriben sin tocar el original hasta terminar. Importar OTIO completa la duración de un medio repetido.
- **Colaboración, agentes y bibliotecas.** Una orden atrasada de una sala anterior ya no cambia el proyecto actual. Guardar plantillas o preajustes a la vez no los pisa. Renombrar un tema no pierde el original si falla la escritura. Rechazar una ruta a un agente no modifica el proyecto. Un módulo no se cierra si se rechaza su instalación.
- **Acciones largas y títulos.** Dos acciones a la vez ya no mezclan avisos ni deshacer. Convertir una animación de título en fotogramas clave sigue el giro y la escala, conserva la curva del clip y ya no deforma el suavizado cuando otra propiedad tiene claves a mitad. Las operaciones por tramos respetan la automatización excluida.
- **Estabilidad.** Cerrar mientras se compilan efectos, perder la tarjeta gráfica o recibir muchas peticiones canceladas ya no cuelga ni agota la memoria. Un paquete con demasiadas entradas se rechaza antes de abrirlo.
- **Audio e imagen.** Reverberación, saturación y compresor suenan igual al volver a un punto. Correcciones en aberración cromática, máscaras, curvas de tono, reencuadre 360 y títulos muy grandes o vacíos.
- **Paquetes, módulos, transcripción y visión.** Un fallo de lectura ya no borra ni reemplaza un paquete o su respaldo. Errores de módulos, análisis y diagnósticos se avisan sin cerrar la aplicación ni dejar cambios a medias.

## [1.0.8] - 2026-12-20

### Añadido

- El inspector permite restablecer un campo de una plantilla o todos a la vez. Cada operación se deshace en un paso. Si falta una fuente, el inspector indica la familia y su sustituta.

### Mejorado

- Los rótulos responden antes al escribir. En pausa, el visor conserva la última composición completa mientras prepara el texto nuevo.
- La biblioteca permite recorrer por separado los elementos propios y los instalados. Las miniaturas animadas aprovechan la aceleración del procesador.
- El visor reduce las repeticiones causadas por pequeñas variaciones del refresco. Las sesiones normales ya no acumulan tiempos de cada cuadro y cada edición. Los informes de diagnóstico detallan el intervalo más largo.

- Las trayectorias con miles de fotogramas clave se calculan más rápido. Durante la reproducción, el cursor de la gráfica se mueve sin volver a dibujar la curva y la sección desplegada se desplaza a la vista.
- Arrastra las plantillas de la biblioteca a su destino. Las transiciones se ajustan al corte y los efectos van al clip bajo el puntero. Los títulos muestran su duración real al buscar espacio en una pista.
- Al exportar un compuesto, Rodaje mantiene ordenados los intervalos ya cubiertos. Los montajes con muchos clips superpuestos necesitan menos tiempo y memoria para calcular las partes visibles.

### Corregido

- Cambiar de plantilla justo después de deshacer ya no traslada el nombre anterior al clip nuevo.
- Buscar «proxy» o «proxies» encuentra la configuración de medios. La prueba de interfaz espera a que se actualicen los resultados.
- Cambiar la familia de una fuente compartida en una plantilla conserva el peso y la cursiva de cada capa.
- El flujo óptico vuelve a detectar cortes de escena en imágenes 6K y 8K.
- MCP: una llamada cancelada mientras espera turno ya no ocupa sitio en la cola, y el id de una llamada se puede reutilizar en cuanto llega su respuesta.
- Versiones del montaje: si el proyecto cambia mientras el diálogo está abierto, «Restaurar como copia» avisa en vez de cerrarse sin hacer nada.
- Zonas seguras clásicas: «Acción 93 %» y «Títulos 90 %» ya no se escriben una encima de la otra.
- Ver › Paneles › Transición sin ninguna transición elegida ya no deja el inspector en blanco: avisa y muestra Propiedades.
- Transcripción: el contador concuerda en singular («1 seleccionada», «1 resultado»).
- Preferencias: con alto contraste, la casilla del relieve queda desactivada y explica que los controles van planos.
- Menús: los nombres de Editar coinciden con los del atajo («Borrar a la izquierda/derecha del cursor»), los puntos suspensivos son iguales en toda la app y el buscador agrupa en Archivo las secciones de Preferencias y los atajos de teclado.
- Render en caché: un trozo que no se puede guardar cuenta como fallido y ya no deja un informe de fallo «recuperado» con la app sana.

## [1.0.7] - 2026-12-17

### Añadido

- [Montaje automático local en beta](docs/guia/montaje-automatico.md) con ocho estilos, selección de cortes y secuencias editables. La propuesta usa el material original y permite volver al montaje anterior.
- [Material en bruto](docs/guia/edicion.md#organizar-el-material-en-bruto) con carpetas, orden manual y nombres propios del proyecto.
- Relieve opcional en los controles con vista previa, perfiles y adaptación al alto contraste.
- Identificación de hablantes, doblaje por voz, glosarios, seguimiento entre planos y catálogos comunitarios de complementos.

- **Buscar acciones** en la lupa de la barra superior, en Ayuda y con Ctrl+Mayús+P. Busca por nombre, descripción o tecla y ejecuta la acción con Intro.
- Siete secciones de Preferencias con acceso directo y atajos configurables. La última sección visitada queda visible al volver.
- Servidor MCP local por `Rodaje.exe --mcp` con 24 herramientas. Admite la ventana abierta con permiso o una sesión aparte con carpetas autorizadas. [Guía de conexión](docs/guia/agentes.md).

### Mejorado

- Lectura de vídeo por tramos en el análisis de movimiento. Menos repeticiones de decodificación y cancelación durante la lectura.
- Los subtítulos del montaje vertical usan bloques más cortos y se pueden subir para dejar sitio a los rótulos.
- La selección de humor y vídeo corto busca pasajes completos. El resumen respeta los finales de frase cercanos y el modo gameplay evita saltos breves durante una jugada.

- Menos recorridos de la línea de tiempo al validar, preparar la reproducción, editar transiciones y buscar el clip bajo el puntero.
- Nombres accesibles en los controles del visor, herramientas y pistas. La biblioteca ofrece importar o quitar filtros cuando está vacía.
- Las tarjetas de exportación indican cuándo se conservará la proporción del proyecto y evitan estimaciones sin material.
- La sala agrupa reservas de lotes y vuelve a intentar guardar si el disco tarda en responder.

### Corregido

- Cortar justo después de un salto usa el destino pedido. Abrir dos orígenes seguidos conserva la posición del programa. El visor atiende las capturas que llegan durante la presentación del cuadro anterior.
- Marcadores recupera su encabezado y permite volver a Medios con un clic. El riel de la biblioteca se desplaza si la ventana es baja.
- El traductor híbrido reserva CPU y memoria de video. Si acaba trabajando con otro perfil, su tiempo no se mezcla con el de la configuración pedida.
- Si editas mientras se abre otro proyecto, se conserva el actual. Una importación del agente mantiene separadas las ediciones de la persona.
- Salir de una sala cancela las entradas pendientes de aprobación. Los movimientos entre pistas comprueban las reservas de origen y destino.


- Tras cerrar «Ir a tiempo», el foco vuelve a la línea de tiempo: las flechas saltan entre cortes en vez de abrir el menú Archivo.

## [1.0.6] - 2026-12-10

### Añadido
- **Rodaje para agentes (primera parte):** en **Preferencias → Agentes** se puede abrir una puerta para que un agente de IA maneje el Rodaje abierto con órdenes (importar, añadir, cortar, mover, transiciones, efectos, títulos, exportar), sin tocar la pantalla. Está apagada por defecto, solo acepta rutas de las carpetas que se autoricen, pregunta antes de quitar un medio o reemplazar un archivo, y lo que hace el agente queda en el historial («Agente · …»), se deshace con Ctrl+Z y se anota en un registro. Detalle en `docs/api-agentes.md`.
- **Rodaje desde la línea de órdenes:** `Rodaje.exe --cli <orden>` envía una orden al Rodaje abierto (o un lote con `--lote`) y responde en JSON, sin ventana. Con `--proyecto` o `--carpeta` trabaja sin Rodaje abierto: arranca de fondo, hace lo pedido y sale, sin tocar ajustes ni recientes y solo dentro de esas carpetas. `exportar` con `esperar: false` deja la exportación como trabajo que se consulta o se cancela (`trabajo.estado`, `trabajos`, `trabajo.cancelar`). El modo MCP llega después.

### Cambiado
- **Calidad de vida en la biblioteca y la línea de tiempo:** Supr e Intro en la biblioteca, menú contextual sobre toda la selección, lo importado cae en la carpeta abierta, aviso de duplicados, vista de lista recordada y confirmación al eliminar carpetas; el código de tiempo abre «Ir a tiempo…», hay saltos a cortes y marcadores, avisos de S/Q/W y de pistas bloqueadas, menú en el vacío de la línea de tiempo, Ctrl+X, y Esc quita la selección por niveles.
- **Visor, inspector y análisis:** menú contextual y atajos de monitores, antes/después y zonas seguras en el visor; salir y fotograma en pantalla completa; zoom recordado; un error del reproductor dice qué hacer; los diálogos de análisis, idioma, voz y micrófono recuerdan lo último; Supr y menús en filtros, máscaras y seguimientos; «Ajustar al ritmo» recuerda su casilla.
- **Texto, audio, exportar y aplicación:** texto a voz no pierde lo escrito; la voz en off propone la pista anterior; menú completo de la palabra en la transcripción; dB escribible en el mezclador (un paso de deshacer); exportar subtítulos y línea de tiempo recuerdan la carpeta y ofrecen abrirla; Preferencias vuelve a su pestaña; «Mostrar el proyecto en el Explorador»; reexportar propone «Nombre (2)»; porcentaje en Trabajos; confirmar antes de cancelar una exportación larga; avisos de cola en pausa y de poco espacio en disco.

### Corregido
- **Colaboración, revisión a fondo (46 arreglos con sus pruebas):** la separación entre copias ya no se llena a los 1024 cambios; deshacer con pasos sin confirmar espera a la confirmación; un choque no aparta ni duplica lo que ya salió; reabrir la sala no pierde lo editado a solas; un corte a mitad de la entrada se reintenta y el anfitrión que reabre avisa al invitado adelantado; con la sala terminada no se empieza a editar y los diálogos de entrada se enteran; «Cancelar» al invitar ya no abre la sala; «Exportar en el anfitrión» espera su turno de diálogo; el panel de la sala no se rehace entero con cada aviso; una copia ligera grande y un medio importado con la sala abierta se pueden pedir.
- **Autoprueba en máquina limpia:** la CI de distribución vuelve a pasar. El borrado de texto con ripple se mide en la pista del clip (el proyecto de ejemplo dura más por sus subtítulos) y el render en caché cuenta el último cuadro incompleto, como el plan.
- **Quitar fondo:** abrir un proyecto ya no lanza solo el cálculo de IA de los tramos que faltaban; esperan a que el clip cambie o a volver a usarlo.
- **Proxies:** la marca de medio lento (`lentos.txt`) caduca a los 30 días.
- **Línea de tiempo:** Mayús+clic en otra pista mueve el ancla, así el siguiente Mayús+clic en esa pista toma el rango.

### Seguridad
- **Colaboración:** solo quien edita y se proclama a sí mismo puede pasar a ser anfitrión con una época mayor, y «sincronizar» tiene cuota (Sala); las copias de «pedir-proyecto» no se acumulan; un original recibido solo conserva extensiones de medio conocidas; dos personas con el mismo nombre se distinguen en las aprobaciones; `dathinel-red` con serde 1.0.230 (RUSTSEC-2026-0649, -0650 y -0659).
- **Paquetes:** al instalar, cada archivo del paquete se comprueba contra el tamaño y el CRC que declara el zip; si no coinciden, el paquete se rechaza y no queda nada instalado. Antes dependía de que el lector de .NET fallara, y las versiones nuevas del runtime cortan la entrada en silencio.

## [1.0.5] - 2026-12-03

### Añadido
- **Proxies según el equipo:** el modo Automático también usa una copia ligera cuando este equipo pierde cuadros con el original, aunque el medio no supere 1080p; conserva las opciones Siempre y Nunca.
- **Secciones y notas en los clips:** el menú del clip tiene **Sección** (un nombre propio como «Fondo» o «Personas», con las ya usadas en la lista, «Nueva sección…», «Quitar sección» y «Seleccionar los de esta sección») y **Nota…** (hasta 280 caracteres). La sección se ve como una etiqueta de color delante del nombre del clip y la nota como un papelito arriba a la derecha, con el texto entero al dejar el puntero encima. Valen para toda la selección, se deshacen con un Ctrl+Z, se guardan en el proyecto (`section` y `note`, sin cambiar la versión del formato) y viajan a los demás en una sala. Guía en `docs/guia/edicion.md`.
- **Quitar fondo sigue al clip:** al alargar un borde o deslizar el contenido, calcula de fondo solo el tramo que falta; lo ya recortado sigue disponible y deshacer y rehacer reutilizan el cálculo. También se ofrece desde Máscaras › «＋ Añadir» › «Sujeto (Quitar fondo)».

### Cambiado
- **Edición de reels:** las herramientas rápidas y los subtítulos automáticos actúan sobre todos los clips seleccionados; los subtítulos nuevos son legibles y quedan en el tercio inferior también en formatos verticales y cuadrados. Mayús+clic selecciona un rango de clips de la pista y la cabecera permite seleccionar todos sus clips. El diálogo y los avisos de Quitar fondo y Subtítulos automáticos muestran el mismo avance.

### Corregido
- **Exportación:** el final de un video con cuadros variables ya no queda congelado.
- **Video con transparencia:** los formatos con alfa, como ProRes 4444, conservan el fondo transparente; se invalida el render en caché calculado antes del arreglo.
- **Guardar proyectos:** se comprueba que el proyecto pueda volver a abrirse antes de escribirlo, conservando el archivo anterior si no es válido.
- **Aviso de recuperación:** «Rodaje se cerró de forma inesperada» ya no ofrece la misma copia en cada arranque para siempre: cerrarlo con la X, o guardar ese mismo proyecto, la da por atendida (la copia sigue en disco). Guardar o abrir otro proyecto no decide por ella.
- **Exportar:** Intro en el diálogo inicia la exportación, también desde el campo Archivo.
- **Colaboración:** cerrar el motor más de una vez ya no provoca una excepción al salir de la sala o recuperar la conexión.

## [1.0.4] - 2026-11-23

La versión de lo grande: editar en grupo con otros equipos, editar por el texto, render en caché, cuadros intermedios, plantillas de movimiento e intercambio con otros editores.

### Añadido
- **Colaboración en sala (D-067, fase 1c):** Colaborar › «Invitar a otras personas…» hospeda el proyecto y da una invitación (`rodaje://unirse/…`) para copiar; quien la recibe entra con «Unirse a una sala…», el anfitrión lo aprueba siempre (con las cuatro palabras de comprobación de los dos) y le da permiso para editar o solo mirar. El invitado recibe el proyecto sin rutas y busca sus medios por contenido (tamaño y SHA-256) en las carpetas que elija; lo que no tiene queda sin conexión. Se editan los dos a la vez: cada paso sale como un parche que ordena el anfitrión, se ven los cabezales y selecciones de los demás con su color y la pista que tiene cada uno («Ana edita aquí»), y deshacer y rehacer son solo de lo propio. Panel de la sala con quién está, la conexión (directa o por relé, latencia) y «Copiar diagnóstico» para leerlo por teléfono. Todo con barra de progreso y avisos que dicen qué pasó y qué hacer. Necesita la misma versión de Rodaje en todos y `dathinel-red` junto a `Rodaje.exe`.
- **Colaboración, segunda parte (B11–B16):** el anfitrión puede pasar el puesto a otro y nombrar un suplente que sigue si se va; lo que no llegó a entrar se ve en «Cambios que no entraron» con su recuperación; «Pedir la pista» y «Soltar la pista»; cerrar la sala avisa a todos. Quien se une ve un solo diálogo de medios con «Pedir la copia ligera» (proxy con audio que se reproduce y se usa en el visor y la biblioteca) o «Pedir el original» a quien hospeda, y puede pedir que la exportación la haga el anfitrión («Exportar en el anfitrión»). Preferencias › Colaboración admite un relé propio y «Solo por conexión directa». Los archivos nunca viajan por el relé público de n0: si no se sabe por dónde va la conexión, se rechaza.
- **Progreso común (B9b):** abrir, importar, exportar, proxies, módulos de IA, descargas y la sala usan el mismo modelo de progreso, con fase, porcentaje, tiempo que falta, «último avance hace N s» y Cancelar.
- **Modo caos (`--caos <semilla> <minutos>`, `build\caos.ps1`):** un usuario errático simulado toca funciones al azar sin red y sin dejar rastro en el sistema (datos, proxies, render y temporales en `%TEMP%\rodaje-caos`, diálogos y portapapeles respondidos por la propia app) y anota las etapas del cierre; corre de noche en la CI. Detalle en `docs/caos.md`.
- **Plantillas de movimiento (D-064):** Biblioteca › «Plantillas» con rótulos y títulos de varias capas que traen campos para rellenar (texto, color, fuente, tamaño, casillas y opciones) en el inspector, sin tocar los keyframes; cada cambio es un paso del historial. Miniatura animada generada en el equipo, «Convertir en títulos», «Guardar como plantilla…» desde uno o varios títulos, «Exportar…» a un `.paquete` e importación con el instalador de siempre, y «Actualizar a X» cuando hay una versión más nueva instalada (conserva los valores que siguen existiendo; nunca automático). Elemento de paquete nuevo `motion-template` (`rodaje.template` v1), también para transiciones y efectos con valores. El proyecto pasa al formato 16 solo si usa plantillas. Guía en `docs/guia/plantillas-de-movimiento.md`.
- **Cuadros intermedios (D-063):** Inspector › Velocidad › «Cuadros intermedios» con «Cuadro más cercano», «Mezcla de cuadros» y «Flujo óptico», por clip y también a 1× (24 en 30); el clip lleva la marca «≈». El flujo óptico es propio y clásico (DIS de ida y vuelta, oclusiones, corte de escena) en compute shader sobre los planos del origen, el mismo en la vista previa y al exportar, sin modelo ni descarga: 2,4 ms por cuadro en 1080p y 8,7 ms en 4K en un RTX 3050, con 14 y 56 MiB de VRAM. Exportando un patrón a 0,25×, el flujo da 40,9 dB contra la verdad frente a 27,1 de la mezcla y 19,8 del cuadro más cercano. Por encima de 4× cae a mezcla. Guía en `docs/guia/camara-lenta.md`.
- **CinemaDNG en HDR sin recortar (D-065):** «Importar CinemaDNG…» tiene «Intermedio»: además del ProRes 422 HQ Rec.709 de siempre, un FFV1 de 16 bits sin pérdida en PQ BT.2020 (1,0 = 203 nits) que guarda las luces por encima del blanco, para recuperarlas después bajando la exposición. Lo propone si la secuencia activa es HDR. La rampa de 12 bits conserva unos 3000 niveles (el ProRes, 876) y la importación tarda lo mismo que en SDR (RTX 3050 y LibRaw); pesa unas 5–8 veces más y se reproduce con proxy. La notificación dice también los MB por fotograma.
- **Intercambio con otros editores (D-062):** Archivo › «Importar línea de tiempo…» y «Exportar línea de tiempo…» en EDL CMX 3600, FCPXML 1.10 y OpenTimelineIO, en C# propio dentro del núcleo (sin la librería de OTIO ni `System.Xml`, que sumaba 3,9 MB al exe). Al exportar se avisa antes de lo que no llega igual y después se puede copiar o guardar el informe con el TC de cada aviso. Importar trae el montaje como clip compuesto en pistas nuevas, en un paso del historial, y abre el reenlazado si faltan medios. Rodaje → OTIO → Rodaje no pierde nada si nadie editó el archivo fuera. Detalle en `docs/intercambio.md`.
- **Código de tiempo de cámara:** los medios guardan su TC y su carrete (`timecode`, `reel_name` de FFmpeg, también de la pista `tmcd` de un MOV) y la secuencia su TC de inicio; el proyecto pasa al formato 16 solo si alguno tiene valor. Un medio importado de una EDL sin haber visto su archivo se reenlaza por el carrete y sus clips se corren al TC real del archivo.
- **Render en caché (D-060):** los tramos pesados se calculan solos tras 3 s sin editar ni reproducir, a ProRes 422 HQ de 2 s en `%LOCALAPPDATA%\Rodaje\render` (o `RODAJE_RENDER`), y se reproducen como un solo clip. Cada cuadro tiene una huella de lo que decide sus píxeles: mover un tramo o deshacer conserva lo calculado, y cambiar un shader, el preajuste o FFmpeg lo invalida. Una franja de 4 px sobre la regla dice qué va lento (rojo), qué va justo (amarillo) y qué está en caché (verde), con su explicación en la ayuda. **Secuencia › Calcular de entrada a salida** (**Ctrl+Mayús+R**), **Preferencias › Rendimiento** con modo (inteligente, manual o apagado), carpeta, tope y «Borrar el render en caché», el cálculo en **Trabajos** con su avance y cancelar, y la casilla **«Usar el render en caché»** al exportar (apagada por omisión). Un fragmento ilegible sale del índice y el tramo vuelve a componerse en vivo.
- **Editar por el texto (D-061):** la transcripción de un medio se guarda en el proyecto (formato 16, solo si hay alguna; sin ella el archivo sigue en 15, 14 o 13) y sirve para todos sus clips, con cualquier recorte, velocidad o reversa. «Subtítulos automáticos» transcribe el medio entero la primera vez y, en los demás clips del mismo medio, saca los subtítulos al instante sin otra pasada de Whisper. Panel **Transcripción** (Ver › Transcripción): el texto de la pista guía sigue al cursor; se seleccionan palabras y Supr las borra con ripple y con el video enlazado, Retroceso deja el hueco, Ctrl+X y Ctrl+V mueven una frase, Ctrl+F busca sin distinguir mayúsculas ni tildes. «Quitar muletillas…» (Herramientas › Texto y voz) propone las seguras marcadas («eh», «um») y las dudosas sin marcar («o sea», «bueno»), y quitar pausas largas deja un respiro de 0,15 s. **F2** corrige una palabra, **Alt+1…9** asigna hablante (con nombre y color al inicio del párrafo) y vale para todos los clips del mismo medio; «Mostrar lo quitado» enseña tachado lo que se cortó y «Recuperar» lo devuelve a su sitio con su video. Cada acción es un solo Ctrl+Z.
- **Estilos de subtítulo animados de fábrica:** la categoría «Texto» de la biblioteca trae «Palabra a palabra», «Karaoke», «Pop» y «Líneas», armados con la entrada por palabra y el resaltado que ya existían.
- **Movimiento continuo de texto:** Inspector › Texto › Animación › «Movimiento continuo» (Tambaleo, Temblor, Pulso, Flotar) con Cantidad y Velocidad; es una animación en bucle del estilo (un campo `loop`, sin keyframes), igual de barata que un keyframe e idéntica al exportar.
- **Mapeo de rutas (Preferencias):** una fila «origen | destino» por línea que se aplica a las rutas de los medios al abrir un proyecto, para abrir en este equipo un proyecto hecho con otras rutas (otra unidad, otro sistema). No cambia el archivo del proyecto.


### Corregido
- **Cuadros intermedios:** el cuadro de destino de la mezcla y del flujo óptico ya no sale del tramo recortado del clip; funcionan también en reversa, con proxies y en pausa; al recortar un clip con «Cuadros intermedios» a 1× se conserva el modo; «Pegar atributos», la selección de varios clips con modos distintos y el cuadro congelado dan el resultado esperado.
- **Render en caché:** guardar Preferencias ya no vacía la cola de cálculo, y si la GPU del cálculo de fondo se pierde se cambia de dispositivo en vez de quedarse parado; calcular con secuencias largas cuesta menos y los aciertos sueltos se aprovechan.
- **Intercambio:** arreglos de EDL, FCPXML y OTIO tras las revisiones de bloque e independiente (pistas de FCPXML, fidelidad de OTIO y lo que se avisa al exportar).
- **Editar por el texto:** arreglos de las revisiones de bloque y la independiente del panel Transcripción, los hablantes y «Recuperar».
- **Módulos de IA:** un módulo que escribe mucho en su salida estándar o de errores ya no puede bloquearse esperando a que Rodaje la lea.
- **HDR de 12 bits:** el proxy de un intermedio FFV1 PQ en un MKV corto y el color en BT.2020 pasan la revisión independiente.
- **Autoprueba:** los pasos «Antes/después» y «Waveform» son estables.
- **Editar por el texto, tras el repaso con el ratón:** Supr con palabras elegidas ya no borra el clip entero; los subtítulos siguen a las palabras que se borran (antes un clip de subtítulos bloqueaba el cierre del hueco); en el panel Transcripción lo elegido se dibuja con fondo legible y un clic sobre una palabra la encuentra y mueve el cursor.
- **Exportar:** una excepción en el hilo de una exportación (por ejemplo una carpeta temporal sin permiso) ya no cierra la app: queda como un error de esa exportación. Con solo la entrada marcada, el rango dice «(0:04 – final)» y con solo la salida «(inicio – 0:04)».
- **Ajustar al ritmo:** los clips de audio sueltos no entran en el montaje (antes la música podía quedar en un trozo de 0,3 s).
- **Avisos:** los de edición nombran el clip en vez de su identificador interno; un error o una advertencia sin acción no sobrevive al abrir otro proyecto; el informe de FCPXML da el código de tiempo de inicio de cada clip avisado y la EDL ya no escribe un archivo vacío para una pista de video sin clips.
- **Interfaz:** en Preferencias › Rendimiento se desplaza la pestaña (en pantallas de 1440×900 quedaban fuera el tope de GB y «Borrar el render en caché»); las asas de fundido del audio tienen una zona de agarre de 12 px; Espacio pulsa el botón al que se llegó con el teclado, y F2 funciona desde el buscador.
- **Exportar en otros equipos:** elegir 60 fps o cambiar la resolución con un clip vertical ya no cierra la app; los tamaños raros avisan del estándar más cercano y exportan al tamaño real; los cuadros numéricos de Exportar y Preferencias aceptan coma y punto en cualquier idioma de Windows.
- **Medios raros:** MPEG-TS y AVCHD, video entrelazado, fotos de cámara, recortes con lista de edición, originales con cuadros perdidos o repetidos (celulares, capturas de pantalla) y archivos borrados con la app abierta.
- **Tarjeta gráfica:** sin Direct3D 11 por hardware el visor y la exportación van por WARP; si la GPU se reinicia a mitad de reproducción, el visor se rehace y sigue en el mismo punto; en portátiles con dos tarjetas se pide la de alto rendimiento (selector «Tarjeta gráfica» en Preferencias › Rendimiento).
- **Archivos y disco:** los videos solo en la nube de OneDrive no se descargan para sacar miniaturas y una unidad de red caída no congela la ventana; guardar no pisa el proyecto abierto en otra ventana; «Guardar como» solo recuerda la carpeta si se guardó; los ajustes en una USB quitada no tumban la app.
- **Cierres sin rastro:** las listas, menús e inspector que se rehacían dentro de su propio evento (la familia de la tarea 91) actúan después del evento, con una regla de arquitectura que lo vigila; Ctrl+H recién abierta la ventana ya no cierra la app; cerrar con un desplegable abierto ya no termina en `0xC000027B`.
- **Colaboración, tras el repaso con el ratón:** dos ventanas de Rodaje abiertas a la vez en el mismo equipo ya pueden estar en la misma sala (cada una usa su propia clave); en «Falta un medio» y «Busca tus archivos» el botón «Elegir…» ya no se corta, y los botones se desactivan mientras se busca.
- **Audio:** un vaciado del búfer entra y sale del silencio con un fundido de 2,7 ms en vez de un escalón (chasquido).



### Cambiado
- **Muchos keyframes:** evaluar y buscar un keyframe es por bisección (antes lineal), la gráfica del inspector se muestrea por los píxeles que tiene (antes 48 muestras por tramo: unos 60.000 puntos con 1250 keyframes en un parámetro) y ni ella ni la línea de tiempo dibujan rombos que se pisan. Cifras en `docs/rendimiento-keyframes.md`.
- Al cerrar, con todo guardado y liberado, el proceso termina sin desmontar la interfaz de WinUI: era donde aparecía el `0xC000027B` intermitente (modo caos y autoprueba).
- La autoprueba y las medidas (`--autoprueba`, `--medir`, `--arranque`) corren de fondo: la ventana no aparece en pantalla ni toma el foco; `--visible` la muestra como antes.
- Por dentro (sin cambio visible): el compositor, la exportación y los títulos pasan por una capa de GPU común (`IGpu`) con los mismos píxeles que antes (comprobado con huellas de cada lectura), y el SDK de .NET sube a la 10.0.403. Frente a la 1.0.3, en un RTX 3050 el arranque en caliente tarda unos 80 ms más (ventana lista a los 788 ms frente a 709; cola de la interfaz libre a los 230 ms en las dos), el exe pasa de 37,6 a 43,8 MB y reproducir 3 capas gasta un 22 % más de CPU del proceso (144 % de un núcleo frente a 118 %); la composición en la GPU cuesta 0,11 ms por cuadro. Aceptado. Cifras y método en `docs/publicar-1.0.4.md`.
- Preparado, sin publicar todavía: Rodaje compila y pasa sus pruebas en Linux y en macOS (motor Vulkan, títulos con HarfBuzz, audio con Pulse y CoreAudio, módulos por sistema), pero esta versión es solo para Windows.

## [1.0.3] - 2026-11-15

Con ideas tomadas de los editores de referencia.

### Corregido
- **Pegar tras importar:** si cambia el proyecto, la secuencia o el cursor mientras se leen los medios, se avisa y se descarta la importación sin alterar la biblioteca ni pegar en otro destino.
- **RAW:** los patrones CFA deben repetir el bloque Bayer 2×2 en sus ocho filas; los demás se revelan en la CPU con LibRaw.
- **Portapapeles:** copiar, reenlazar un medio y pegar en el mismo proyecto conserva su identificador aunque cambie la ruta del archivo.
- **Autoguardado:** guardar Preferencias con el mismo intervalo conserva el vencimiento de los cambios pendientes.
- **CinemaDNG:** el diálogo tiene en cuenta el soporte de mosaicos del módulo y mantiene visible la calidad mientras se desconoce si el cuadro permite revelar en la GPU; el texto explica el respaldo en CPU.
- **Estabilizar, clips cortos:** cuando el clip dura menos que el núcleo de suavizado (60 fotogramas a intensidad 100 % y 30 fps, núcleo de 181), una panorámica uniforme queda igual en vez de curvarse en los extremos; los clips donde el núcleo cabe dan los mismos números que antes.
- **Estabilizar, ajustes no válidos:** una intensidad NaN ya no deja todas las correcciones en NaN (fotograma en negro sin aviso): cuenta como 0; un tope de acercamiento que no sea un número finito de 1 o más cuenta como 1.
- **Complementos: restos al actualizar o desinstalar:** un archivo de solo lectura o una unión dentro de la carpeta de un paquete dejaba para siempre una carpeta `.anterior-*` o `.desinstalando-*` en `complementos` (la limpieza del arranque tampoco podía con ella). Ahora se borra entera, sin entrar en el destino de la unión.
- **Complementos: ruta de un modelo:** al colocar un modelo en la carpeta de su módulo, la ruta se valida también ahí; una terminada en punto o con un flujo alterno (`red.onnx.`, `red.onnx:flujo`), que Windows abre como otro archivo, se rechaza aunque no venga del manifiesto.
- **Complementos: integridad que no se puede registrar:** si no se podía escribir `integridad.json` (por ejemplo, porque había una carpeta con ese nombre), el error salía con otro tipo y el FFmpeg GPL quedaba como ya verificado para el resto de la sesión. Ahora es el mismo error de integridad que los demás y no se da por verificado.
- **Complementos: resto al colocar un modelo:** si la copia de un modelo a la carpeta de su módulo fallaba, quedaba un `.parcial` que contaba como archivo sobrante y dejaba el módulo como no instalado. Ahora se borra.

### Añadido
- **Pruebas más estrictas de paquetes, módulos y descargas:** 257 pruebas nuevas (212 de paquetes y 45 del protocolo de módulos) sobre el ciclo completo de un módulo con modelos (instalar, colocar, verificar, reinstalar, actualizar, desinstalar), integridad hostil, archivos `.paquete` hostiles (uniones, solo lectura, flujos alternos, punto o espacio final, nombres 8.3), catálogo e índice firmado, descargas con `Rodaje.TestServer` y el protocolo de módulos, también con la cultura del hilo en `es-CO` y `tr-TR`.
- **Pruebas del núcleo:** invariantes con semillas de edición, guardado y carga en disco, tiempo y curvas, composición tras deshacer y rehacer, y exportación con FFmpeg simulado y culturas distintas.
- **CinemaDNG revelado en la GPU** (D-059, `docs/hdr.md`, fase D): con GPU, Importar CinemaDNG pide el mosaico Bayer sin interpolar a `modulo-raw` (1.1.0) y lo revela en Direct3D 11 antes de escribir ProRes, reportando ms/cuadro. Sin GPU o con RAW no Bayer se respalda en LibRaw en CPU. Detalle de la receta y pruebas en `docs/hdr.md`.
- **Secuencias HDR (parte 3)** (D-058, `docs/hdr.md`): «Medir MaxCLL/MaxFALL antes de codificar» en la exportación HDR10 (pasada previa que mide la composición en la GPU y escribe lo medido en el archivo; sin ella siguen los valores declarados). «Expandir a HDR» por clip en Propiedades › Opacidad y mezcla (apagado; pico en «Brillo de referencia HDR», 203–1000 nits): sube las luces de un clip SDR con la curva inversa de BT.2446 método A anclada en el gris del 18 %, que no se mueve. La LUT y las curvas trabajan en PQ en una secuencia HDR (una LUT se interpreta como LUT de HDR10; lo que pasa de 203 nits ya no se recorta al borde de la tabla). La miniatura de la exportación y los osciloscopios recortan a SDR como el visor. «Visor HDR: Siempre» ya no quema la imagen en un monitor SDR: se pregunta a Windows (DisplayConfig) por el monitor de la ventana. Una secuencia SDR no cambia ni un bit.
- **Personalización, segunda vuelta** (D-057): «Seguir a Windows» cambia al momento cuando Windows pasa de claro a oscuro o al revés con la app abierta; las pistas de video y de audio tienen su color de fondo en el editor de temas (el `.rodaje-tema` pasa a la versión 2 y los de la versión 1 se migran solos); los controles de WinUI toman el tinte del tema por niveles, así un tema de paneles azulados no deja botones ni menús en gris; el tamaño del texto de la línea de tiempo se aplica al guardar Preferencias a lo ya dibujado; la zona de arrastre de la barra de título se calcula con la escala de la interfaz (90–125 %).
- **Ruedas de color: rueda de Desplazamiento:** una cuarta rueda y su nivel (`offset`, de −0,5 a 0,5) corren toda la imagen por igual, negros incluidos, antes de sombras, medios y luces; los proyectos sin el parámetro siguen igual.
- **Exportar › «Otros proyectos…»:** elige varios archivos `.rodaje` y entran todos a la cola con los ajustes de ahora, cada uno con su secuencia entera y junto a su archivo (con un número si ya existe); un diálogo lista lo que sale y lo que se salta, y los trabajos siguen en Trabajos como siempre.
- **Montaje al ritmo** (en Detectar ritmo): con la música y los clips del montaje seleccionados, «Ajustar al ritmo los otros N clips seleccionados» hace que cada clip termine en el pulso que le toca (cada pulso, cada 2, cada 4, cada 8) y corre lo que sigue en su pista; sin pasar del material de cada clip, con los enlazados y en un paso del historial.
- **Sincronizar por el sonido** (Herramientas › Audio, menú del clip y barra «Herramientas»): con dos o más clips con sonido elegidos en la línea de tiempo (la cámara y la grabadora, dos cámaras), compara sus formas de onda y mueve los demás, con sus enlazados, para que suenen a la vez que el que empieza antes; un paso del historial, con el desfase en fotogramas en el aviso.
- **Exportar › Avanzado: «Muestreo de color» y «Copiar la línea de ffmpeg»:** el submuestreo (4:2:0, 4:2:2 o 4:4:4, según el codificador) se elige en Avanzado y se ve en la línea «Formato»; y un enlace copia al portapapeles los argumentos exactos con los que Rodaje lanza `ffmpeg.exe` con esos ajustes (codificador, control de tasa, perfil, GOP, `-pix_fmt`, color, audio y contenedor), para leerlos o repetirlos a mano.
- **Proyectos recientes:** Archivo › Proyectos recientes lista los últimos diez proyectos con la ruta abreviada; los que ya no existen se quitan solos y «Vaciar la lista» la limpia.
- **Autoguardado configurable:** Preferencias › General › Autoguardado fija cada cuántos minutos (1 a 30) se hace una copia mientras se edita, y la barra de estado dice «Guardado hace N min» (o «Copia automática hace N min» si la copia es más nueva que el guardado).
- **Ir a tiempo (Ctrl+J, Reproducción › Ir a tiempo…):** un cuadro para escribir `1:23`, `1:23.5`, `83`, `120f` o un salto (`+10`, `-2s`) y llevar el cursor ahí. Ctrl+G sigue siendo Agrupar.
- **Copiar, duplicar y pegar clips:** Ctrl+C copia la selección con sus enlazados y grupos, Ctrl+D (Ctrl+Mayús+D en Clásico) la duplica justo a continuación en sus pistas y Ctrl+Mayús+V (o Ctrl+V) la pega en el cursor tapando lo que haya; en Editar y en el menú del clip, un paso de deshacer cada uno.
- **Portapapeles, segunda vuelta:** **Pegar insertando** (Ctrl+Alt+V) abre espacio en las pistas destino corriendo el resto en vez de taparlo; copiar y duplicar conservan las transiciones entre clips; y al pegar en otro proyecto se importan automáticamente los medios faltantes (`docs/guia/edicion.md`).
- **Exportar entre la entrada y la salida:** con las marcas I y O de la secuencia (o un tramo marcado con la herramienta de rango), el panel de exportación ofrece «Entre la entrada y la salida» y se abre en ese rango; con una sola marca, la otra es el principio o el final de la secuencia.
- **Solo desde la cabecera de pista:** la cabecera de cada pista de audio tiene la **S** del mezclador (Ctrl+clic: solo exclusivo), también en su menú; los clips de las pistas que callan por un solo se ven velados. Acciones «Silenciar u ocultar», «Solo» y «Bloquear la pista elegida» para el teclado, sin tecla de fábrica.
- **Asas de fundido en los clips de audio:** dos cuadritos en las esquinas de arriba de cada clip de audio se arrastran para fijar los fundidos de entrada y de salida, con globo de segundos y la zona apagada dibujada sobre el clip; un arrastre es un paso del historial. Propiedades › Audio › **Curva** elige potencia constante, lineal o exponencial (opción `fadeShape` del efecto de audio, sin subir el formato: una versión anterior funde en potencia constante). En el menú del clip, «Fundido de entrada hasta el cursor» y «Fundido de salida desde el cursor» (acciones sin tecla de fábrica).
- **Aviso de versión nueva:** al arrancar, como mucho una vez al día, Rodaje consulta la última release publicada en GitHub (sin enviar nada tuyo) y, si hay una más nueva, lo dice en la barra de avisos con «Ver novedades» (abre la página de la release) y «Más tarde» (no vuelve a avisar de esa versión). Se apaga en Preferencias › General › «Avisar cuando haya una versión nueva», y Ayuda › Buscar actualizaciones... consulta en el momento y responde también «Tienes la última versión» o «No se pudo comprobar».
- **Atajos visibles:** los menús del clip y de la cabecera de pista muestran la tecla vigente de cada acción, como ya hacían los menús de arriba; Ayuda › Hoja de atajos (imprimible)… pregunta dónde guardar una página con todos los atajos del estilo actual; y la guía `docs/guia/atajos.md` se genera desde el catálogo de la app (una prueba la compara), así nunca se desincroniza.
- **Menú Reproducción:** Reproducir o pausar, Fotograma anterior y siguiente, Ir al inicio, Ir al final, Ir a tiempo… y Capturar fotograma, en un menú propio entre Editar y Secuencia.

### Cambiado
- **Ctrl+C y Ctrl+V con el foco en una lista** (las fichas de la biblioteca, los marcadores) son de la lista, como Supr y Ctrl+A: no copian ni pegan clips de la línea de tiempo. Ctrl+Mayús+V sigue pegando en el cursor desde cualquier sitio salvo un campo de texto; la guía de atajos lo explica.
- **Autoguardado:** al cambiar el intervalo en Preferencias, el intervalo nuevo se cuenta desde ese momento, no desde el primer cambio sin copia.
- **Hojas de atajos:** «Guardar como página (HTML)…» y «Guardar como imagen (PNG)…» de la hoja rápida, y Ayuda › Hoja de atajos (imprimible)…, abren el diálogo de guardar en lugar de escribir en Documentos sin preguntar; se recuerda la carpeta elegida.

## [1.0.2] - 2026-10-31

Buena parte sale de editar un video real para Instagram.

### Añadido
- **Personalización** (#456): pestañas «Personalización» y «Temas» en Preferencias. Tema Grafito, Claro, Alto contraste o «Seguir a Windows»; acento de ocho colores o personalizado con ajuste automático a 3:1; escala de la interfaz (90–125 %) y tamaño del texto de la línea de tiempo. Editor de temas propios por grupos con vista previa en vivo, comprobación AA, duplicar, renombrar, eliminar, importar y exportar `.rodaje-tema`. Espacios de trabajo desde Preferencias, formato y carpeta de los proyectos nuevos, y perfil `.rodaje-perfil` con todo lo anterior más atajos y ratón; «Restablecer todo» con confirmación (D-056).
- **Imágenes fijas como clips:** PNG, JPEG, WebP, BMP y TIFF, también con transparencia. Duración inicial configurable en Preferencias (5 s por defecto) y recorte libre. Respeta la orientación EXIF y reduce a 8192 px las imágenes más grandes (#430, #431, #434).
- **Efecto Ken Burns** para fotos, con 4 preajustes en el menú del clip: acercar, alejar y desplazar a la izquierda o a la derecha (#434).
- **Captura de fotograma rápida:** botón de cámara en el visor y `Ctrl+Mayús+C`. Guarda en la carpeta `Capturas` del proyecto sin diálogo y ofrece añadirla a la biblioteca (#434).
- **Pistas:** eliminar desde el menú de la cabecera o con Supr, y reordenar arrastrando la cabecera o con Subir y Bajar pista (#437).
- **Selección múltiple:** los clips seleccionados se mueven juntos, y posición, escala, rotación, opacidad, volumen y fundidos se editan a la vez en el inspector; los valores distintos se muestran como «—» (#436).
- **Selección múltiple, parte 2:** restablecer, voltear, modo de mezcla, preajustes, velocidad fija, filtros, máscaras y estilo de texto se aplican a todos los clips seleccionados en un solo paso de deshacer, con «—» en los valores mixtos; la sombra de arrastre muestra el grupo entero (#448).
- **Gráfica de fotogramas clave:** pestaña «Gráfica» en el inspector (y en Ver › Paneles) con la curva Bézier del parámetro elegido: puntos arrastrables en tiempo y valor, asas en todas las claves seleccionadas, selección por recuadro, Supr, copiar y pegar, y la rampa de velocidad del clip como un parámetro más. Cada arrastre es un paso de deshacer (#443, #446).
- **HDR a SDR:** los videos PQ y HLG (BT.2020) se convierten a BT.709 con mapeo de tonos en la vista previa y en la exportación, con el parámetro animable «Brillo de referencia HDR» en Propiedades; antes salían con los colores apagados (#444, D-052).
- **10 bits de punta a punta:** las fuentes de 12 bits y 4:4:4 (ProRes 4444, FFV1, DNxHR 444) ya no se bajan a 10 bits al decodificar, las imágenes fijas de 16 bits (PNG, TIFF, EXR) entran en 16 bits en vez de 8, y el visor usa 10 bits con un monitor de 10 bits (Preferencias › Rendimiento › «Visor de 10 bits»). Medido en `docs/hdr.md` (#447, #451, D-053 propuesta).
- **Secuencias HDR (parte 1):** el formato de proyecto 15 guarda el espacio de color de la secuencia (`colorSpace`: `sdr-709`, `hdr-pq` o `hdr-hlg`; sin HDR se sigue guardando en 13 o 14). Una secuencia HDR se exporta en BT.2020 con PQ o HLG en HEVC Main 10, AV1 de 10 bits y ProRes, con el blanco SDR en 203 nits (BT.2408) y, en PQ, la pantalla de masterizado y MaxCLL/MaxFALL en el archivo. Las miniaturas y la tira de fotogramas de un medio HDR ya se ven convertidas a SDR. El compositor sigue en SDR: la selección en la interfaz, la mezcla en lineal y el visor HDR llegan en la parte 2 (D-054, `docs/hdr.md`).
- **Secuencias HDR (parte 2)** (#455): una secuencia HDR10 o HLG se compone en luz lineal BT.2020 con el blanco SDR en 203 nits y sin recortar las luces: un clip PQ de 1000 nits llega entero al archivo, las capas SDR, títulos e imágenes entran a 203 nits y la mezcla y los efectos van en lineal. «Formato del proyecto…» ofrece el espacio de color (SDR BT.709, HDR10 (PQ), HLG). Con Windows en modo HDR el visor muestra la secuencia en HDR (scRGB; Preferencias › Rendimiento › «Visor HDR»); sin pantalla HDR la muestra en SDR recortando lo que pasa de 203 nits y lo dice en la barra. El panel de exportación avisa si la salida va en HDR10/HLG o por qué cae a SDR. Una secuencia SDR no cambia ni un bit (D-055, `docs/hdr.md`).
- **Índice firmado:** tipo de entrada «app» para las herramientas que se descargan aparte (Subtitular, Rastrear, Lanzador); Rodaje las omite y sigue viendo solo complementos y módulos (#445).

### Cambiado
- **Video encima de otro:** su sonido va a la primera pista de audio libre, o a una nueva, sin tener que separarlo (#437).
- **Quitar silencios** cierra los huecos por defecto (#435).
- **Pegar atributos** copia también el estilo del texto y de los subtítulos (fuente, tamaño, color, contorno, fondo, animaciones) y las sombras, pero no las palabras (#435).
- **Ventanas estrechas:** el inspector se pliega por debajo de 788 px de ancho y la biblioteca por debajo de 544. Las pestañas del inspector se desplazan y la barra de título se compacta (#428).
- **Marcadores juntos en la regla:** sus nombres se recortan en lugar de pisarse. El nombre de la GPU se abrevia en la barra de título (#432).
- **Línea de tiempo:** ocupa el 42 % del alto de la ventana (mínimo 268 px, 3 pistas), con divisor de 8 px y pestaña (doble clic alterna 30 % y 55 %; Ver › Distribución). La rueda sube y baja por las pistas, Mayús+rueda desplaza en el tiempo, Ctrl+rueda hace zoom y Alt+rueda cambia el alto de pista; el estilo Clásico no cambia. Mayús+Z es «Ajustar a la secuencia» y el zoom se ajusta al abrir un proyecto. Las herramientas de IA pasan a un desplegable «Herramientas ▾». Con el arrastre cerca de los bordes la vista se desplaza sola. El inspector sin selección muestra la secuencia y «Formato del proyecto…» (#439, D-051).
- **Transición por defecto:** guarda defensiva si no hay transición configurada (#440).
- **Etiqueta de Preferencias** más clara: «Traer también el audio de los medios que caigan en estas pistas de video» (#440).
- **Formato de proyecto 14,** solo si el proyecto contiene fotos. Sin fotos se sigue guardando en el 13, que abre la 1.0.1 (D-050).
- **CI:** la de Windows publica la app y la arranca (autoprueba con WARP, 3 min), y `release.yml` crea la release en borrador solo al lanzarlo a mano (#442). Las pruebas intermitentes se han asentado: la instantánea del arnés de estrés ya no corre en paralelo y las fugas de hilos se cuentan por mediana (#449).
- **Rendimiento:** en pausa el reproductor espera por señal (CPU en reposo 1,5 → 0,9 %), las filas fuera de pantalla no se materializan y una miniatura nueva solo redibuja sus clips (p95 al desplazar 34 → 12 ms) (#460).

### Corregido
- **Archivo › Salir** pregunta por los cambios sin guardar y por los trabajos en curso como la X, y ya no borra la copia de autoguardado; tras un cierre inesperado sale un solo aviso con «Recuperar» y «Copiar informe»; la ventana se abre dentro de la pantalla (#465).
- **Herramientas de IA:** Estabilizar empieza a analizar al abrir; Quitar fondo y Reencuadre no lanzan el módulo dos veces; Importar CinemaDNG tiene progreso y Cancelar; cerrar con trabajos en curso pide confirmación; los lectores de miniaturas sueltan el archivo al quitarlo del proyecto (#457, #470).
- **Exportar:** «Varias versiones» ya no sobrescribe archivos ni ignora el modo de subtítulos, y no deja exportar si hay problemas; nombres con puntos, salidas aún en cola, carpetas de secuencias de imágenes y preajustes propios repetidos ya no se pisan; la captura de fotograma sale del visor de origen cuando está activo y no sobrescribe otra (#458, #463).
- **Línea de tiempo:** borrar video y audio enlazados en la pista principal magnética; alto de pista estable al arrastrar; cortar con una selección que no pasa por el cursor avisa; empujar con «Ignorar grupos»; un marcador ya no se ajusta a sí mismo; un clic dentro de una selección deja solo ese clip (#458, #466).
- **Inspector con varios clips:** velocidad, filtros, máscaras, rombo de keyframes, restablecer y estilo de texto se aplican a todos los seleccionados en un solo paso y sin pasos vacíos; la curva de velocidad se arrastra desde la instantánea del gesto (#459, #467, #471).
- **Gráfica:** Retroceso borra puntos, el arrastre en grupo respeta los bordes del clip, el clic derecho selecciona el rombo, las asas vuelven a verse y el valor se lee al arrastrar; una curva plana ya no abre el eje a ±0,000001 (#462, #468).
- **Visor:** el recuadro de transformación ya no se dibuja fuera del visor; un título con entrada añadido en pausa se ve (el cursor salta al final de la entrada); la calidad de la vista previa se aplica al guardar Preferencias; el visor de 10 bits y el HDR se cambian sin reiniciar (#459, #462, #464).
- **Preferencias:** alto fijo (no salta al cambiar de pestaña); el perfil y los temas solo se aplican al pulsar Guardar; el tema Claro deja legibles los controles de WinUI (#456, #462, #472).
- **Medios:** el aviso de carpetas vigiladas se ve aunque la biblioteca esté vacía; importar durante un gesto ya no se pierde; una foto ya no fija el formato de la secuencia; las miniaturas vuelven al reaparecer el archivo; se pueden soltar carpetas (#469).
- **Inspector:** un número escrito sin pulsar Intro (Propiedades, Filtros, Dinámica y Texto) se aplica al clip que se estaba editando aunque el clic que saca el foco elija otro clip; antes iba al clip nuevo o se perdía (#475).
- **Cuadro numérico del inspector:** un valor largo (7051 en Escala) se ve entero y, tras confirmar, el cuadro muestra el valor realmente aplicado; con el foco en un cuadro de texto, Ctrl+A y Fin actúan sobre el texto y no sobre los clips (#452).
- **Informe de fallo con el equipo sobrecargado:** el error y la pila ya no salen tapados por «se agotó el tiempo del limpiador»; el tope del limpiador cuenta trabajo, no segundos (#474).
- **Informe de fallo con un disco lento:** si escribir el informe tarda más de 10 s, las repeticiones del mismo error se cuentan en ese informe en vez de abrir uno nuevo y otro aviso cada vez (#474).
- **Módulos de IA:** si un módulo no se conecta a tiempo, el error incluye lo que el módulo escribió en su salida de error, para saber por qué.
- **Cierre:** un refresco de complementos que terminaba después de cerrar la ventana podía tumbar la app (`ObjectDisposedException` en el reproductor) (#450).
- **Nombres con acentos dañados** («SubtÃ­tulos») en proyectos tocados con una herramienta externa se reparan al abrir (#450).
- **Barra de la línea de tiempo a 1366 px:** marcadores, regiones y los interruptores secundarios se pliegan en un botón «…» antes que Deshacer y Rehacer, que ya no desaparecen (#450).
- **Término único «fotograma»** en toda la interfaz (antes alternaba con «cuadro») (#450).
- **Exportación:** las últimas filas podían salir negras en algunos equipos. Las texturas intermedias del render se reutilizaban sin limpiar (#433).
- **Importación masiva:** ahora tiene un límite de análisis simultáneos y una ruta repetida ya no se analiza dos veces (#425).
- **Automatización del mezclador:** la de tipo «tocar» respeta una curva Mantener tras el retorno (#389).
- **Instalador:** ya no sale incompleto si la carpeta de la app estaba oculta (#427).
- **Archivos hostiles:** tope de 256 MB para el `.rodaje` y de 32 MB para los subtítulos, con mensaje en español (#440).
- **Menú y documentación:** separador duplicado y nombre huérfano en el menú, esquema v14 y texto del historial de la 1.0.1 sobre Preferencias (#440).
- **Paneles con desbordes:** Exportar › Avanzado, Complementos y Biblioteca (#429).

## [1.0.1] - 2026-10-16

Esta versión se centra en la estabilidad integral del motor de edición, la prevención de bloqueos ante fallos de hardware o archivos dañados, la compatibilidad hacia atrás del formato de proyecto, el blindaje de pruebas y la reorganización limpia de la interfaz (menús, preferencias y paneles contextuales).

### Añadido
- **Menú Secuencia y Formato del proyecto:** Nuevo menú de nivel superior para ajustar propiedades de la secuencia activa, resolución y tasa de fotogramas sin depender de atajos ocultos.
- **Ventana de Preferencias (`Ctrl+,`):** Diálogo centralizado para configurar las pistas de los proyectos nuevos, las carpetas de medios generados y de capturas, los proxies, la calidad de la vista previa y el estilo de teclado.
- **Acceso rápido a Reducción de ruido:** Integración directa en el menú contextual de clips de audio y en la barra de herramientas.
- **Diagnóstico local de incidencias:** Informe de fallo en `%LOCALAPPDATA%\Rodaje\fallos\` ante cierres imprevistos, sin telemetría externa; al volver a abrir, la app avisa y deja copiar el informe.
- **Edición de tres puntos en el menú Secuencia:** Insertar, Sobrescribir, Reemplazar, Ajustar a rellenar y Superponer desde el origen; además, Añadir pista de video y de audio y Cerrar todos los huecos.
- **Pestaña Transición en el inspector** y Seguimiento fuera de Máscaras.
- **Preescucha de sonidos en la biblioteca:** botón de reproducir en cada sonido y doble clic para añadirlo.
- **Batería de pruebas de contrato:** Nuevas pruebas exhaustivas para límites de VRAM y caché de fotogramas (`TimelineSessionOptions`), búfer circular de dinámica (`DynamicsMeterRing`), tasas AAC de Media Foundation y analizador atómico de progreso en exportaciones FFmpeg.

### Cambiado
- **Reorganización del menú Editar y Herramientas:** Las funciones de inteligencia artificial (transcripción, subtitulado, traducción, reencuadre) pasan a un espacio coherente sin sobrecargar la edición básica.
- **Gestión de tareas en segundo plano (`LongActions`):** Las acciones pesadas (quitar fondo, traducción, proxies) muestran estado visible, spinner de avance y soporte de cancelación inmediata sin congelar la interfaz WinUI.
- **Pista magnética y cierre de huecos:** El cierre de huecos ahora opera par a par protegiendo estrictamente la sincronía entre pistas de video y audio enlazado.
- **Diálogos de IA en un solo paso:** en Quitar fondo, Reencuadre, Estabilizar, Reducir ruido y Subtítulos automáticos, «Aplicar» está siempre activo: lanza el análisis, muestra el progreso y aplica al terminar.
- **Quitar silencios con IA:** usa la detección de voz (Silero VAD) cuando el módulo Audio con IA está instalado y dice qué método usó; sin módulo, mide el volumen.
- **Carpetas de los diálogos:** abrir, guardar y exportar empiezan en la carpeta del proyecto o en la última usada, y la recuerdan entre sesiones.
- **Un solo control de huecos** en la línea de tiempo y glosario unificado en toda la interfaz (fotograma, rotación, «…»).
- **Avisos de adaptación de proyectos antiguos:** Mensajes descriptivos en español cuando un proyecto de la versión 1.0.0 contiene parámetros normalizados al abrirse.

### Corregido
- **Pre-roll en secuencias 4K HEVC multicanal:** Se corrigió un defecto de intercambio de decodificadores cuando un clip cambiaba de pista, evitando esperas y cuadros congelados antes de cada corte.
- **Fuga de identificadores (`Event` / `Thread`):** Corrección en el ciclo de vida de hilos secundarios y descriptores Win32 al abrir y cerrar proyectos repetidamente.
- **Guardado seguro y atómico:** Escritura mediante archivo temporal y generación de respaldo `.bak` previo para impedir archivos `.rodaje` corruptos ante cortes de alimentación.
- **Tolerancia a archivos WAV corruptos:** Manejo seguro de archivos de audio truncados o con encabezados inconsistentes sin abortar el motor de sonido.
- **Desinstalar y cancelar:** cancelar ya no desinstala el módulo ni avisa «desinstalado».
- **Cabeceras de pista** que tapaban la barra de herramientas al desplazar la línea de tiempo, **panel de Trabajos** encima de los diálogos y **barra de las pestañas del inspector** que tapaba sus nombres.
- **Rutas largas en exportación:** Soporte completo para rutas UNC y carpetas con longitud superior a `MAX_PATH` (260 caracteres) en Windows.
- **Validación en listas del mezclador:** Corrección ante entradas nulas en listas de buses de audio y efectos maestros, reportando el elemento exacto.

---

## [1.0.0] - 2026-10-12

Lanzamiento inicial de Rodaje: editor de video nativo para Windows compilado con Native AOT sobre .NET 10.

### Características iniciales
- **Edición por capas:** Edición magnética, tres y cuatro puntos, slip, slide, roll, ripple y clips compuestos con soporte multinivel de deshacer (`Ctrl+Z`).
- **Reproducción y decodificación nativa:** Integración con DirectX 11 (D3D11VA) para aceleración por hardware de H.264 y HEVC; soporte por CPU para ProRes, DNxHD, AV1 y VP9.
- **Motor de color y efectos en GPU:** Corrección de color con ruedas de tres vías, curvas tonales, carga de tablas LUT `.cube`, máscaras bezier vectoriales y transiciones aceleradas.
- **Audio profesional:** Medición de sonoridad integrada en tiempo real (LUFS EBU R128), ecualización paramétrica, compresor, ducking automático de música y grabación de voz en off.
- **Inteligencia artificial local:** Subtitulado automático con Whisper, texto a voz, reducción de ruido neuronal, eliminación de silencios, reencuadre inteligente y soporte de CinemaDNG en local sin conexión a internet.
- **Exportación multiformato:** Exportación rápida por hardware (NVENC, AMF, QSV, Media Foundation) y software (libx264, libx265, libsvtav1, prores_ks) a MP4, MOV, MKV y WebM, con verificación posterior de integridad.
- **Ecosistema de complementos:** Sistema de paquetes modulares `.paquete` firmados digitalmente para efectos, filtros y módulos de IA independientes.
