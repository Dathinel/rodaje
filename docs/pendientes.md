# Pendientes

Lo que queda abierto en Rodaje. Al cerrar un punto se quita de aquí y pasa a `CHANGELOG.md`; los números no se reutilizan. Lo que hay que juzgar con el ratón o con hardware está en [`pruebas-a-mano.md`](pruebas-a-mano.md).

## Lo primero

- **11. Flujo óptico sin caída a mezcla.** Si la GPU pierde cuadros a cámara lenta, el flujo sigue corriendo en vez de pasar a mezcla (`interpolacion.md`).
- **10. Sombreadores del flujo en el hilo de render.** Las siete pasadas se compilan en el primer cuadro y pueden pausar la vista previa (`src/Rodaje.Render/Interpolation/FlowInterpolator.cs`).
- **23. Primer uso del render en caché.** Sin sombreadores guardados, la primera composición tarda hasta 20 s (`render-en-cache.md`).
- **49. Mover una frase por texto no mueve sus subtítulos.** `MoveWords` no arrastra la pista de subtítulos (D-061).
- **20. FCPXML con clips solapados pierde la transición.** La importación los separa en dos pistas y la descarta (`intercambio.md`).
- **3. Pruebas intermitentes.** `FailPathTests` (Sala) no llega a comprobar nada si al pool le sobran hilos: otro hilo se lleva siempre la continuación. Con 4 a 8 hilos pasa; la prueba tendría que ocupar el pool. `ConnectionTests.Closing_the_editor_cancels_running_calls_and_ends_the_host` (Sala) falló una vez en macOS: la cancelación llegó antes que el cierre y la prueba solo espera `ModuleException`. `RenderCacheJobTests` ha fallado suelta en el ejecutor de Windows por esperar un tiempo fijo en lugar de una señal.

## Edición

- **16. Plantillas de transición y de efecto.** Se aplican con los valores de fábrica: sin miniatura animada ni edición en el inspector (D-064).
- **18. Alcance del rizado en Transcripción.** El panel usa siempre la pista, no el alcance elegido en la línea de tiempo (D-061).
- **33. Recuperar texto con audio externo.** Copia la velocidad del audio al video y solo encuentra video del mismo archivo (D-061).
- **34. «Mostrar lo quitado» con planos intercalados.** No muestra el texto cortado si entre los dos clips hay uno de otro medio (D-061).
- **50. «Detectar ritmo» con muy pocos pulsos.** Con 4 pulsos (una voz) deja aplicar igual y no avisa (`AnalysisChoices.cs`).
- **46. Miniaturas del proyecto anterior.** Al abrir otro proyecto, una pista se pintó un rato con una tira del anterior. Visto en proyectos de prueba que repiten ids; falta confirmarlo con proyectos reales.
- **57. Dos guardados a la vez desde equipos distintos.** El mutex solo protege dentro de un mismo Windows: en Linux o sobre una carpeta de red puede quedar el último sin avisar (`ProjectSerializer.SaveIfUnchanged`). Haría falta un archivo de bloqueo junto al proyecto.

## Intercambio

- **19. Informe de pérdidas en el hilo de interfaz.** La escritura ya va aparte; la copia del proyecto y el resumen del diálogo, no (`InterchangeService.Preview`).
- **37. Volver a vincular un medio provisional** desplaza todos sus clips, también los que se añadieron después a mano.
- **8. FCP 7 XML (xmeml).** Ampliación opcional (D-062).

## Render, caché y rendimiento

- **13. Calcular el render en caché** va a 19,3 cuadros/s en 1080p; el objetivo es 60. Domina la entrega y el cierre de `ffmpeg.exe` (D-060).
- **14. Cuadros tarde por número y no por huella.** Tras un rizado, el modo inteligente sigue calculando zonas que ya cambiaron.
- **15. «Calcular de entrada a salida» se cancela al editar** en vez de volver a encolar los tramos.
- **31. La previsión recorre la secuencia entera** en lugar de empezar por lo visible, y las transiciones no suman coste (`RenderCacheScan.cs`).
- **43. El flujo óptico no cuenta en la previsión** de tramos pesados (`RenderCacheScan.Classify`).
- **12. Texturas libres del interpolador.** Ocupan `RenderTargetPool` hasta 240 cuadros y `Rent` no puede desalojarlas.
- **39. HDR por adaptador y no por monitor.** Se miran todos los monitores, no el de la ventana (`CompositionSwapChain.HasHdrOutput`, `GpuDevice.MaxOutputBitsPerColor`).
- **5. Envío a la GPU con 8 capas.** Subió un 21 % al pasar a `IGpu` (+0,025 ms por cuadro); aceptado, sin afinar.
- **6. Código repetido** entre `FrameInterpolator` y `SurfaceInterpolator`, y entre los rasterizadores de `IGpu`.

## Colaboración

- **52. Comparar el proyecto en cada paso.** `SharedState.Capture` lo serializa entero: 14 ms con 500 clips y 124 ms con 5 000 (Debug), frente a un objetivo de 2 ms. Falta medir también el registro en disco de cada paso con un proyecto grande.
- **53. LUT y máscaras de archivo.** Core define la conversión `file:` ↔ `blob:` (`IBlobMap`), pero la app no la implementa: la referencia viaja vacía. El análisis de estabilizar y los medios generados tampoco viajan.
- **Choque con un cambio ajeno.** `ConvergeToConfirmed` aparta todos los pendientes, también los independientes. Está decidido conservarlos, como ya se hace con «ya-confirmado». Cuidado con los envíos que esperan reserva (`_generation`).
- **«Pedir la pista».** Si confirmar un arrastre tarda más de 1 s, quien la pidió puede ver «Ya puedes editar» y chocar un instante después.
- **`PeerLayer`** tiene un temporizador de 66 ms encendido aunque no haya sala.
- **Avisos.** Falta el parpadeo en la barra de tareas cuando alguien pide entrar con Rodaje minimizado, la confirmación al rechazar a alguien y juntar en uno los avisos repetidos de un mismo choque.
- **Límites.** Falta un presupuesto de memoria acumulado entre parches, reutilizar capturas entre peticiones, cancelar si el solicitante se va y una cuota para los archivos de `compartido`. La copia inicial valida el proyecto varias veces.
- **«Busca tus archivos»** crea una fila por medio en vez de una lista virtual (`MediaSearchDialog`).
- **Diagnóstico.** Revisar rutas locales en los mensajes y registros, y las tareas de interfaz que fallan sin pasar la sesión a fallida (`CollabEngine`).
- **Estructura.** Mover `OverPublicRelay` a `DirectShare` y unir `Throttled` con `ThrottledProgress`.
- **Guía.** Falta una página en `docs/guia/` para abrir una sala, invitar y entrar.
- **Cambios que no entraron.** Si se pierde el acuse del autor, un cambio que ya conservó o descartó vuelve a aparecer al reenviarse: solo se descartan los repetidos que siguen en la lista (`UnsettledChanges.Add`).
- **Muchos cambios separados.** Sala admite a un invitado 40 mensajes seguidos y luego 20 por segundo, y lo echa si insiste. Entregar o acusar más de unos 100 cambios separados de una vez podría expulsarlo (`SendSeparatedAsync`, `OnRecoveryDirect`). Visto al leer el código, sin reproducir.
- **Roles.** El validador de Rodaje no comprueba el rol del autor: depende de que Sala corte antes a quien solo mira.

## Por medir

- **1. Material real de 120 y 240 fps en 4K.** La saturación por muchos keyframes está resuelta y el material sintético en 1080p va holgado (`rendimiento-keyframes.md`); falta material de cámara y la reproducción completa.
- **4. Arranque.** De la 1.0.3 a la 1.0.4 la ventana lista pasó de 709 a 788 ms en caliente y la CPU con 3 capas subió un 22 %. Falta saber qué lo suma (`build\medir-arranque.ps1`).
- **21 y 45. CinemaDNG en HDR con metraje real:** peso por cuadro, tasa, y que ningún cuadro del proxy se desplace medio cuadro (`hdr.md`).
- **7. Revelado RAW en la GPU:** milisegundos por cuadro en la RTX 3050 (`hdr.md`).
- **28. Plantillas de movimiento:** pérdidas al arrancar con dos capas y al reproducir cuatro en 1080p60 ([tabla 2.4](propuestas/plantillas-movimiento.md#24-rendimiento-cifras-objetivo)).
- **30. Flujo óptico** en 1080p a 0,25× y 60 fps, y exportando por WARP.
- **41. Transcribir un medio entero** y reproducir con el panel abierto, en la RTX 3050 y en WARP.

## Pruebas que faltan

- **22. Render en Vulkan:** 114 pruebas omitidas atadas a D3D11.
- **42. Oclusión en flujo óptico:** la prueba actual también pasa con mezcla.
- **44. Ida y vuelta de 24 h en `SmpteTimecode`:** 1,8 s en un equipo cargado; el objetivo es 1 s.
- **51. Teclado:** Espacio sobre un botón con foco, F2 desde el buscador y el asa de fundido.
- **26. Contrato del mosaico RAW** en un solo sitio, compartido por `modulo-raw` y el editor.
- **Colaboración** entre equipos reales con carga, memoria agotada, puntos de reanálisis y cuotas de Sala.

## Aparcado

- **Linux, fases 9 y 10:** GPU completa y AppImage. Defectos conocidos en [`linux-y-mac/mac-y-linux-fase8.md`](linux-y-mac/mac-y-linux-fase8.md): el tiempo del transporte fijo en 0:00.000, `LineGeometry` sin implementar en Uno (48 usos), tamaño de ventana fijo, diálogos de archivo que congelan el repintado y el visor copiando por la CPU. Medido en un Ryzen 3 3200G: interfaz lista en 0,8-0,9 s, 25 ms por cuadro en 1080p (p95 42), entre 2 y 14 cuadros perdidos al reproducir 20 s, con casi dos núcleos ocupados, y un 10 % de un núcleo con un clip abierto y quieto.
- **Linux, detalles:** fuentes del sistema sin fontconfig, métricas `hhea` en las fuentes sin `USE_TYPO_METRICS` (`TitleFontSet.cs`), texto solo de izquierda a derecha, nombres de teclas en inglés, leve aliasing al reducir a menos de 0,5× con Vulkan y cierre de PulseAudio sin confirmación.
- **Mac, fase 11:** exige cuenta de desarrollador de Apple para firmar. El descubrimiento por red local de Sala no se ha probado en un Mac real.
- **`modulo-raw` en Linux y macOS:** hay que compilar LibRaw en la CI.
- **Revelado RAW en tiempo real** sobre la línea de tiempo: sin plan; hoy se importa a un intermedio.
