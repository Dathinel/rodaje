# Montaje automático local (beta)

**Importa tus grabaciones**, abre **Herramientas › Montaje automático** y elige el estilo. Comprueba el campo **Material** y pulsa **Montar**. También puedes buscar «gameplay», «TikTok» o «montaje» con **Ctrl+Mayús+P**.

Rodaje hace los cortes y abre una **secuencia nueva**. Reproduce el resultado, ajusta clips y exporta la secuencia que tienes abierta. **Secuencia › Abrir montaje** permite cambiar entre el original y las propuestas, incluso después de guardar y reabrir. **Ctrl+Z** deshace la creación completa si es la última edición.

## Qué material usa

- Si seleccionas clips de la línea de tiempo, se respetan la entrada y la salida de los medios originales, en orden. El sonido enlazado a la imagen cuenta una vez. Se parte de los originales a velocidad normal con su sonido directo. La mezcla, los efectos y los títulos del montaje abierto quedan en él.
- También puedes elegir una toma entera de la biblioteca o todas las compatibles. Comprueba el número de tomas antes de analizar. Para una guía por partes, pon las tomas en orden en la línea de tiempo y selecciónalas juntas.
- Para **voz en off**, elige la narración y el material de apoyo por separado. Puedes seleccionar en la línea de tiempo solo los planos que te interesan y buscar la voz en la lista de narraciones. Se conservan el inicio y el final de la voz. Las imágenes se alternan sin mezclar su sonido. Si se agotan, se reutilizan. Con transcripción, los nombres descriptivos de los archivos ayudan a relacionar las imágenes con lo que se dice.

## Elige el estilo

| Estilo | Qué hace Rodaje | Qué conviene revisar |
|---|---|---|
| Vlog y entrevistas | Acorta pausas y deja un margen alrededor de las intervenciones | Respiraciones y silencios intencionados |
| Voz en off con material | Cubre la voz con planos de apoyo y busca pausas para cambiar de imagen | Correspondencia entre imagen y narración |
| Gameplay | Da prioridad a la acción, los cambios de imagen y las reacciones con contexto | Si se ve la jugada desde el principio |
| Guía paso a paso · walkthrough | Conserva voz y actividad en pantalla en orden, con más tiempo entre pasos | Lecturas de pantallas estáticas y pasos sin sonido |
| TikTok · Reels · Shorts | Busca una idea completa o un momento destacado, monta a 1080 × 1920 y ofrece subtítulos editables | Rostros, rótulos, marcadores de juego y zonas seguras |
| Mejores momentos | Elige pasajes destacados y conserva la cronología | Que se entienda cada fragmento |
| Humor | Busca posibles reacciones y deja tiempo antes del remate | La intención y el ritmo del chiste |
| Viajes y recuerdos | Elige un tramo por toma y admite fotos | Que entren las tomas que más te interesan |

El **ritmo** modifica el margen de las pausas o la longitud de los planos. La duración es orientativa porque se respetan palabras y respiraciones próximas. Para elegir a mano, marca **Revisar los cortes antes de crear la secuencia**. Desmarca los que quieras quitar y pulsa **Crear secuencia**. Con **Cambiar opciones** puedes volver a elegir el estilo o el ritmo y analizar de nuevo sin cerrar la ventana. La voz en off se monta completa directamente.

En vertical puedes **seguir rostros**, **rellenar desde el centro** o **encajar sin recortar**. Si quieres conservar toda la interfaz de un juego, usa la última opción. Con Visión, los planos sin rostro claro conservan el recorte central. Para volver a seguir al mismo sujeto en varios clips, usa el [reencuadre entre planos](seguimiento.md).

En **Viajes y recuerdos** y en los apoyos de **Voz en off**, puedes desactivar **Rellenar el cuadro al mezclar formatos** si prefieres conservar los bordes originales. El recorte se puede modificar en cada plano. Viajes añade fundidos breves al sonido y reduce los ambientes demasiado fuertes. Puedes ajustar la ganancia y los fundidos de cada clip.

## Cómo conservar el contexto

En **Humor** o **TikTok · Reels · Shorts**, con una sola toma transcrita y un objetivo de 15 a 60 segundos, Rodaje intenta conservar un pasaje con principio y final. En humor deja margen para escuchar al público. Si faltan frases completas o hay poca voz, se guía por los cambios de actividad. Al probar otro estilo se mantienen el material compatible y las preferencias que elegiste para duración y subtítulos.

En vertical, los subtítulos se dividen en bloques cortos. Si la grabación ya incluye letras o un marcador abajo, activa **Subir subtítulos para dejar libres los rótulos inferiores**. Comprueba que la nueva altura deje la cara despejada. También puedes mover cada subtítulo después de montar.

## Qué analiza en el equipo

- La base funciona con energía del sonido y cambios entre miniaturas. En grabaciones largas se analizan con más detalle los intervalos más activos. Los eventos muy breves o de imagen estática pueden pasar inadvertidos.
- **Audio con IA** aporta detección de voz Silero. Si falla, se usa la energía.
- Si ya transcribiste el material, se reutilizan sus palabras. **Subtítulos automáticos** aporta Whisper cuando se necesita texto. Lee la transcripción y corrige nombres.
- **Traducir subtítulos 1.1** con Qwen permite valorar el contenido de hasta seis fragmentos de gameplay, humor, mejores momentos o vídeo corto. Se comparan extractos de hasta 110 caracteres. El modelo solo puede ordenar las opciones. Si falla la respuesta, se conserva la selección audiovisual. El control aparece con el modelo y una fuente de texto disponibles.
- **Visión con IA** encuadra los rostros sobre los cortes que elijas para vertical. **Texto a voz** permite [doblar la pista de subtítulos](titulos-y-subtitulos.md).

El análisis es local. La interpretación del humor y la elección de mejores momentos son aproximaciones. Revisa el montaje antes de publicarlo. Puedes cancelar el análisis. Si el proyecto cambia mientras se calcula, Rodaje descarta la propuesta para proteger tus ediciones.
