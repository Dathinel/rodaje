# Exportar

Se abre con **Archivo › Exportar...**, el botón naranja **EXPORTAR** de la barra superior o **Ctrl+E** (en el estilo Clásico, Ctrl+M). Aparece como una página sobre el editor; Esc la cierra. Al pulsar «Exportar» la página se cierra y sigues editando: el trabajo va a la cola de Trabajos.

![Página Exportar con el preajuste Web 1080p](img/exportar-sencillo.png)

## Revisar antes de exportar

Elige el rango y el formato. Pulsa **Revisar antes de exportar…**, debajo de la estimación. La revisión es opcional y trabaja sobre una copia del montaje. Mientras se mide el sonido ya puedes consultar los avisos de imagen. Pulsa un tiempo para volver a la secuencia en ese punto o **Volver a exportar** para quedarte en la página de exportación. Cerrar el diálogo detiene el análisis.

- **Archivo ausente.** Muestra el primer uso de cada archivo que no se encuentra en el rango activo. Comprueba que la unidad esté conectada y vuelve a vincularlo. Los archivos de la biblioteca que no se usan quedan fuera de la revisión.
- **Hueco entre imágenes.** Señala pausas interiores de al menos un cuadro de salida sin cobertura de las pistas visibles. Una segunda cámara o una cartela puede llenar el hueco. Una pista de subtítulos deja visible el fondo. Si la pausa es intencional, puedes conservarla.
- **Posible subtítulo recortado.** Estima la caja del texto en el centro del tramo visible y tiene en cuenta el recorte de salida. Revisa el visor si el texto está animado, usa tipografías especiales o queda cerca de los bordes. Los subtítulos que solo se activan en el reproductor no se dibujan sobre la imagen y quedan fuera de esta comprobación.
- **Riesgo de saturación.** Mide el pico verdadero de la mezcla estéreo antes de la protección suave de la salida y de la normalización. Si supera 0 dBTP, el enlace lleva al bloque de audio de mayor pico, de hasta 86 milisegundos. Ajusta las pistas o la ganancia maestra y vuelve a revisar. Esta medición no determina si habrá distorsión en el archivo codificado.

La revisión se interrumpe si cambias el montaje durante el análisis o si tarda más de tres minutos. Para una secuencia larga puedes repetirla por regiones. Los avisos no modifican el proyecto ni impiden exportar. Las comprobaciones de rango, destino y codificadores de la página siguen vigentes.

## Preajustes

Las tarjetas muestran la salida que obtendrás con el formato actual del proyecto. Si el proyecto es horizontal y eliges **Vertical 9:16**, comprueba el aviso de formato. Rodaje conserva la proporción del proyecto al aplicar el preajuste. Para obtener 1080 × 1920, cambia primero el proyecto a 9:16 y revisa el encuadre en el visor.

Estos son los preajustes de fábrica.

| Preajuste | Qué hace |
|---|---|
| **Web 1080p** | H.264 por GPU, 1080p a la tasa de la secuencia, calidad alta. MP4, VBR 12 Mbps (máx. 18), AAC 192 kbps, −14 LUFS |
| **Web 4K** | HEVC por GPU, 2160p, calidad alta. VBR 45 Mbps (máx. 68) |
| **Vertical 9:16** | H.264 para redes, 1080 de ancho (1080×1920) a 30 fps. Pon el proyecto en 9:16 |
| **Cuadrado 1:1** | H.264 para redes, 1080 de lado |
| **Máxima calidad** | HEVC de 10 bits por GPU, calidad constante 18 (casi sin pérdidas), AAC 320 kbps |
| **Archivo pequeño** | AV1 por CPU, 1080p, hasta 3 Mbps, Opus 96 kbps. Lento pero muy compacto |
| **Maestro ProRes 422 HQ** | ProRes 422 HQ de 10 bits en MOV con PCM de 24 bits, para seguir editando o entregar |
| **GIF animado** | 480 px de ancho a 15 fps, sin audio |
| **Solo audio** | AAC de 256 kbps en M4A, normalizado a −14 LUFS |
| **Personalizado** | Lo que elijas en Avanzado. Se marca solo en cuanto cambias algo que ya no coincide con un preajuste |

Los preajustes propios salen con el prefijo «Propio · ».

## La vista sencilla

- **Archivo**: ruta de salida y «Cambiar…». Si la carpeta no existe o el nombre no vale, lo dice en rojo y apaga «Exportar». Si el archivo ya existe, pregunta «¿Reemplazar el archivo?» al exportar y ofrece guardar una copia con el primer número libre («nombre (2).mp4»), contando también la cola. «Cancelar» sigue siendo la opción por defecto.
- **Rango**: «Toda la secuencia», «Entre la entrada y la salida» (las marcas I y O de la secuencia, o lo marcado con la herramienta de rango; con una sola marca, la otra es el principio o el final), «Lo seleccionado» (del primer clip seleccionado al último) o cada región de la línea de tiempo como entrada y salida. Con marcas puestas, el panel se abre en «Entre la entrada y la salida»: para exportar un tramo basta con marcarlo con **I** y **O** y pulsar Ctrl+E.
- **Formato**: una línea con lo que va a salir («MP4 · H.264 por GPU (h264_nvenc) · 1920×1080 · 23,976 fps · VBR 12 Mbps · AAC 192 kbps estéreo, −14 LUFS»).
- **Estimación** de tamaño y tiempo. Con tasa fija es exacta; en calidad constante lleva «≈», porque el tamaño depende de la imagen. Si la estimación supera el espacio libre de la unidad local, aparece un aviso para elegir otra carpeta o un preajuste más ligero; no bloquea la exportación. El espacio se consulta al cambiar de unidad, no en cada cambio de ajustes; las rutas de red no se consultan aquí.

### Forma del proyecto

La salida toma la forma de la secuencia y el lado corto del preajuste: «Web 4K» sobre un proyecto 9:16 sale 2160×3840. Si el preajuste es para otra forma, una nota ofrece «Cambiar el formato del proyecto», que cierra Exportar y abre el selector de formato del reproductor (también accesible en cualquier momento desde **Secuencia › Formato del proyecto…**). Solo si en Avanzado eliges una resolución de otra forma aparecen las opciones de barras, recortar o estirar.

### ¿Cómo exporto?

- **Alto rendimiento (menor tiempo)**: usa todo el equipo; la vista previa se pausa mientras exporta.
- **Bajo rendimiento (la app sigue fluida)**: exporta con prioridad baja para que puedas seguir editando sin tirones. Es el valor de fábrica.

Con menos de 4 GB de VRAM, en los dos modos la vista previa pasa a proxies y a calidad «Mitad» mientras se exporta.

## Avanzado

![Avanzado desplegado: contenedor, video y audio](img/exportar-avanzado.png)

- **Contenedor**: MP4, MOV, MKV, WebM, M4A, GIF… Casillas «Reproducir mientras se descarga (faststart)» y «Capítulos desde los marcadores» (cada marcador abre un capítulo con su nombre; sin nombre, «Capítulo N»). Si hay pistas de subtítulos, «Subtítulos»: «Quemados en la imagen», «Quemados y como pista aparte» o «Solo como pista aparte (se activan en el reproductor)»; la pista aparte va en MP4, MOV, MKV y WebM, una por cada pista de subtítulos visible y con su nombre, recortada al rango.
- **Video**: códec (H.264, HEVC, AV1, VP9, ProRes…), codificador (GPU · NVIDIA, Windows o CPU), control de tasa (calidad constante, VBR con media y máxima, CBR, tamaño objetivo con dos pasadas), resolución, forma, cuadros por segundo, bits por canal, **muestreo de color** (4:2:0 para reproducir en cualquier sitio; 4:2:2 o 4:4:4, donde el codificador lo admite, para seguir editando, para croma o para texto fino; la línea «Formato» lo dice cuando no es 4:2:0), perfil, velocidad del codificador y «Fotograma clave cada … s». El interruptor de la derecha quita el video (solo audio).
- **Audio**: códec (AAC, Opus, PCM…), tasa, frecuencia, canales y «Normalizar sonoridad»: «−14 LUFS (plataformas de video y música)», «−16 LUFS (pódcast)» o «−23 LUFS (televisión, EBU R128)».
- **Preajustes propios**: «Guardar como preajuste…» (hasta 50; se guardan en tus ajustes), «Importar…» y «Guardar en archivo…» (`.rodaje-preajuste`, para compartirlos), «Quitar».
- **Copiar la línea de ffmpeg** (al pie de Avanzado): copia al portapapeles los argumentos exactos con los que Rodaje lanza `ffmpeg.exe` con estos ajustes: codificador (`-c:v:0 h264_nvenc`), control de tasa (`-rc vbr -b:v 12000k`, `-crf 18`…), perfil, GOP, muestreo (`-pix_fmt`), color, audio (`-c:a:0 aac_mf -b:a 192k`) y contenedor (`-movflags +faststart`). Sirve para ver qué hace cada preajuste o para repetirlo a mano con FFmpeg. Rodaje compone la imagen en la GPU y se la pasa cruda por la entrada estándar (`-f rawvideo … -i pipe:0`) y la mezcla por un WAV temporal (`mezcla.wav`): esa parte no se puede repetir fuera de Rodaje, y la línea no lleva los capítulos ni las pistas de subtítulos, que van en archivos temporales.

Las listas solo ofrecen lo que los codificadores de tu equipo pueden hacer en ese contenedor. Si un ajuste no es posible, Rodaje lo corrige y explica por qué («WebM no admite H.264 en este equipo: se usa VP9»). Sin GPU ni Media Foundation, H.264 pasa a AV1 por CPU.

## Varias versiones de una vez

El botón **«Varias versiones…»** del pie abre «Exportar varias versiones»: una casilla por preajuste (de fábrica y propios). Se guardan en la carpeta elegida con el nombre del preajuste al final («mi video - Vertical 9:16.mp4»), con el rango y el rendimiento de ahora. Un preajuste de otra forma que el proyecto (Vertical sobre 16:9) conserva su forma recortando al centro.

## Otros proyectos de una vez (lote)

El botón **«Otros proyectos…»** del pie elige varios archivos `.rodaje` y los manda todos a la cola con los ajustes de ahora (preajuste, Avanzado, rendimiento y subtítulos): cada uno exporta su secuencia entera y sale junto a su archivo con su nombre («Boda.rodaje» → «Boda.mp4», con un número si ya existe). Un diálogo lista lo que va a salir y lo que se salta (un archivo que no se puede abrir, uno sin secuencia o el proyecto que tienes abierto, que se exporta con el botón Exportar). Si un preajuste fija solo un lado (Web 1080p), cada proyecto sale con su propia forma; el recorte de Avanzado no se aplica a los otros proyectos. Si a un proyecto le faltan medios, su trabajo falla en Trabajos con el motivo, como cualquier otro.

## La cola, en Trabajos

![Trabajos con una exportación en curso](img/exportar-progreso.png)

Botón **Trabajos** en la barra de estado inferior (su barra muestra el porcentaje cuando el único trabajo está codificando; al pasar el ratón muestra el avance, los fps y el tiempo restante) o desde el menú **Ver › Trabajos**, sección «Exportaciones»:

- Una a la vez; dos si el equipo tiene 8 hilos y 6 GB de VRAM, o si una codifica en la GPU y la otra en la CPU (por ejemplo H.264 y un maestro ProRes, con 6 hilos y 3 GB), y ninguna pide alto rendimiento. Las demás esperan: «En cola · N.º», con «Empezar antes» y «Empezar después».
- Cada trabajo muestra la miniatura del último cuadro, el estado («Preparando», «Midiendo la sonoridad», «Mezclando el audio», «Exportando», «Pasada 1 de 2», «Cerrando el archivo»), el porcentaje, los fps y el tiempo que queda. La X cancela; si el trabajo en marcha lleva más de un minuto, pide confirmación y propone «Seguir exportando». Los trabajos en cola y los más cortos se cancelan al momento.
- **Pausar la cola**: lo que está en marcha termina, pero no empieza nada más. Al exportar con la cola pausada, el pie lo advierte y el aviso ofrece «Reanudar la cola», también al enviar varias versiones u otros proyectos.
- Al terminar: «Abrir carpeta» y «Reproducir». La barra de avisos también lo anuncia.
- Si falla: el motivo en español y qué hacer (reintentar, exportar sin lo que falta, elegir otra carpeta…). Ver [Solución de problemas](solucion-de-problemas.md#la-exportación-falla).

La cola se guarda en disco. Si cierras Rodaje con exportaciones pendientes, al abrirlo pregunta «Exportaciones sin terminar»: **Reanudar** (la que estaba a medias empieza de nuevo) o **Descartar**.

## Copia directa

Si lo que exportas es un tramo de un solo clip sin cambios (sin efectos, transiciones, velocidad, títulos ni otras capas) y el archivo ya tiene el formato de la salida (mismo códec, tamaño, tasa, bits y color), Rodaje copia el video tal cual en lugar de recodificarlo: misma calidad que el original y segundos en vez de minutos. Hace falta que los dos cortes caigan en cuadros clave del original. El lado del diálogo dice si se copia o por qué se recodifica («el tramo empieza en el cuadro 61, que no es un keyframe…»). No se copia si pides una tasa de bits, un tamaño de archivo, un perfil o un GOP concretos. El audio siempre sale de la mezcla. Qué esperar de cada equipo: [Rendimiento](rendimiento.md).

## Qué se comprueba al terminar

Cada archivo se verifica con `ffprobe` antes de darlo por bueno: que tiene video y audio, el códec y el perfil pedidos, el tamaño, la tasa de cuadros, la distancia entre cuadros clave, que video y audio empiezan en 0, la duración del audio, los capítulos y, en MP4 y MOV, que el índice está al principio (faststart). Si algo no coincide, el trabajo falla con «El archivo se escribió, pero no es lo que se pidió: …».

## Exportar un fotograma

**Archivo › Exportar fotograma...** (Ctrl+Mayús+E) guarda el cuadro del cursor como imagen PNG o JPEG; el aviso dice el cuadro y el tamaño.

## Llevar el montaje a otro editor

Archivo › **Exportar línea de tiempo…** guarda la secuencia, no un video, para seguir en otro programa con los medios originales. Recuerda la carpeta y el formato de la última exportación correcta; si la carpeta ya no existe, propone la del último proyecto. Cuando no hay informe, el aviso ofrece «Abrir carpeta» y selecciona el archivo exportado:

- **OpenTimelineIO (`.otio`)**: lo lleva todo; si vuelve a Rodaje sin que nadie lo toque, vuelve idéntico. Lo leen DaVinci Resolve, Kdenlive y otros. Para Avid o Pro Tools (AAF), pásalo por el adaptador AAF de OpenTimelineIO o por Resolve.
- **FCPXML (`.fcpxml`)**: para Final Cut Pro y Resolve; lleva pistas, fundidos, velocidades, volumen y, aproximadas, posición, escala y giro.
- **EDL CMX 3600 (`.edl`)**: para etalonaje y conformado; una pista de video por archivo, con carrete y TC de cámara.

Antes de escribir, Rodaje dice qué no llega igual; después, «Ver informe» da la lista con el TC de cada aviso. **Importar línea de tiempo…** hace lo contrario: trae el montaje como clip compuesto en pistas nuevas (doble clic para entrar, «Descomponer» para sacar sus clips) y, si faltan medios, abre el reenlazado. Detalle técnico en [`intercambio.md`](../intercambio.md).
