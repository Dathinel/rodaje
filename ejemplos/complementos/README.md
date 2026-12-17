# Plano · Complementos de ejemplo

Los cuatro paquetes se pueden usar por separado. En **Complementos → Instalar desde archivo** elige los `.paquete` que quieras probar. También puedes soltarlos sobre la biblioteca. Los datos y sonidos de estos ejemplos se ofrecen bajo CC0-1.0. Ningún paquete contiene código, vídeos, fuentes ni otros recursos externos.

## Plano · Lectura

**Archivo** `plano-lectura-1.0.0.paquete` · 6 estilos de texto

Selecciona un título o subtítulo y haz doble clic en el estilo desde **Biblioteca → Texto**. Los estilos usan Segoe UI con Arial como alternativa. El tamaño se adapta al lado corto del fotograma, con una referencia de 1080 píxeles. Las placas opacas mantienen el contraste sobre fondos cambiantes. Tanto la letra como el resaltado alcanzan un contraste mínimo de 7 a 1 con la placa.

| Estilo | Ejemplo de uso |
| --- | --- |
| Subtítulo · Noche | Letra clara sobre azul oscuro para una toma de calle al mediodía. |
| Subtítulo · Día | Letra oscura sobre crema para una escena nocturna. |
| Voz · Menta | Primera intervención en una entrevista, con énfasis en la palabra activa. |
| Voz · Ámbar | Respuesta de la segunda persona, con énfasis en otro color. |
| Apertura · Lima | Titular corto de portada, por ejemplo «Un día en la huerta». |
| Rótulo · Tinta | Nombre y oficio en dos líneas, alineados a la izquierda. |

El énfasis necesita tiempos por palabra. Escribe también el nombre de quien habla cuando no se vea en pantalla, por ejemplo «[Luisa] Ya vienen». Revisa el corte de línea y la duración a velocidad normal.

## Plano · Encuadres

**Archivo** `plano-encuadres-1.0.0.paquete` · 4 guías de zonas seguras

Abre **Zonas seguras** en el visor y elige la guía que coincide con la forma de tu secuencia. Las líneas son referencias de composición. No cambian el recorte ni aparecen en el archivo exportado.

| Guía | Qué encuadrar |
| --- | --- |
| Corte móvil en 16:9 | Rostro y subtítulos dentro del área central 9:16 que conservaría un recorte vertical. |
| Portada doble en 9:16 | Imagen y titular dentro del espacio común de dos recortes centrados de 4:5 y 1:1. |
| Entrevista a dos en 16:9 | Dos personas con rótulos separados y una zona común para los subtítulos. |
| Tutorial en 9:16 | Captura de pantalla 16:9 en la parte superior, presentación debajo y dos líneas de texto. |

## Plano · Revisión

**Archivo** `plano-revision-1.0.0.paquete` · 4 preajustes de exportación

En **Exportar**, elige el preajuste según lo que necesites revisar. Los tres de vídeo conservan la cadencia de la secuencia y el encuadre completo. Si cambian las proporciones añaden bandas. Para llenar el cuadro, ajusta primero la composición de la secuencia.

| Preajuste | Salida | Ejemplo de uso |
| --- | --- | --- |
| Borrador apaisado | MP4 960 × 540, H.264 a 1,5 Mbps, AAC estéreo a 96 kbps | Revisar el orden de una entrevista. |
| Borrador vertical | MP4 540 × 960 con las mismas tasas | Comprobar en el teléfono la duración de los rótulos. |
| Entrega 4:5 | MP4 1080 × 1350, H.264 a 8 Mbps, AAC estéreo a 192 kbps | Entregar un montaje compuesto para 4:5. |
| Escucha de voz | M4A mono, AAC a 96 kbps y 48 kHz, −16 LUFS y techo de −1,5 dBTP | Revisar la narración o comprobar cómo se oye la mezcla en mono. |

Los borradores usan tasa variable. Su tamaño puede cambiar según el contenido. La escucha mono aplica normalización, así que para juzgar los niveles originales conviene escuchar también la secuencia.

## Plano · Sonidos

**Archivo** `plano-sonidos-1.0.0.paquete` · 6 WAV PCM de 16 bits y 48 kHz

En **Biblioteca → Audio → Sonidos de paquetes**, elige **Escuchar** para oír una muestra. Haz doble clic para colocarla en el cursor o arrástrala a una pista de audio libre. Estos sonidos se sintetizan a partir de osciladores y ruido filtrado. Cada toma empieza y termina en cero con fundidos de coseno.

| Sonido | Duración | Canales | Pico de muestra | RMS | Uso |
| --- | --- | --- | --- | --- | --- |
| Paso de madera | 0,58 s | Mono | −10 dBFS | −28,1 dBFS | Marcar un paso con dos contactos. |
| Hoja de papel | 0,74 s | Mono | −12 dBFS | −29,6 dBFS | Pasar de página o de capítulo. |
| Aire en ascenso | 0,85 s | Estéreo | −11 dBFS | −27,0 dBFS | Acompañar un movimiento hacia la derecha. |
| Aire en descenso | 0,76 s | Estéreo | −11 dBFS | −28,5 dBFS | Acompañar el regreso hacia la izquierda. |
| Aviso claro | 0,80 s | Mono | −15 dBFS | −27,2 dBFS | Destacar un dato con dos notas. |
| Lluvia leve | 4,20 s | Estéreo | −18 dBFS | −31,0 dBFS | Añadir un breve ambiente de fondo. |

El pico y el RMS se miden sobre las muestras de cada archivo. Para oír el conjunto o regenerar los WAV sin cambiar el repositorio, ejecuta desde la raíz

```powershell
$audio = Join-Path $env:TEMP "plano-sonidos"
python ejemplos/complementos/sintetizar.py $audio --muestra "$audio\preescucha.wav"
```

La preescucha estéreo reúne los seis sonidos en el orden de la tabla, con un cuarto de segundo de separación. Los seis originales también están en [elementos](plano-sonidos/elementos).

## Generar y comprobar los archivos

Desde la raíz del repositorio, con Python 3.9 o posterior y sin dependencias externas, ejecuta en PowerShell

```powershell
$destino = Join-Path $env:TEMP "rodaje-plano"
python ejemplos/complementos/empaquetar.py $destino
Get-FileHash -Path (Join-Path $destino "*.paquete") -Algorithm SHA256
```

El script escribe los cuatro paquetes y `SHA256SUMS.txt` en la carpeta indicada. Normaliza los saltos de línea de los JSON, ordena los archivos y fija la fecha interna del ZIP para que repetir el proceso produzca los mismos bytes. Si editas una ficha, conserva el mismo identificador y nombre en el manifiesto y en el elemento.

Las [pruebas de integración](../../tests/Rodaje.App.Tests/Packages/ExamplePackageTests.cs) instalan temporalmente cada paquete con el instalador de Rodaje. Comprueban el manifiesto, las referencias, los lectores de contenido, el contraste, la geometría y el validador de exportación. También verifican los niveles, la preparación estéreo de la preescucha y la copia del audio a un proyecto temporal. No requieren abrir el editor ni iniciar un codificador o dispositivo de sonido.

```powershell
.\build\dotnet-local.cmd test tests/Rodaje.App.Tests --filter FullyQualifiedName~ExamplePackageTests --environment "RODAJE_PAQUETES_PLANO=$destino"
```

Con la variable indicada se comprueba también el SHA-256 de cada paquete de salida. Si la omites, las pruebas crean archivos temporales desde estos JSON. Para ampliar los ejemplos consulta el [formato de paquete](../../docs/formato-paquete.md).
