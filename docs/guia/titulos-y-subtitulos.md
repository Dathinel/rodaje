# Títulos y subtítulos

Los títulos son clips de texto que se dibujan sobre el visor y se editan en la pestaña **Texto** del panel derecho. Los subtítulos son títulos con el estilo «Subtítulo» en una pista de subtítulos, escritos a mano o generados por la IA con el tiempo de cada palabra.

## Añadir un título

- **T** (o **Secuencia › Añadir texto**, o el botón Añadir texto en la barra de herramientas): pone un título de 5 s en el cursor, en la pista de video libre más alta (sin contar la principal, las bloqueadas ni las de subtítulos) o en una nueva «Texto», lo selecciona y abre la pestaña Texto.
- Desde la biblioteca, categoría **Texto**: doble clic en un estilo cambia el estilo del título seleccionado o, si no hay, crea uno en el cursor; arrastrarlo a la línea de tiempo lo pone donde caiga.
- El clip del título se mueve, corta y recorta como cualquier otro; no tiene tope de duración.

## La pestaña Texto

![Un título con dos líneas, seleccionado en el visor](img/texto.png)

- **Texto**: el contenido, con varias líneas. Cada tanda de tecleo es un paso del historial. Debajo, la barra de formato: elige una o varias palabras (o deja el cursor en una) y dales **negrita**, *cursiva*, subrayado, otro color o más o menos tamaño; ✕ quita ese formato. El formato sigue a su palabra mientras escribes.
- **Estilo**: la galería de estilos (de fábrica, de los paquetes y los tuyos), cada uno con una miniatura que repite su entrada; un clic lo aplica. También la lista, **Guardar como estilo** (queda en tus complementos propios y en la biblioteca; elige si lleva la animación) y **Reaplicar estilo**. Fuente (lista o escrita), grosor, cursiva, tamaño, color con transparencia, alineación, interlineado y espaciado.
- **Tipografía**, plegada: kerning, mayúsculas (como se escribe, MAYÚSCULAS, minúsculas o versalitas), funciones de la fuente (sin ligaduras, números tabulares o antiguos, versalitas de la fuente, cero con barra, variante estilística) y la caja: ancho y alto en porcentaje del cuadro, con **Ajuste** para achicar el texto si no cabe o para llenarla.
- **Degradado**: lineal con su ángulo (90° va de arriba abajo) o radial, de un color a otro, sobre todo el bloque.
- **Borde** y **Sombra**: el principal y hasta cuatro más de cada uno (**Añadir borde**, **Añadir sombra**): los bordes van del más ancho al más angosto, como un neón con contorno.
- **Fondo**, con margen y esquinas redondeadas, y **Arco**: el texto sobre un arco, con la curvatura en grados (positivo sube por el medio, negativo baja).
- **Animación**: dos galerías, entrada y salida, con miniaturas animadas de Desvanecer, Subir, Bajar, Rebote, Escala, Elástico, Desenfoque, Girar, Máquina de escribir, Líneas, **Tambaleo** (se balancea y se queda quieto) y **Temblor** (tiembla y se calma). Para un tambaleo no hace falta poner cientos de keyframes a mano: elige Tambaleo o Temblor, que ya los traen. Debajo, **Por** (bloque, línea, palabra o letra), **Desfase** (0 %: todas a la vez; 100 %: una tras otra, de golpe), **Orden** (de la primera a la última, al revés, desde el centro, desde los extremos o mezclado) y **Duración**. Más abajo, los bordes por los que entra y sale y **Convertir en keyframes**, que pasa a Propiedades las animaciones del bloque entero (las de línea, palabra o letra quedan en el estilo).
- Si la fuente viene de un paquete que no está instalado o Windows no la encuentra, el panel lo avisa; la exportación usa una fuente de respaldo o pide instalar el paquete.

**En el visor:** arrastra el cuerpo del título para moverlo, una esquina para escalarlo desde el centro y el asa de arriba para girarlo. Esc revierte el gesto. Un clic sobre otro título lo selecciona. Con keyframes, el gesto ajusta el del cursor. Al moverlo se pega al centro, a los tercios, a los bordes, al margen seguro de títulos (90 % del cuadro) y a los bordes de las zonas seguras que tengas a la vista (TikTok, Reels…); Alt lo suelta. Doble clic escribe sobre el visor; ahí Ctrl+B, Ctrl+I y Ctrl+U ponen negrita, cursiva o subrayado a lo elegido.

**Animación:** la transformación del título (posición, escala, rotación, opacidad) se anima en Propiedades con keyframes, igual que un clip de video. Los filtros de color, LUT y viñeta no se aplican a los títulos; desenfoque y nitidez sí.

## Subtítulos automáticos

Necesita el módulo «Subtítulos automáticos» ([IA local](ia-local.md)). Selecciona el clip con voz y pulsa **Subtítulos automáticos** (**Herramientas › Texto y voz › Subtítulos automáticos…** o en el menú contextual del clip):

1. «Idioma de la voz»: Detectar el idioma, Español, Inglés o Portugués.
2. Transcribe (en la GPU o en la CPU) y lista los subtítulos con sus tiempos; un clic lleva el cursor a cada uno. «Transcribir de nuevo» repite.
3. **Aplicar** crea los clips en la pista de subtítulos más alta que esté libre o en una nueva «Subtítulos», con el estilo «Subtítulo» (blanco sobre fondo semitransparente), partidos a 42 caracteres por línea, dos líneas, de 1 a 7 s y cortando en pausas de 0,7 s. Aviso: «Se pusieron N subtítulos.» Ctrl+Z lo deshace todo.

Para crear la pista antes: **Secuencia › Añadir pista de subtítulos**, o clic derecho en la cabecera de una pista de video › «Usar para subtítulos».

## Por palabra

Cada subtítulo automático guarda sus palabras con su hora. En la pestaña Texto, sección **Palabras**:

- Cada palabra es editable: corrígela y pulsa Intro.
- La tijera **Dividir aquí** parte el subtítulo en esa palabra; **Unir con el siguiente** los junta.
- La hora de cada palabra lleva el cursor a ese instante.

## Karaoke

En la misma sección, **Resaltar la palabra que suena** pinta cada palabra en el color de «Resaltado» mientras suena. Con **Modo › Barrido de color**, el color avanza dentro de la palabra al ritmo de la voz y lo dicho queda pintado, como en un karaoke. Se ve igual al exportar.

La biblioteca (categoría **Texto**) trae cuatro estilos de subtítulo animados que ya combinan entrada y resaltado: **Palabra a palabra** (cada palabra sube al entrar y se pinta la que suena), **Karaoke** (barrido de color), **Pop** (borde negro grueso y entrada elástica por palabra) y **Líneas** (entra línea a línea y se desvanece); sin palabras transcritas se ven como un subtítulo normal.

## Traducir

Clic derecho en un subtítulo o **Herramientas › Texto y voz › Traducir pista…** (módulo «Traducir subtítulos»): elige la pista, el idioma del original (o Detectar) y el destino entre 20 idiomas. El diálogo informa claramente de que cerrarlo cancela el trabajo de traducción en segundo plano. Crea una pista nueva encima, «<pista> (<idioma>)», con los mismos tiempos; la original no cambia. Lo que no se pudo traducir conserva el original y se avisa.

## Texto a voz

**Texto a voz** (**Herramientas › Texto y voz › Texto a voz…**, barra de herramientas o menú del clip) lee un texto con una de 34 voces en español, portugués o inglés y lo pone en una pista de audio; con un subtítulo seleccionado, «Usar el texto del clip seleccionado» lo toma. Detalle en [IA local](ia-local.md).

## Doblar una pista de subtítulos

Instala **Texto a voz** en Complementos. Si quieres doblar a otro idioma, traduce la pista primero. Kokoro lee el texto de la pista elegida en tu equipo.

1. Abre **Herramientas › Texto y voz › Doblar pista de subtítulos…** y elige la pista. También puedes abrir el doblaje desde **Texto a voz…**. Si habías seleccionado un subtítulo, Rodaje propone su pista. Se omiten los clips desactivados y las entradas sin texto.
2. Elige el idioma del texto, la voz general y la velocidad. En **Frase** puedes cambiar el texto para la locución y pulsar **Escuchar**. Los subtítulos se mantienen intactos.
3. Si hay una transcripción con hablantes, Rodaje busca quién habla durante cada subtítulo, incluso en una pista traducida. **Voz de…** asigna una voz a todas las intervenciones de ese nombre. Cuando dos personas hablan a la vez o hay un empate, se usa la voz general. **Solo esta frase** tiene prioridad sobre las otras dos opciones.
4. Pulsa **Generar pista**. Cada frase empieza en el inicio exacto de su subtítulo. **Ajustar frases largas** prueba una segunda lectura hasta un 35 % más rápida, con un límite de 2×, y conserva la más corta.
5. Usa **Siguiente exceso** para revisar las frases que duran más que su subtítulo. **Escuchar** reproduce la toma generada. Puedes acortar el texto o cambiar la voz y volver a generar. Rodaje reutiliza las tomas que siguen sirviendo. Para mantener los excesos, marca **Conservar las frases completas aunque se pasen de tiempo**.
6. Pulsa **Insertar doblaje**. Si dos voces coinciden, se crean pistas adicionales para conservar ambas completas. El audio original sigue sonando. Siléncialo o ajusta su nivel en el mezclador.

**Cancelar** antes de insertar descarta el borrador. Después de insertar, **Ctrl+Z** retira el doblaje entero del montaje y de la biblioteca en un paso. Los WAV y sus archivos JSON se conservan en la carpeta de medios generados para poder rehacer. Si quieres regenerar una toma, selecciona su clip y abre **Texto a voz…**.

## Estilos y fuentes de paquetes

Los paquetes pueden traer estilos de texto (categoría Texto de la biblioteca) y fuentes. Un estilo de paquete se copia al título con su origen, así que el proyecto sigue abriendo aunque desinstales el paquete. Ver [Complementos](complementos.md).

## Importar o exportar SRT y VTT

- **Importar subtítulos…** (Archivo, o clic derecho en la cabecera de una pista de subtítulos) lee un `.srt` o un `.vtt` (UTF-8, UTF-16 o Latin 1) y crea una pista de subtítulos nueva, con el nombre del archivo y el estilo de subtítulos por defecto. Conserva los saltos de línea y quita las etiquetas de estilo (`<i>`, `{\an8}`…). Los tiempos van al cuadro; si dos se pisan, el primero termina donde empieza el segundo. Es un solo paso del historial: Ctrl+Z la quita entera.
- **Exportar subtítulos…** (Archivo o el menú de la cabecera) guarda la pista como `.srt` o `.vtt` en UTF-8, al milisegundo. Desde Archivo exporta la pista del subtítulo seleccionado o, si no hay, la de subtítulos más alta.
- **Al exportar el video**, Avanzado › Contenedor › «Subtítulos» elige entre quemarlos en la imagen (lo de siempre), quemarlos y además llevarlos como pista aparte, o solo como pista aparte, que el reproductor activa o desactiva: MP4 y MOV con `mov_text`, MKV con SRT y WebM con WebVTT. Ver [Exportar](exportar.md#avanzado).

## Cuánto cuesta

Un título animado por letra se dibuja una sola vez, letra por letra, y después solo se mueve: tres líneas con borde y sombra, animadas por letra, se componen en menos de medio milisegundo por cuadro tanto en 1080p como en 4K (RTX 3050 de portátil). La primera vez que aparece tarda de 30 ms (1080p) a 120 ms (4K) en prepararse, en segundo plano.

**Movimiento continuo.** En Texto › Animación, elige Ninguno, Tambaleo, Temblor, Pulso o Flotar para mover el título entero durante todo el clip. Cantidad controla la intensidad (de 0,1 a 2) y Velocidad los ciclos por segundo (de 0,1 a 20 Hz). Cada movimiento empieza con su velocidad propia: 0,8, 6, 1,2 y 0,5 Hz, respectivamente. Funciona junto a la entrada y la salida, sin crear keyframes, y se ve igual al exportar. Arrastrar un control se deshace en un solo paso; Ninguno elimina el movimiento continuo.

Al exportar subtítulos se recuerda la carpeta de la última exportación correcta, con la del último proyecto como respaldo. El aviso de éxito ofrece «Abrir carpeta» para encontrar el SRT o VTT.
