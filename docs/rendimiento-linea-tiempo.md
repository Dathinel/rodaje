# Rendimiento de la línea de tiempo en montajes largos

## Qué cambia durante la edición

- Al validar el proyecto se indexan los medios una vez por operación. Para cada pista con transiciones se localizan los clips y los fundidos de entrada sin repetir la búsqueda por toda la pista. Se conserva el primer identificador repetido para los diagnósticos y se siguen notificando los duplicados.
- El plan de reproducción y exportación resuelve los cortes de cada pista de izquierda a derecha. Cada clip consulta su entrada y su salida por posición. Se respetan los huecos, los clips desactivados, las transiciones que se solapan en archivos escritos a mano y los trozos de audio que duran menos de una muestra. Se omite la ordenación de pistas que ya están en orden.
- Al aplicar una duración a toda la pista se comprueba el lote completo antes de cambiar la primera transición. Se limita la duración de cada una según el espacio que dejan sus vecinas, con las mismas reglas que en el inspector.
- El puntero y el dibujo recorren los bloques de transición en el mismo orden. Solo se buscan símbolos de fundido en el intervalo visible o al alcance del ratón. Las filas fuera del margen de dibujo tampoco crean bloques ni símbolos.
- Para dibujar muchos rótulos se indexa la biblioteca durante esa pasada. En tomas con un par de imagen y sonido se calcula el desfase directamente. Los índices se descartan al terminar cada operación, de modo que deshacer, sustituir o retirar un medio se refleja en la operación siguiente.

## Qué se midió

Windows 11 Pro, AMD Ryzen 7 7435HS, SDK .NET 10.0.403 y Release x64. Se comparó `d1c4b9a3` con la misma base y los cambios de rendimiento en dos árboles aislados. Las muestras usan objetos del editor creados en memoria. Se miden las funciones de CPU indicadas. Quedan fuera el dibujo XAML, el tiempo de entrada del dispositivo, la decodificación, los fps y el tiempo total de exportación.

El banco del motor arma dos pistas, una de imagen y otra de sonido. Cada una tiene 200 o 2.000 clips de un segundo, con un medio distinto por pareja. Hay una variante sin transiciones y otra con un fundido cruzado de 0,5 segundos en cada corte. El cambio en lote alterna 0,25 y 0,5 segundos en toda la pista de imagen e incluye la reconciliación y la validación de la secuencia. La prueba del puntero usa una pista con transiciones en cortes alternos y busca el último símbolo libre a 100 px/s. Las pruebas de rótulos y sincronía recorren ambas pistas completas, enlazadas por parejas.

## Resultados con 2.000 clips por pista

Cada cifra de tiempo es la mediana de 11 pasadas del núcleo y motor o de 31 pasadas de la lógica de interfaz, tras una llamada de calentamiento. Los bytes son la mediana de lo asignado en el hilo de la medición en cada pasada, medido con `GC.GetAllocatedBytesForCurrentThread`. Se desactivó la compilación por niveles. La máquina compartía carga con otras pruebas.

| Operación | Antes (ms) | Después (ms) | Antes (bytes) | Después (bytes) |
|---|---:|---:|---:|---:|
| Validar la secuencia sin transiciones | 21,834 | 0,952 | 1.049.760 | 763.088 |
| Reconstruir el plan sin transiciones | 3,364 | 2,132 | 2.518.720 | 1.621.656 |
| Validar con transiciones en todos los cortes | 72,146 | 3,083 | 2.836.192 | 1.893.008 |
| Reconstruir el plan con transiciones en todos los cortes | 101,334 | 4,133 | 4.444.352 | 2.809.352 |
| Detectar el último corte libre bajo el puntero | 14,744 | 0,061 | 320.840 | 376 |
| Resolver 4.000 nombres de clips | 25,282 | 0,300 | 352.136 | 65.632 |
| Comprobar la sincronía de 2.000 parejas | 2,411 | 0,639 | 1.223.832 | 359.832 |
| Aplicar la duración a 1.999 transiciones de video, en la segunda tanda | 108,172 | 22,344 | 4.623.024 | 2.871.040 |

La segunda tanda añadió la operación en lote y coincidió con presión de memoria. En ella, validar y reconstruir con transiciones pasaron respectivamente de 52,333 a 12,269 ms y de 53,212 a 10,759 ms. **En el caso sin transiciones, el tiempo de reconstrucción varió de 3,563 a 7,357 ms** en esa tanda, con los mismos ahorros de memoria de la tabla. Para este caso hace falta otra medición con el equipo en reposo antes de concluir que baja la latencia. La repetición de interfaz se detuvo en el descubrimiento de pruebas para liberar recursos. Las cifras de interfaz de la tabla proceden de la primera tanda completa.

## Borrado de frases en una entrevista

La prueba `Deleting_50_phrases_from_an_hour_in_200_linked_clips_fits_the_budget` elimina 50 frases de tres palabras distribuidas a lo largo de una hora de video con su audio enlazado. De las 9.000 palabras iniciales deben quedar 8.850. Se cronometra la ejecución del comando, se comprueba el resultado y se deshace entre intentos.

Con dos procesadores lógicos disponibles para .NET y el resto de las mejoras del núcleo ya aplicadas, el mejor de tres intentos aislados en Release pasó de **214,1 a 43,9 ms**. Al repetir el caso con otras 124 pruebas del núcleo se midieron 66,3 ms. El límite de la prueba sigue en 150 ms. La carga de fondo del equipo compartido varía entre ejecuciones.

Antes se validaba toda la secuencia tras cada corte y tras quitar cada fragmento. Ahora, cuando la pista guía y sus parejas tienen los mismos cortes, se valida el conjunto de piezas y se quitan en una sola operación. El índice de enlaces se usa hasta que empiezan a moverse los clips. Con enlaces desalineados, efectos de pista, transiciones en las pistas afectadas o cierre de huecos en todas las pistas se mantiene la edición paso a paso. Las pruebas comparan el proyecto serializado, incluidos los identificadores de los fragmentos y enlaces, con el de los cortes individuales.

Para repetir el caso en una sesión aparte de PowerShell con el entorno de Rodaje preparado, ejecutar desde la raíz del repositorio.

```powershell
$env:DOTNET_PROCESSOR_COUNT = '2'
build\dotnet-local.cmd test tests/Rodaje.Core.Tests -c Release -m:2 --filter 'FullyQualifiedName~Deleting_50_phrases' --logger 'console;verbosity=detailed'
```

## Cómo repetir las mediciones de la línea de tiempo

En PowerShell desde la raíz del repositorio, con el entorno de Rodaje preparado y el submódulo Sala disponible, ejecutar en una sesión aparte.

```powershell
$env:DOTNET_TieredCompilation = '0'
build\dotnet-local.cmd test tests/Rodaje.Engine.Tests -c Release --filter 'FullyQualifiedName~TimelineScalingTests' --logger 'console;verbosity=detailed'
build\dotnet-local.cmd test tests/Rodaje.App.Tests -c Release --filter 'FullyQualifiedName~TimelinePointerScalingTests' --logger 'console;verbosity=detailed'
```

Para comparar con la revisión original, copiar en un árbol limpio de esa revisión solo `tests/Rodaje.Engine.Tests/Timeline/TimelineScalingTests.cs` y `tests/Rodaje.App.Tests/Performance/TimelinePointerScalingTests.cs`. En la función `Names` de esta última, quitar la declaración de `names` y usar `ClipLabels.Name(project, clip)` donde ahora figura `names.Get(clip)`. Así cada árbol utiliza la misma ruta que su propio dibujante.

Las pruebas funcionales comprueban el orden de los bloques, los bordes al pulsar, los huecos, la edición por lote con pistas bloqueadas, el límite entre transiciones vecinas, deshacer y rehacer, la coincidencia de las ventanas de audio y video y la actualización de los nombres tras reemplazar y eliminar medios.
