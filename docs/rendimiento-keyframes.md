# Rendimiento con muchos keyframes y con material de muchos fps

Reporte de un usuario: con un texto «tambaleando» y muchos keyframes el editor se satura («el sonido explota o la imagen se congela»), y un video de muchos fps se traba. Medido en Debug, con prioridad baja, sin abrir la app (`tests\Rodaje.Core.Tests\Performance`, `tests\Rodaje.App.Tests\Performance`).

## Recorrido animado del visor (20 de diciembre)

En Release, `KeyframeGraphScalingTests.Medir_los_manejadores_del_visor_con_posicion_animada` construye las posiciones editables de una trayectoria. Con 5000 pares X e Y, la mediana pasó de 62,826 a 6,928 ms y de unos 1.052.000 a 411.936 bytes asignados por dibujo. Se hicieron tres tandas por versión de once dibujos cada una y se tomó la mediana de las tres medianas. Esto mide solo el cálculo de las posiciones en CPU. La decodificación, la presentación y el audio requieren mediciones aparte.

El visor combina las dos listas ordenadas en una pasada. La gráfica del inspector conserva su geometría al mover el cursor y la recalcula al editar. La autoprueba de Transformación comprueba a la vez que se mueve el cursor y se reutiliza la curva.

## Dónde estaba el coste

| Pieza | Antes | Ahora |
|---|---|---|
| Gráfica del inspector (1250 keyframes en un parámetro), un dibujo | 59.953 puntos, 26,8 ms (ya con bisección) y más con la búsqueda lineal; se repite en cada movimiento del cabezal | 2.499 puntos, 1,4 ms |
| Evaluar un parámetro (`Parameter.Evaluate`, `MotionPath`) con 1250 keyframes | búsqueda lineal: 3,7 µs | bisección: 2,3 µs (el resto es la fórmula) |
| Rombos de keyframes en gráfica y línea de tiempo | un objeto de composición por keyframe (5000 en pantalla) | uno cada 5–6 px como mucho; el seleccionado siempre |
| Añadir un keyframe (comando + instantánea) a 5000 en total | 0,19 ms por keyframe | igual, 0,15-0,19 según la tanda (crece con N: copia la lista del clip; el deshacer guarda hasta 500 pasos, ~19 MB a 5000) |
| Deshacer / rehacer un paso | 0,015 ms | igual |
| Guardar el proyecto, 5000 keyframes | 12 ms (1 MB) | igual |

Lo que NO era el problema: añadir, deshacer y guardar son lineales y baratos; el motor (`Engine.Curve`) ya evaluaba por bisección sobre arreglos y el texto no se vuelve a maquetar con cada muestra (la caché del rasterizador va por contenido, no por la transformación animada). La saturación venía de la interfaz: la gráfica muestreaba 48 puntos por tramo y creaba un `Polyline` y un rombo por keyframe en cada cambio de cabezal o de selección, en el hilo de la interfaz.

## Presets

`TextAnimationPresets` trae **Tambaleo** (giro y balanceo que se apagan) y **Temblor** (sacudida que se calma): ~7 y ~14 keyframes por curva generados, sin ponerlos a mano. Están en `docs/guia/titulos-y-subtitulos.md`.

## Audio

- El audio (WASAPI, motor y reproductor) no depende del hilo de la interfaz: ni `Rodaje.Audio`, ni `Rodaje.Engine`, ni `Rodaje.Playback` referencian WinUI ni un `Dispatcher`; el hilo de salida va con prioridad alta y lee de un búfer que llena el hilo de decodificación. Una interfaz bloqueada no deja el audio sin alimentar (por lectura del código: no se midió con la interfaz colgada a propósito).
- **Defecto real corregido:** al faltar audio en un bloque (`FrameRenderer.Pull`) el hueco se rellenaba con ceros de golpe y, al volver, la señal arrancaba de golpe: un escalón que suena como chasquido. Ahora entra y sale con un fundido de 128 cuadros (2,7 ms a 48 kHz). Prueba: ningún salto entre muestras seguidas supera 0,5/100 con una señal de 0,5.
- La imagen no espera a la interfaz para decodificar; lo que se congelaba era el propio hilo de interfaz ocupado dibujando (arriba).

## Material de 120 y 240 fps

El plan (`VideoClipPlan.NextShown`) pide solo los cuadros que se ven: en 120/240 fps sobre 30/60 salta de 4 en 4 (o 2, 8). Prueba `HighFrameRateSourceTests`: el paso es exacto y se piden 30 o 60 cuadros por segundo.

**Decodificación real** (20-nov, `HighFrameRateDecodeTests`, H.264 sintético de FFmpeg con GOP de 2 s y 2 cuadros B, decodificador por software, Debug, prioridad baja, PC compartido). Un decodificador entre cuadros tiene que descifrar todos los cuadros del GOP aunque la línea de tiempo pida uno de cada N, así que pedir menos no abarata la decodificación: lo que importa es que cada segundo de material se decodifique en mucho menos de un segundo.

| Material | Línea | Todos los cuadros | Segundos de decodificación por segundo de material | Cuadros pedidos por segundo (veces el tiempo real de la línea) |
|---|---|---|---|---|
| 120 fps 720p | 30 | 4747 cuadros/s | 0,03 | 1178 (39×) |
| 120 fps 720p | 60 | 4966 | 0,02 | 2492 (41×) |
| 240 fps 720p | 30 | 5321 | 0,05 | 664 (22×) |
| 240 fps 720p | 60 | 5333 | 0,04 | 1298 (22×) |
| 120 fps 1080p | 30 | 2441 | 0,05 | 604 (20×) |

No se encontró un defecto de planificación ni de decodificación en este material. Límites de la medida: el contenido sintético comprime muy bien, así que material real de cámara a 120/240 fps (más bits por cuadro) y 4K costarán bastante más; no se midió la decodificación por GPU; y la reproducción completa con interfaz no se probó. Si un material real se traba, lo primero a medir es el bitrate y el GOP del archivo, no la planificación. Las pruebas de tiempo van con `Categoria=Rendimiento` (nocturna), no en cada PR.

## Lo que se vio con el ratón (repaso del 19-nov) y lo que se midió después

- **Deslizador entre dos keyframes con 1000 puestos: el contador no sube.** No es un defecto: un deslizador de un parámetro animado edita el keyframe más cercano si cae a menos de medio cuadro del cursor (`ClipPropertyEditor.KeyframeNear`), y con keyframes cada pocos milisegundos cualquier posición del cursor cae cerca de uno. El valor cambia (el del keyframe cercano) y «Sin guardar» es correcto; solo crea uno nuevo si el cursor está a más de medio cuadro de todos.
- **Recorrido de la trayectoria sobre el visor** (la causa más probable de «se queda dibujando»): `MotionPathView.Sample` tomaba 24 muestras por tramo y el visor creaba una elipse y dos líneas por keyframe en cada redibujo; con 1000 keyframes, ~24.000 puntos más ~5000 objetos de composición. Ahora tiene tope de 1500 puntos y un punto por casilla de 8 px (prueba `KeyframeGraphScalingTests`).
- **Historial:** cada alta de keyframe es un paso y guarda una copia del clip, pero el coste medido es lineal y pequeño (arriba: 0,15 ms por alta, 19 MB con 5000 altas y el tope de 500 pasos); no hace falta fundir pasos distintos (cada alta es una acción del usuario). Lo que ya se funde es el arrastre del mismo keyframe.
- Reproducir un título con 1000 keyframes cuesta lo mismo que con 60 (1,3–1,5 s de CPU por 3 s a 720p según el repaso): la evaluación por cuadro no es el problema.

## Lo que ya existe en textos animados (auditoría, 20-nov)

- **Animaciones de entrada y salida** (`TextAnimationPresets`): Desvanecer, Subir, Bajar, Rebote, Escala, Elástico, Desenfoque, Girar, Máquina de escribir y Líneas, por bloque, línea, palabra o letra, con desfase y orden; más Tambaleo y Temblor (nuevos, de entrada y salida).
- **Resaltado tipo karaoke** (`StyleHighlight`): la palabra que suena o un barrido de color; necesita las palabras transcritas del subtítulo.
- **Estilos de fábrica:** solo «Texto» (blanco, negrita, sombra) en la biblioteca y «Subtítulo» (blanco sobre caja negra, sin animación) para pistas de subtítulos. Los demás estilos vienen de paquetes o son propios. **Ningún estilo de fábrica usa la entrada por palabra ni el karaoke**: existen las piezas, no los estilos armados.
- **Plantillas de movimiento (D-064):** rótulos y títulos de varias capas con campos para rellenar; no se auditaron una a una.
- **Animación continua (en bucle):** no existía: un movimiento que no se acaba solo se lograba con keyframes repetidos, que es lo que saturaba. Ahora `TextStyle.Loop` (Tambaleo, Temblor, Pulso, Flotar; cantidad y velocidad) se evalúa en forma cerrada como delta del bloque: sin keyframes, sin memoria por cuadro y con el mismo `TransformAt` en vista previa y exportación; la prueba `TextLoopPlanTests` exige que cueste menos de 3 veces una llamada sin bucle (se midió hasta 2,7 veces en Debug: es una cota, no una medida fina). Una animación continua por letra o por palabra no está: el bucle mueve el bloque entero.
