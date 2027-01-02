# Registro de decisiones

Este registro guarda el porqué de cada elección importante de Rodaje. Una decisión no se borra cuando cambia: se marca como sustituida y otra explica el cambio.

**Estado.** Vigentes: D-003 a D-014, D-016 a D-029 y D-031 a D-043 (D-017 la amplía D-019; D-028 la corrige D-033 en la parte de 9:16; D-029.1 la amplía D-039). Sustituidas: D-001 (por D-014), D-002 en la licencia y D-030 (por D-032), D-015 en el visor (por D-022) y en la caché (por D-017), D-045 a D-049 (por D-069).

---

## D-001. Nombre: FotoToma (9 de octubre de 2026). Sustituida por D-014

El nombre de trabajo «FotoShot» quedaba a una letra de Photoshop y ya existían apps llamadas «PhotoShot»; pasó a FotoToma, que después se cambió por Rodaje.

## D-002. Repositorio propio y licencia inicial MIT (9 de octubre de 2026). Licencia sustituida por D-032

- **Decisión.** Repositorio `Dathinel/rodaje` con el fondo legal completo desde el principio (`LICENCIAS.md`, `THIRD-PARTY-NOTICES.txt`, `docs/legal/legal.md`). La licencia inicial fue MIT; nunca se publicó con ella.
- **Vigente.** El código de proyectos GPL ajenos (Kdenlive, Shotcut, Olive) solo se estudia, nunca se copia ([legal.md](legal/legal.md), «Sala limpia»).

## D-003. Stack: .NET 10 LTS con WinUI 3 (9 de octubre de 2026)

- **Decisión.** C# sobre .NET 10 (LTS) con interfaz WinUI 3 (Windows App SDK). Lo decisivo es `SwapChainPanel`, que muestra una cadena de intercambio de Direct3D 11 dentro de la interfaz sin copias. Solo se escribe C++ donde una medición demuestre que C# no alcanza.
- **Por qué.** WPF integra D3D11 mediante `D3DImage` (pensado para D3D9, con copias); Avalonia presenta D3D11 de forma menos directa y su ventaja multiplataforma no aplica; C++ con Qt 6 rinde más, pero es más lento de escribir para una sola persona y trae las obligaciones de Qt; Rust tiene un ecosistema de interfaz inmaduro en Windows; Python no da el rendimiento ni el empaquetado nativo.
- **Consecuencia.** El programa queda ligado a Windows. Los binarios del Windows App SDK se redistribuyen bajo los términos de licencia de Microsoft, no bajo la GPLv3 ([legal.md](legal/legal.md), punto b).

## D-004. Entrega autocontenida con Native AOT (9 de octubre de 2026)

- **Decisión.** Rodaje se publica autocontenido con Native AOT: código máquina, arranque rápido y sin runtime de .NET instalado. El núcleo es compatible con AOT (sin reflexión, JSON por generador de código). Si una biblioteca necesaria no lo es, se recurre a ReadyToRun autocontenido.
- **Por qué.** Se busca un ejecutable que funcione al copiarlo, sin instalar nada. La publicación dependiente del framework exige instalar .NET; MSIX necesita firma de confianza o modo desarrollador.
- **Consecuencia.** Algunas bibliotecas con reflexión quedan fuera o necesitan configuración. El aviso del runtime de .NET viaja con `Rodaje.exe` (`THIRD-PARTY-NOTICES.txt`). La v1 se entrega como zip portable y, además, con un instalador por usuario opcional ([arranque-y-distribucion.md](arranque-y-distribucion.md)).

## D-005. Entorno propio en `.entorno\` (9 de octubre de 2026)

- **Decisión.** El SDK de .NET 10.0.403 se descarga a `.entorno\dotnet` con `build\preparar-entorno.ps1`, que verifica el SHA-512 publicado por Microsoft. La versión se fija en `global.json`; la caché de NuGet también vive en `.entorno\` y la restauración usa archivos de bloqueo. Solo `git` y `gh` son globales.
- **Por qué.** Un SDK global mezclaría versiones entre programas. Un contenedor sería excesivo para una aplicación de escritorio.
- **Consecuencia.** La primera ejecución descarga unos 280 MB. `.entorno\` no se versiona; se versiona el script que lo reconstruye.

## D-006. FFmpeg como DLL compartidas LGPL cargadas dinámicamente (9 de octubre de 2026)

- **Decisión.** Se usan las compilaciones `lgpl-shared` de BtbN (https://github.com/BtbN/FFmpeg-Builds), sin libx264 ni libx265 y con `--enable-version3`: la licencia efectiva es LGPL v3. Las DLL se cargan con FFmpeg.AutoGen (MIT). H.264 y HEVC se codifican por GPU o con Media Foundation, nunca con libx264.
- **Por qué.** FFmpeg es la única opción realista para leer casi cualquier formato. Una compilación GPL sería compatible con la GPLv3 de Rodaje, pero metería código GPL ajeno en la distribución (lo que impide conceder el permiso para complementos sobre esa parte, D-032) y los codificadores x264 y x265, con su exposición a patentes. Compilar uno propio cuesta mantenimiento; Media Foundation sola cubre menos formatos; libmpv, ver D-012.
- **Consecuencia.** Hay que cumplir la lista LGPL de [legal.md](legal/legal.md): DLL sin renombrar, fuente exacta u oferta escrita, línea de configuración, créditos y sin prohibir la ingeniería inversa de esa parte. El FFmpeg GPL de gyan.dev es solo herramienta de desarrollo y nunca va a `dist\`.

## D-007. Unidad de tiempo: ticks de 1/705 600 000 s (9 de octubre de 2026)

- **Decisión.** Todo el tiempo del modelo es un entero de 64 bits en ticks de 1/705 600 000 s (la idea de los «flicks»), divisible por las cadencias habituales, incluidas las NTSC (1000/1001), y por las frecuencias de audio de 8 a 192 kHz. Cubre más de 400 años.
- **Por qué.** `double` acumula errores; los cuadros atan el proyecto a una cadencia y no representan bien el audio; los racionales de Olive son exactos pero cuestan más en cada operación.
- **Consecuencia.** Convertir a cuadros y muestras son divisiones enteras exactas. Una cadencia exótica se redondea al tick más cercano, documentado en el código.

## D-008. Posiciones explícitas, huecos implícitos y grupos de enlace (9 de octubre de 2026)

- **Decisión.** Cada clip guarda su inicio en la línea de tiempo y el espacio entre clips no es un objeto. Los clips que se mueven juntos (video y su audio) comparten un grupo de enlace. Los fotogramas clave van en tiempo de la fuente, así que recortar el inicio no desplaza la animación respecto al contenido.
- **Por qué.** La posición implícita de MLT dificulta la colocación libre (OpenShot usa posiciones explícitas), y los fotogramas clave relativos al clip se desplazan al recortar y sorprenden al usuario.
- **Consecuencia.** El ripple es una operación explícita que mueve los clips posteriores, y el validador comprueba que no haya solapamientos dentro de una pista.

## D-009. Deshacer con instantáneas completas de la secuencia (9 de octubre de 2026)

- **Decisión.** Cada operación es un comando tipado que guarda una copia profunda de la secuencia antes de ejecutarse; deshacer la restaura, y un fallo a mitad de camino también. Los comandos de un gesto continuo llevan una clave de fusión y se funden en un solo paso.
- **Por qué.** Las inversas escritas a mano (Shotcut), las lambdas de hacer y deshacer (Kdenlive) o las diferencias de JSON (OpenShot) fallan de forma sutil cuando una operación olvida registrar algo.
- **Consecuencia.** Cuesta memoria: kilobytes por paso con cientos de clips, con un límite configurable (500 pasos por omisión). Si pesa demasiado con proyectos grandes, el siguiente paso es copiar solo las pistas que la operación tocó.

## D-010. JSON con `schemaVersion` entero y guardado atómico (9 de octubre de 2026)

- **Decisión.** El proyecto es JSON legible con `schemaVersion` entero; al abrir uno antiguo se encadenan migraciones de versión en versión, cada una con pruebas y archivos de ejemplo. El guardado escribe un temporal, lo vacía a disco, conserva el anterior como `.bak` y reemplaza el original de forma atómica.
- **Por qué.** OpenShot sufrió por comparar versiones como cadenas y Olive acumuló un serializador por versión; un corte de luz no debe dejar un proyecto a medias. Un binario sería opaco y SQLite excesivo para un documento que se carga entero.
- **Consecuencia.** Un archivo de una versión más nueva que el programa se rechaza con un mensaje claro en vez de abrirse a medias ([formato-proyecto.md](formato-proyecto.md)).

## D-011. Identificadores en inglés, documentación y mensajes en español (9 de octubre de 2026)

- **Decisión.** Tipos, métodos, propiedades y campos del JSON en inglés; documentación, comentarios, mensajes al usuario, commits e interfaz en español.
- **Por qué.** El ecosistema de .NET está en inglés y mezclar idiomas en los nombres dificulta leer el código junto a sus API; el proyecto se piensa y se usa en español.
- **Consecuencia.** Si la interfaz se traduce algún día, los textos ya están separados del código.

## D-012. libmpv solo como visor opcional de fuentes (9 de octubre de 2026)

- **Decisión.** La vista previa de la línea de tiempo usa el compositor propio. libmpv solo podría usarse, opcionalmente, para ver un archivo de origen suelto y con una compilación LGPL verificada.
- **Por qué.** libmpv reproduce un archivo, no compone pistas con efectos y transiciones, y sus compilaciones habituales para Windows suelen incluir componentes GPL.
- **Consecuencia.** El trabajo de rendimiento de la reproducción se concentra en el motor propio.

## D-013. Interop nativo para la reproducción (9 de octubre de 2026)

- **Decisión.**
  - FFmpeg se usa con `FFmpeg.AutoGen.Bindings.DynamicallyLinked` 9.0.1.1. Las DLL se cargan por ruta absoluta con `NativeLibrary.SetDllImportResolver`, para no tomar nunca una FFmpeg GPL del PATH.
  - Direct3D 11 y DXGI se usan con `TerraFX.Interop.Windows`.
  - El audio sale por un WASAPI propio con `[GeneratedComInterface]`, y el reloj maestro es `IAudioClock::GetPosition` interpolado con QPC.
- **Alternativas.** Vortice funciona, pero SharpGen produce las advertencias IL2067 e IL2072 con AOT. La posición de XAudio2 avanza en saltos de 10 ms, insuficiente para el reloj maestro. NAudio es compatible con AOT, pero no da marca de tiempo QPC.
- **Consecuencia.** La API de TerraFX trabaja con punteros crudos, así que el motor la envuelve en clases propias.

## D-014. Nombre: Rodaje (9 de octubre de 2026; sustituye a D-001)

- **Contexto.** «FotoToma» no sonaba a editor de video.
- **Decisión.** El programa se llama **Rodaje**: repositorio `Dathinel/rodaje`, espacios de nombres `Rodaje.*`, extensión de proyecto `.rodaje` y variables de entorno `RODAJE_*`. Los paquetes de contenido usan la extensión neutral `.paquete`, porque el formato se comparte con otros programas.
- **Alternativas.** Claqueta se parece a «Claquette», un editor de video para Mac y Windows. Montaje se parece a «Montaj», un editor para Mac e iPhone. Fotograma y Encuadre no tenían conflictos, pero se prefirió Rodaje.
- **Consecuencia.** El nombre está reservado en `TRADEMARK.md`, pero no registrado; la búsqueda de marcas y el registro están en [pendientes-legales.md](legal/pendientes-legales.md).

## D-015. Conversión de color en shader y caché de 2 × adelanto (9 de octubre de 2026). Visor sustituido por D-022; caché, por D-017

- **Decisión vigente.** La conversión NV12/P010 a RGB (BT.601, BT.709 o BT.2020, rango limitado o completo según declare el cuadro o el flujo; sin declarar, BT.601 hasta 576 líneas y BT.709 por encima, y rango completo solo en los formatos `yuvj`) se hace en un pixel shader que lee la capa del arreglo de texturas del decodificador con dos vistas (Y y UV), sin copias. El shader se compila al arrancar con `d3dcompiler_47.dll`, que viene con Windows desde 8.1: compilar Rodaje no depende del Windows SDK, cuesta unos milisegundos al abrir y es compatible con Native AOT.
- **Audio.** Se decodifica por delante en un hilo propio (`BufferedAudioSource`), para que el hilo de WASAPI solo copie memoria; si algo llega tarde se descarta en vez de sonar desplazado.
- **Histórico.** La ventana Win32 de prueba se retiró (D-022). La caché LRU necesitaba al menos `2 × adelanto + 2` cuadros para no expulsar lo adelantado antes de mostrarlo (59 seeks y 1733 cuadros decodificados en 10 s de un H.264 a 23,976 fps, frente a 4 y 280 después); la caché por urgencia de D-017 lo corrigió de fondo.
- **Consecuencia.** HDR (BT.2020, PQ, HLG) queda fuera.

## D-016. Compositor: `Rodaje.Render` con destino RGBA16F y mezcla en el espacio del video (9 de octubre de 2026)

- **Contexto.** Hace falta componer varias capas por cuadro a tamaño de secuencia, para presentarlas, leerlas como miniaturas o codificarlas.
- **Decisión.**
  - `Rodaje.Render` (sobre `Rodaje.Media` y `Rodaje.Playback`) tiene `Compositor`, `Presenter` y `GpuTimer`, además de `YuvRange`, `YuvToRgb`, `VideoLayout` y `ShaderCompiler`.
  - Cada capa es un cuadrilátero con cuatro vértices calculados en la CPU (`LayerLayout`: ajuste «contain» y después escala, rotación horaria y desplazamiento en píxeles de la secuencia). El pixel shader convierte Y'CbCr con la matriz y el rango de la capa, recorta el relleno del decodificador y mezcla con «over» premultiplicado.
  - Los bordes se suavizan con la distancia al lado en píxeles de destino, con el cuadrilátero un píxel más grande: un borde alineado queda nítido y uno girado no muestra escalones, sin MSAA.
  - El destino es `R16G16B16A16_FLOAT` por defecto: conserva los 10 bits de P010, no redondea a 8 bits en cada capa translúcida y deja lugar a la mezcla en luz lineal. `Rgba8Unorm` queda como opción.
  - La mezcla se hace sobre los valores con la curva del video, no en luz lineal: una opacidad de 0,5 promedia los códigos, como en la mayoría de editores en 8 bits.
  - El muestreo es bilineal sobre el plano del decodificador, sin mipmaps; el presentador genera los mipmaps de la composición cuando la ventana es más pequeña.
  - La relación de aspecto del píxel y la rotación de los metadatos llegan por `SourceGeometry`, porque `LayerFrame` todavía no las trae.
- **Alternativas.** RGBA8 usa la mitad de memoria y unos 0,15 ms menos con 8 capas a 1080p, pero pierde precisión con P010 y con capas translúcidas apiladas. La mezcla en luz lineal es más correcta físicamente, pero cambia el aspecto que el usuario espera; se deja para los modos de fusión. MSAA cuadruplica la memoria del destino y no resuelve el aliasing de la textura.
- **Consecuencias.**
  - Cifras en una RTX 3050 Laptop, en el peor caso de capas NV12 de 1080p a pantalla completa (mediana de 200 cuadros):

    | Capas | RGBA16F | RGBA8 |
    |---|---|---|
    | 1 | 0,10 ms | 0,05 ms |
    | 2 | 0,19 ms | 0,10 ms |
    | 4 | 0,36 ms | 0,19 ms |
    | 8 | 0,53 ms | 0,37 ms |

    Incluso con 8 capas, componer usa menos del 4 % de los 16,7 ms de un cuadro a 60 fps. Con efectos el camino rápido no cambia (8 capas 1080p: 0,54 ms), y 3 capas 4K con color, LUT, desenfoque y superponer cuestan 2,7 ms.
  - Reducir una capa a menos de la mitad produce aliasing, hasta que haya proxies o un filtro de varias muestras.
  - Cuando el motor ponga el SAR y la rotación en `LayerFrame`, el parámetro `geometry` de `Compositor.Render` se puede retirar.

## D-017. Motor de secuencia: `TimelineSession` con caché por urgencia y pre-roll por pista (9 de octubre de 2026; ampliada por D-019)

- **Decisión.**
  - `TimelineSession` (`src/Rodaje.Engine/Timeline`) reproduce una secuencia completa a partir de una instantánea inmutable (`TimelinePlan`) que se reconstruye con `Reload`/`Invalidate` sin mover ni detener el reloj. El reloj maestro es el dispositivo de audio, que suena la mezcla de todas las pistas.
  - Los decodificadores se abren en su propio hilo la primera vez que hacen falta y se cierran tras un tiempo sin uso (D-019 permite varios por medio).
  - Una sola caché de cuadros con presupuesto global y tope por origen. Expulsa primero lo que ninguna capa necesita y después lo que se mostrará más tarde; la urgencia es el tiempo que falta para mostrar cada cuadro, así que cerca de un corte el pre-roll le gana al adelanto lejano.
  - Pre-roll: 0,5 s antes de cada corte se decodifican los primeros 6 cuadros del clip siguiente de la pista.
  - El audio se mezcla por delante en un hilo (`AudioMixer` sobre `BufferedAudioSource`), exacto a la muestra en los bordes de los clips, con un limitador suave (identidad hasta 0,9 y tanh hasta 1). Tras una edición se conservan 50 ms ya mezclados y el resto se vuelve a mezclar.
- **Alternativas.** Un `PlaybackScheduler` por capa reutiliza código, pero no permite un presupuesto global ni repartir un decodificador entre capas.
- **Consecuencia.** Con un presupuesto muy justo la caché degrada a cuadros tarde, nunca a decodificar sin fin.

## D-018. Dirección de la interfaz (9 de octubre de 2026)

- **Decisión.** La interfaz sigue la maqueta aprobada:
  - **Distribución:** riel de íconos con biblioteca a la izquierda, reproductor al centro, propiedades a la derecha y línea de tiempo abajo (al estilo de CapCut).
  - **Pista principal magnética**, que se puede desactivar.
  - **Barra de la línea de tiempo** (al estilo de Vegas): herramientas normal, envolvente, selección y zoom; ajuste; ripple automático con tres modos; fundido cruzado automático; bloquear envolventes e ignorar grupos; cortar y recortar inicio o final en el cursor; marcadores y regiones.
  - **Inspector como editor de keyframes:** cada parámetro tiene un rombo y una curva, y «Guardar como transición» la deja lista para publicarla como paquete.
  - **Atajos:** una página con búsqueda, cambio de tecla con un clic, intercambio cuando hay conflicto y varios estilos (nombres en D-023).
  - **Gestor de complementos:** paquetes y módulos de IA, cada uno en su propio repositorio de `Dathinel`, con los programas en los que funciona.
  - **Estética:** paleta grafito, acento naranja, esquinas casi rectas (2 px) y transiciones de 60 ms para que se sienta rápida.
- **Por qué.** La facilidad de un editor de consumo con un toque profesional, y extras que se instalen aparte y sirvan a varios programas.

## D-019. Presupuesto de VRAM, varios decodificadores por medio y proxies (10 de octubre de 2026)

- **Contexto.** Con cuatro pistas 4K HEVC y cortes cada 3 s se midieron 3,7 GB de VRAM en una GPU de 4 GB: cada decodificador reservaba unas 52 superficies, la caché de 512 MB vivía dentro de esos pools y no acotaba nada, y los decodificadores viejos seguían abiertos 5 s. Un mismo archivo en varias pistas compartía un decodificador que iba y venía con seeks.
- **Decisión.**
  - Un presupuesto de VRAM para los pools de D3D11VA (3/8 de la VRAM dedicada: 1,5 GB en 4 GB; configurable). Cada pool cuenta sus referencias, 5 superficies retenidas fuera de la caché, 3 de búferes de NVDEC y su caché. El tamaño de la caché de cada decodificador se decide al crear su pool, repartiendo el presupuesto entre una capa visible y dos de pre-roll.
  - Referencias según el nivel del flujo (H.264 anexo A, HEVC A.4.2), no las 16 del peor caso: en 4K HEVC nivel 5.1 el pool baja de 17 a 7 superficies de referencia.
  - Para abrir un decodificador se cierran primero los que nadie usa. El pre-roll y las pistas ocultas no pasan del presupuesto; una capa visible sin decodificador sí, y se cuenta. Con muchos abiertos, el tiempo de inactividad baja a la cuarta parte.
  - Hasta 4 decodificadores por medio: las ventanas de un medio se agrupan en tramos y cada tramo va al decodificador que quedó más cerca. La caché es por medio (un cuadro sirve a cualquier capa).
  - Un cuadro adelantado que no cupo frena el adelanto de ese tramo, porque decodificar los siguientes obligaba a volver con un seek.
  - Cerrar un decodificador ocurre en un ejecutor de servicio: el hilo de la ventana nunca espera.
  - Un medio que no abre deja su capa vacía en vez de congelar el último cuadro del clip anterior, y se informa por capa.
  - La vista previa usa proxies (`UseProxies`: Auto, Always, Never) a través de `MediaSourceResolver`; cuando un proxy queda listo, la reproducción pasa a él sin cortes.
  - `PlaneViewCache` suelta las vistas de un decodificador cerrado en el cuadro siguiente y las que llevan 2 s sin usarse.
- **Resultado** (RTX 3050 Laptop, cuatro pistas a 60 Hz durante 24 s, seis archivos HEVC con cortes cada 3 s): en 4K el pico de VRAM pasó de 3708 a 1417 MB (presupuesto 1485), los refrescos tarde de 359 a 14 y la peor espera de una capa de 483 a 134 ms, con 89 % de pre-roll a tiempo; en 1080p, 100 % de pre-roll y 0 tarde con 1003 MB. Un archivo en cuatro pistas con 2 s de desfase pasó de 3285 refrescos tarde a 0.
- **Consecuencia.** En 4K el presupuesto deja cuatro capas y dos pre-roll: si en un mismo corte entran más medios nuevos, alguno llega un poco tarde. Los saltos de más de 50 ms con cuatro capas 4K vienen de la GPU repartida entre cuatro flujos de NVDEC, no del motor; para eso están los proxies.

## D-020. Línea de tiempo: marcadores en el formato, gestos que se funden y dibujo con XAML reciclado (10 de octubre de 2026)

- **Decisión.**
  - **Formato 2.** Las secuencias tienen `markers` y `regions`. El modo de ripple «pistas, marcadores y regiones» es `RippleScope.AllTracksAndMarkers`: lo que cae dentro de un tramo que se cierra queda en su inicio y una región vacía se borra.
  - **Gestos.** Dentro de un grupo del historial los comandos con la misma clave se funden: un arrastre ejecuta un paso por movimiento para que el reproductor lo vea en vivo, pero guarda una sola copia antes y otra después.
  - **Pista principal magnética.** Reordenar es `ReorderOnMainTrack`; entrar o salir de ella abre o cierra el hueco también en las pistas de los enlazados, así el audio no se desincroniza.
  - **Dibujo.** Elementos de XAML reciclados en una ventana de tres anchos de pantalla, no Win2D ni una cadena de intercambio propia: es apto para AOT, no suma dependencias y deja el texto y la accesibilidad a WinUI.
- **Por qué.** Arrastrar debe sentirse inmediato y deshacerse de una vez; el ripple con marcadores necesitaba guardarlos en el formato.
- **Consecuencia.** Desplazarse va a 60 cuadros por segundo con 200 clips; el zoom continuo queda en unos 45. Si hiciera falta más, el siguiente paso es dibujar las pistas con `SpriteVisual` de composición, como los medidores.

## D-021. Miniaturas en la CPU y formato `.paquete` (10 de octubre de 2026)

- **Decisión.**
  - **Miniaturas por software.** Un `ThumbnailDecoder` propio en la CPU, sin filtro de desbloqueo y saltándose los cuadros que no son referencia, con swscale a BGRA. En la GPU gastarían superficies del presupuesto de VRAM (D-019); en la CPU una miniatura 1080p sale en unos 50 ms, que alcanza.
  - **No exactas al cuadro.** Una miniatura muestra el último cuadro decodificado que no pasa del instante; la exactitud es cosa del reproductor.
  - **Rejilla de potencias de dos** para los instantes de una tira y **clases de alto** (32 a 256 px): al hacer zoom o desplazar se reutiliza casi todo.
  - **Caché en memoria y en disco** con la huella del original en la clave; un archivo que cambia no reutiliza nada viejo.
  - **`IClipVisuals` no bloquea nunca:** devuelve lo que hay, pide lo que falta y avisa con `Changed` en el hilo de la interfaz.
  - **`.paquete`** en una biblioteca sin dependencias (`Rodaje.Packages`), con manifiesto validado con `JsonDocument` (apto para AOT), instalación que nunca escribe fuera de su carpeta y referencias estables `paquete@versión/elemento` ([formato](formato-paquete.md)). Los módulos de IA se ejecutan con el protocolo de D-031.
- **Resultado.** Biblioteca con 200 medios 1080p: 60 cuadros por segundo al desplazar, sin ningún intervalo de más de 33 ms; portadas de la primera pantalla en 169 ms en frío y 107 ms con la caché en disco.

## D-022. Se retira el visor Win32 (10 de octubre de 2026)

- **Decisión.** Se borra la ventana Win32 de prueba (`src/Rodaje.Visor`) y sus pruebas: la app WinUI 3 ya reproduce, edita y mide (`build\app.ps1 -Medir N`) con el mismo motor y compositor. El código queda en la etiqueta de git `visor-fase3`.
- **Consecuencia.** Un solo ejecutable que mantener. D-015 y D-016 siguen valiendo para el motor y el render.

## D-023. Estilos de atajos con nombres propios (10 de octubre de 2026)

- **Decisión.** Los estilos de D-018 se llaman «Rodaje», «Ágil» y «Clásico» (`ShortcutPreset.Rodaje`, `Agile` y `Classic`). Ni la interfaz ni el código nombran otros programas; las referencias de experiencia de uso quedan en este registro. Los `atajos.json` y `ajustes.json` con los nombres anteriores se leen como Ágil y Clásico y se reescriben; un estilo desconocido vuelve a Rodaje sin dar por dañado el archivo.

## D-024. Restablecer un parámetro y quitar keyframes, con aviso (10 de octubre de 2026)

- **Decisión.**
  - **Restablecer.** Cada parámetro del inspector tiene su botón, y hay un «Restablecer todo». Sin keyframes, el parámetro vuelve a su valor de fábrica sin preguntar. Con keyframes, un aviso dice cuántos se borrarán, con «Quitar keyframes y restablecer» y «Cancelar» (el botón por defecto; Esc también cancela). El botón se apaga si el parámetro ya está en su valor y sin keyframes.
  - **Quitar keyframes** es una acción aparte, en el menú contextual del parámetro, con el mismo aviso: borra la animación y deja el parámetro fijo en el valor que se ve en el cursor.
  - Las dos son un solo comando del núcleo (`Edits.ResetParameters`) y un solo paso del historial.
- **Por qué.** Borrar una animación sin avisar es fácil de hacer sin querer y difícil de notar. Separar «quitar keyframes» de «volver al valor» evita confundir las dos cosas.
- **Consecuencia.** Un clic más cuando hay animación.

## D-025. Efectos, transiciones en el corte y formato 3 (10 de octubre de 2026)

- **Decisión.**
  - **Transiciones centradas en el corte y sin solapar clips.** Viven en la pista (`Track.Transitions`: `from`, `to`, `duration`, `parameters`, `options`); cada lado usa el material sobrante y, si no hay, congela el cuadro del borde. Seis propias (fundido cruzado, a color, barrido, empujar, zoom y desenfoque) y `rodaje.preset` para las de paquete, que cae a fundido cruzado si falta el paquete. `TransitionOps.Reconcile` corre al final de cada edición, dentro del mismo paso del deshacer.
  - **Texto y títulos** se deciden aparte (D-029).
  - **Paquetes solo con primitivas**, sin shaders propios: filtros y efectos se copian al proyecto (con `options.source`); LUT y transiciones se referencian.
  - **Registro estático** (`Rodaje.Core/Effects/EffectRegistry`) con códigos enteros estables, destino, etapa, parámetros (hasta 16, con valor por defecto y límites) y opciones, en `FrozenDictionary`, sin reflexión. Un tipo desconocido se conserva intacto.
  - **Formato 3:** `EffectInstance.Options`, `Track.Effects` (keyframes en tiempo de la secuencia) y `Track.Transitions`. La migración 2 → 3 convierte `rodaje.volume` lineal en `rodaje.audio` en dB; el volumen se guarda en `gainDb`, con −60 dB como silencio.
  - **Hacia la GPU:** `LayerFrame` suma `Effects` (`LayerEffect` con `EffectValues` en `InlineArray`, por valor), `Blend` (13 modos) y `Transition`; sin nada de eso es el camino rápido de siempre. Los recursos (LUT) se piden con `IEffectResources`, que nunca bloquea; el motor recibe el contenido de paquetes por `IEffectContent` y no conoce `Rodaje.Packages`.
- **Consecuencia.** Cambiar un código del registro rompe la tabla de la GPU: una prueba los fija.

## D-026. Velocidad como propiedad del clip y formato 4 (10 de octubre de 2026)

- **Decisión.**
  - **`Clip.Speed`** (`ClipSpeed`: `Rate` racional de 1/10 a 100, `Curve` lineal a tramos en centésimas de 0,1× a 10× con puntos en diezmilésimas de `Span`, `Offset`, `Reverse`, `Freeze`, `PreservePitch`, `FrameSampling`) y `Clip.Duration` guardada cuando hay velocidad. `rodaje.speed` queda reservado (código 8) y oculto; la migración 3 → 4 quita sus instancias.
  - **La curva vive en el tiempo de la línea de tiempo**, no en el del origen: así el origen recorrido es cuadrático por tramos y su inversa sale con una raíz entera, todo exacto en `Int128` (`RetimeMath`). Con la curva en el origen la duración sería un logaritmo.
  - **`ClipTimeMap` es la única puerta.** Calcula cada instante desde el ancla (`SourceIn`, o `SourceOut` en reversa) y `Offset`, con `⌊I(offset + τ)⌋ − ⌊I(offset)⌋`; el tramo del origen mide `⌈I(offset + D)⌉ − ⌊I(offset)⌋` y el validador exige que coincida. Dividir y recortar mueven `Offset`, así que ningún cuadro cambia. Fuera del clip (transiciones) sigue a la velocidad del borde. A 1× es la cuenta de siempre.
  - **Cotas:** `|Offset| + Duration ≤ 2^44` ticks (unas 6,9 h); numeradores hasta 2^104 y discriminantes hasta 2^112.
  - **Validador:** además de la velocidad, limita los parámetros de efectos y transiciones registrados a su rango y rechaza ids con caracteres de control.
  - **Motor:** `VideoClipPlan.TimeMap` y `AudioClipPlan.Retime` llevan el mapeo; `TimelinePlan` se parte en `Video` y `Audio`.
  - **Magnetismo al cambiar la velocidad:** en cualquier pista, si el clip se acorta (`SetSpeed`, `RateStretch`, `SetCurve`) el siguiente se une y la transición del corte se queda; si crece, respeta los huecos y solo empuja lo que pisa. `FreezeFrame` inserta y corre siempre. Los comandos reciben el `RippleScope` de la sesión. A 1× «mantener tono» no se toca.
- **Consecuencia.** Un clip con velocidad no puede pasar de unas 6,9 horas en la línea de tiempo.

## D-027. Inspector en secciones y tema grafito con más contraste (11 de octubre de 2026)

- **Contexto.** En las pruebas de uso, en Propiedades los nombres se solapaban con los números, la transformación se sentía llena y las capas de gris casi iguales (contrastes de 1,03 a 1,1:1 entre superficies y bordes a 1,2:1) se confundían.
- **Decisión.**
  - **Propiedades en secciones plegables:** «Posición y tamaño», «Opacidad y mezcla» (el modo de mezcla pasa aquí desde Filtros, porque es del clip) y «Audio». Una fila por parámetro con etiqueta de ancho fijo, puntos suspensivos y ayuda; restablecer y el rombo atenuados hasta pasar el ratón; la navegación de keyframes y la curva solo aparecen si el parámetro está animado. «Restablecer todo» y «Guardar como transición…» van al menú «⋯».
  - **Contraste medido (WCAG AA)** en `Palette.xaml`, sin tocar el acento: texto ≥ 4,5:1, texto secundario y desactivado ≥ 3:1, y bordes de controles ≥ 3:1 contra el panel. Superficies en escalones claros: fondo #101010, panel #1D1D1D, cabeceras #262626, controles #2C2C2C, encima #3A3A3A, pulsado #4A4A4A.
  - **Ajustes posteriores:** las pestañas nunca se cortan (íconos y, si hace falta, desplazamiento horizontal); el panel derecho arranca en 380 px y los laterales ceden con la ventana estrecha; los rombos de keyframes se ven siempre igual; Filtros, Velocidad y Transición usan las mismas secciones y filas que Propiedades, y las listas marcan lo elegido en gris.
- **Consecuencia.** Más bordes visibles en toda la app. Con el panel en 320 px cada parámetro ocupa dos líneas; desde 340 px, una.

## D-028. Exportación: tubería a `ffmpeg.exe` y solo codificadores LGPL en la app (11 de octubre de 2026; la parte de 9:16, corregida por D-033)

- **Decisión.**
  - **Rendimiento, elegido en el diálogo cada vez** (`ExportSettings.Performance`): «Alto rendimiento (menor tiempo)», con prioridad normal o alta y la vista previa en pausa o al mínimo, o «Bajo rendimiento (app más fluida)», con prioridad baja para seguir editando.
  - **Camino del cuadro:** `Project.Clone()` → `OfflineTimeline.Render(frame)` (exacto, sin reloj ni proxies) → `Compositor` a resolución completa → `ExportFrameConverter` → `IExportSink.WriteVideo`. La exportación usa un `GpuDevice` propio con su hilo y su presupuesto de VRAM; con menos de 4 GB la vista previa pasa a proxies y a mitad de resolución mientras exporta.
  - **Y'CbCr en la GPU:** `ExportFrameConverter` escala, ajusta la forma, convierte R'G'B' → Y'CbCr y deja el cuadro en un anillo de texturas `Staging`; a la CPU baja ya en NV12/P010 o en planos, nunca en RGBA. BT.709 de rango limitado (BT.601 en SD), croma 4:2:0 «left» y tramado al bajar a 8 bits; 10 bits SDR con P010. Sin HDR.
  - **Tasa constante:** el cuadro `n` sale en `n / FrameRate` de la secuencia; nada de VFR.
  - **Audio a un temporal:** `OfflineAudio` escribe la mezcla del rango en un WAV antes del video; así no hay dos tuberías que se bloqueen entre sí y el audio se prueba muestra a muestra.
  - **Salida por tubería a `ffmpeg.exe`** (el mismo exe LGPL verificado de los proxies, dentro de un Job Object): `rawvideo` por la entrada estándar, el WAV como segunda entrada, `-progress` para el avance, escritura atómica (`.rodaje-tmp` y renombrar), espacio en disco comprobado y limpieza tras un corte de luz.
  - **Codificadores:** H.264 y HEVC solo por GPU (NVENC, AMF, QSV) o por Media Foundation; la CPU exporta AV1 (SVT-AV1) y VP9 (libvpx); maestros ProRes, FFV1 y DNxHR; audio AAC (preferido `aac_mf`, además `aac`), Opus, MP3 (LAME), FLAC y PCM. kvazaar y OpenH264 quedan fuera de los valores por defecto (`InDefaults = false`): solo se usan si el usuario los elige. x264 y x265 van en el complemento GPL aparte (`rodaje-codificadores-gpl`, D-034), con su propio `ffmpeg.exe` y la misma tubería.
  - **Contrato.** `Rodaje.Media/Export` (`IExportSink`, `ExportVideoFrame`, formatos, color, 16 contenedores, `EncoderSpec` con capacidades y `ExportCompatibility`, la matriz contenedor × códec × píxel × perfil × audio con el motivo de cada rechazo); `Rodaje.Engine/Offline` (`OfflineTimeline`, `OfflineAudio` con sonoridad EBU R128); `Rodaje.Render/Export` (`ExportFrameConverter`); y `Rodaje.Export`, sin interfaz (`ExportSettings`, `ExportRequest`, `ExportPreset`, `ExportProgress`, `ExportJobState` y `ExportSettingsValidator`). Detalle en [arquitectura/exportacion.md](arquitectura/exportacion.md).
- **Consecuencias.** La exportación necesita `ffmpeg.exe` junto a las DLL, igual que los proxies. La tubería cuesta una copia por cuadro a la CPU (a 4K60 unos 750 MB/s); un prototipo movió 2,8–3,8 GB/s a 4K y dio 250–290 fps sin codificar con 3 capas 1080p, así que no hace falta enviar la textura directa a NVENC. Un equipo sin GPU compatible ni Media Foundation (Windows N) no exporta H.264: se le ofrece AV1 o VP9.

## D-029. Texto y títulos (11 de octubre de 2026)

- **Decisión.**
  1. **Animación del bloque entero** en la v1; por letra o palabra, más adelante.
  2. **Fuentes empaquetadas** (paquete `rodaje-fuentes`, unas 10 familias OFL o Apache sin modificar), solo de paquetes que instala la persona.
  3. **Entrada y salida pegadas a los bordes del clip** (siguen al recorte), con «convertir en keyframes» opcional; al dividir, los bordes internos quedan sin animación.
  4. **El proyecto guarda una copia del estilo:** actualizar un paquete no cambia los títulos de proyectos existentes, igual que con los filtros.

## D-030. Licencia PolyForm Noncommercial (11 de octubre de 2026). Sustituida por D-032

Se pasó de MIT a una licencia no comercial para impedir la venta por terceros. Se descartó el mismo día porque no es código abierto y deja zonas grises de «uso comercial». Nunca se publicó con ella. Los repositorios de contenido siguieron en CC0.

## D-031. Módulos de IA: protocolo v1, análisis en la app y descarga firmada (11 de octubre de 2026)

- **Decisión.**
  - **Protocolo v1** en `src/Rodaje.Modules.Protocol` — movido a `externo/sala/src/Rodaje.Modules.Protocol` (submódulo del repositorio `Dathinel/sala`) en la integración del 18-nov — (sin referencias a Rodaje, AOT, compartible entre programas): marco de 4 bytes + JSON UTF-8 de hasta 1 MiB con `type`; mensajes `hello`, `welcome`, `invoke`, `progress`, `result`, `error`, `cancel`, `ping`, `pong`, `log` y `shutdown` con `JsonSerializerContext`; negociación de versión por rango, capacidades en `welcome`, avance limitado a uno cada 50 ms, cancelación confirmada con 2 s de gracia y muerte del proceso si no llega, y códigos de error estables. Campos y mensajes desconocidos se ignoran; uno inválido cierra la conexión ([protocolo-modulos.md](protocolo-modulos.md)).
  - **Desconfianza hacia el módulo:** límites en cada campo, UTF-8 estricto y búferes solo en regiones que creó el editor, con límites comprobados; cualquier violación corta, falla las llamadas con `ModuleException` y mata el proceso. Tubería con nombre aleatorio y `CurrentUserOnly` en los dos lados.
  - **Cuadros y audio por memoria compartida** (`Local\Rodaje.Mod.<guid>`, la crea el editor). El editor decodifica: los módulos no abren archivos del usuario ni traen FFmpeg.
  - **Ciclo de vida:** un proceso por módulo, al primer uso y cerrado tras 2 min ocioso, Job Object con «matar al cerrar», `ping` de vigilancia y un modelo pesado a la vez según `vramMb`.
  - **La IA no edita:** devuelve datos que la app convierte en comandos con vista previa y un solo Ctrl+Z.
  - **Sin modelo, en la app:** silencios, ritmo, ducking, estabilizar y color automático.
  - **Runtimes:** ONNX Runtime (con DirectML donde hace falta GPU), Whisper.net con Vulkan y LLamaSharp para el traductor; CUDA no se redistribuye. Modelos y voces solo con licencias que permitan redistribuirlos; espeak-ng (GPL) se sustituye por un fonemizador propio.
  - **Descarga:** un índice firmado con ECDSA P-256 (clave pública dentro del exe), SHA-256 de cada archivo, reanudación e instalación atómica; releases de GitHub de `Dathinel` y Hugging Face fijado por commit para los modelos grandes ([descarga.md](descarga.md)). `paquete.json` suma a `module` los campos `runtime`, `vramMb` y `models` sin cambiar el `formatVersion`.
- **Consecuencias.** Mediciones: 0,1 ms por cuadro 1080p por referencia, 1,4 ms copiado (unos 700 cuadros/s), `ping` de unos 0,1 ms, arranque de 31 ms con AOT y cancelación en menos de 1 ms: el protocolo no es cuello para ningún modelo. Los módulos viven en `modules/`.

## D-032. Licencia GNU GPLv3 con atribución obligatoria, permiso para complementos y marca reservada (11 de octubre de 2026; sustituye a D-030)

- **Decisión.** El código de Rodaje se publica bajo la GNU GPLv3, solo versión 3 (`GPL-3.0-only`; texto oficial en `LICENSE`, con la cabecera `Copyright (C) 2026 Dathinel` y https://github.com/Dathinel/rodaje), más términos adicionales de la Sección 7 (b) y (c):
  1. crédito visible y con enlace en la interfaz: «Basado en el editor de video de código abierto de Dathinel / Rodaje (https://github.com/Dathinel/rodaje)»;
  2. aviso en las páginas de descarga o venta;
  3. prohibición de retirar el crédito;
  4. permiso adicional para complementos que se conectan por las interfaces públicas o por IPC/CLI, que pueden llevar cualquier licencia, también de pago.

  El nombre, el logotipo, el icono y el material gráfico quedan reservados en `TRADEMARK.md`. La app muestra «Código abierto upstream: Rodaje» en la barra de título y el aviso completo en «Ayuda → Acerca de Rodaje» (`UpstreamAttribution`, fijado por una prueba y por la autoprueba).
- **Por qué.** Se prefiere código abierto de verdad, con atribución obligatoria y marca reservada, a impedir la venta; y que los complementos de terceros (efectos, módulos, extensiones) queden libres del copyleft. El titular es único, así que el cambio no afectó a terceros.
- **Alternativas descartadas.** PolyForm Noncommercial (D-030): no es código abierto. MIT: no obliga a publicar el código de los derivados ni a conservar un crédito visible. AGPL: el copyleft por red no aporta a una app de escritorio y complica los complementos.
- **Consecuencias.** Cualquiera puede vender Rodaje o un derivado con su código fuente, la atribución y otro nombre. No se copia código GPL ajeno: el permiso para complementos y los términos de atribución solo los puede dar el titular. Los repositorios de contenido (`rodaje-transiciones`, `rodaje-filtros` y los que vengan) siguen en CC0. Lo que queda por revisar (Windows App SDK, alcance del término 2, activos reservados) está en [legal.md](legal/legal.md), «Compatibilidad con la GPLv3», y en [pendientes-legales.md](legal/pendientes-legales.md).

## D-033. Formato del proyecto en la edición, exportar sigue al proyecto y herramientas rápidas (12 de octubre de 2026)

- **Contexto.** En las pruebas de uso, el lienzo 9:16 (negro sobre el negro del visor) solo se distinguía por las guías de los márgenes seguros; cambiar el formato desde Exportar no se encontraba y se esperaba hacerlo desde la edición; los preajustes de Exportar no dejaban elegir otro; y las herramientas rápidas no estaban a la vista. Sustituye la parte de D-028 sobre 9:16.
- **Decisión.**
  - **Formato en el reproductor:** el botón de la cabecera («9:16 · 1080p») abre 16:9, 9:16, 1:1, 4:5, 4:3, 21:9 y Personalizado…, «Ajustar clips» (Encajar por defecto, Rellenar, Mantener tamaño; se recuerda), cuadros por segundo y «Resolución y más opciones…». Cada cambio es un paso del historial (`SequenceFormatEdit`): encajar no toca la escala, rellenar y mantener la corrigen en `rodaje.transform` (keyframes incluidos) y la posición se escala con el tamaño dibujado; títulos y pistas bloqueadas no cambian. Tras elegir un formato, el primer video importado ya no lo pisa.
  - **Visor:** el lienzo se ve con su forma real: gris #242424 alrededor, la imagen en negro encima y un contorno de 1 px. Los márgenes seguros vienen apagados.
  - **Exportar sigue al proyecto:** la forma es siempre la de la secuencia; un preajuste solo aporta el lado corto (YouTube 4K sobre 9:16 sale 2160×3840). Si el preajuste es para otra forma, se avisa con el enlace «Cambiar el formato del proyecto». Otra forma solo se elige en Avanzado (resolución), con barras, recorte o estirado.
  - **Exportar sin controles fijos:** el diálogo se redibuja en su sitio tras cada cambio del modelo.
  - **Herramientas rápidas encima de la línea de tiempo**, siempre a la vista y junto a los clips que se eligen: Quitar silencios, Detectar ritmo, Bajar música bajo la voz, Reducir ruido, Estabilizar, Color automático, Balance de blancos, Subtítulos automáticos, Texto a voz y Añadir texto. Las que no aplican se ven atenuadas pero pulsables, y la ayuda dice por qué. Las reglas están en `QuickTools` (sin WinUI, con pruebas).
- **Consecuencia.** La línea de tiempo cede 36 px a la barra. Cambiar los fps con clips no los reajusta al cuadro nuevo.

## D-034. Módulos de IA y medios generados: decisiones de producto (12 de octubre de 2026)

- **Decisión.**
  - **D-033 confirmada:** barra de herramientas rápidas encima de la línea de tiempo, gris alrededor del lienzo y «Encajar» por defecto.
  - **Repositorios de los módulos:** privados hasta publicarlos.
  - **JIT** solo en los módulos cuya biblioteca no admita Native AOT: autocontenidos y recortados. La app sigue en AOT.
  - **Traductor:** Qwen3-4B, local y descargado aparte.
  - **Voz:** solo Kokoro en la v1; en portugués, solo pt-BR.
  - **Quitar fondo:** MODNet por defecto y BiRefNet_lite como «Calidad alta» opcional (pesos MIT entrenados con DIS5K, de uso no comercial: ver [pendientes-legales.md](legal/pendientes-legales.md)).
  - **CinemaDNG:** se importa a ProRes 422 HQ.
  - **Complemento GPL (`rodaje-codificadores-gpl`):** un `ffmpeg.exe` GPL con x264 y x265, compilado a propósito para que su fuente correspondiente sean pocos tarballs.
  - **Subtítulos sin GPU:** un modelo de Whisper menor solo para CPU.
  - **Reducción de ruido:** en CPU, sin DirectML.
  - **Medios generados** (audio limpio, voz, ProRes de CinemaDNG): por defecto en `<proyecto>.medios\` junto al proyecto; la persona puede elegir otra carpeta en Configuración y al generar.
  - **Estabilización:** el análisis va en la caché de la app, no junto al proyecto.
- **Consecuencia.** BiRefNet_lite no puede ir en una distribución comercial sin resolver la licencia de sus datos de entrenamiento.

## D-035. Color, efectos y monitores de nivel profesional (12 de octubre de 2026)

- **Contexto.** Faltaban monitores para corregir el color con datos, una corrección secundaria, curvas de tono y efectos ópticos (grano, resplandor, desenfoques de lente, direccional y radial…), y la pila de filtros no dejaba comparar ni guardar presets.
- **Decisión.**
  - **Espacio de trabajo:** el color sigue en gamma, como la mezcla de capas (D-016), para que los controles respondan como los de cualquier editor; lo óptico (resplandor y desenfoque de lente) va en luz lineal (gamma 2,2) y vuelve a gamma. Los intermedios son RGBA16F: una rampa de 10 bits pasa por el color sin perder códigos.
  - **Monitores en la GPU** (compute shaders): forma de onda de luma y RGB, desfile, vectorscopio con objetivos al 75 % y línea de piel, histograma. Solo miden con el panel abierto y como mucho 30 veces por segundo; la imagen baja por un anillo sin esperar a la GPU.
  - **Máscaras que limitan efectos:** una máscara puede recortar la capa (como siempre) o, con uso «limitar efectos», marcar dónde van los efectos del intermedio, cada uno con su zona (toda la imagen, dentro o fuera). Queda un punto de enganche para una máscara propia por efecto.
  - **A/B por efecto y ver la máscara del calificador:** solo en la copia del proyecto que recibe el reproductor; no tocan el historial ni la exportación.
  - **Reducción de ruido temporal:** usa el cuadro anterior de la misma capa solo si es el inmediatamente anterior del origen (al reproducir y al exportar); en pausa o tras un salto se ve la parte espacial. Es la única diferencia admitida entre vista previa y exportación.
  - **Presets:** las miniaturas se componen en la GPU sobre el cuadro actual sin el color del clip; «Guardar como preset» escribe un `rodaje.filter` en los complementos propios, el mismo archivo que va en un `.paquete`.
- **Consecuencia.** Un efecto nuevo del intermedio cuesta un intermedio del tamaño de la capa más sus pasadas (medido por efecto en `EffectCost`); seis efectos en una capa 4K entran en 5 ms de mediana en la RTX 3050.

## D-036. Transformación profesional y formato 7 (12 de octubre de 2026)

- **Contexto.** La transformación tenía posición, escala, giro y opacidad con cinco curvas fijas; faltaban ancla, estiramiento, inclinación, volteo, curvas Bézier, trayectorias, desenfoque de movimiento y una forma de animar de un clic.
- **Decisión.**
  - **Formato 7:** keyframes con `ease` (Bézier de tiempo como `cubic-bezier`), `spatialIn`/`spatialOut` (tangentes de trayectoria) e interpolaciones `bezier`, `bounce` y `elastic`; `rodaje.transform` gana ancla, escala por eje, inclinación, volteo (opciones) y obturador. Todo opcional: la migración solo cambia el número.
  - **Una sola matemática** en el núcleo (`KeyframeMath`, `MotionPath`) para el motor, la interfaz y quien escriba keyframes después (un seguidor de movimiento). La trayectoria se recorre a velocidad constante sobre la curva (largo medido en 48 tramos) y la interpolación del keyframe de X reparte el recorrido.
  - **El ancla no mueve la imagen:** es el pivote de escala, giro e inclinación; arrastrarla en el visor corrige la posición. El volteo es alrededor del centro de la imagen.
  - **Desenfoque de movimiento por submuestreo temporal** de la transformación (2 a 64 muestras, ángulo y fase), calculado por el motor y promediado por el compositor: igual en vista previa y exportación. No desenfoca el movimiento dentro de la imagen (eso pediría flujo óptico) ni una capa en transición.
  - **Animaciones de fábrica** como keyframes normales (relativas a la transformación de partida, en segundos de la línea de tiempo) y no como un efecto aparte: se editan en la gráfica como cualquiera.
  - **Asas en el visor solo con Propiedades a la vista**, como el recorte con Filtros: el visor queda limpio el resto del tiempo.
- **Consecuencia.** Un Rodaje con formato 6 pide actualizar para abrir un proyecto nuevo. El desenfoque cuesta una pasada por muestra (16 muestras en 4K, 2,8 ms en la RTX 3050).

## D-037. La IA se adapta al equipo (12 de octubre de 2026)

- **Contexto.** Los módulos de IA decidían solos y con reglas fijas: Whisper turbo en la GPU o small en la CPU, el traductor probaba todas las capas, la mitad y ninguna, Quitar fondo siempre a 512 px y un solo modelo pesado a la vez aunque sobrara VRAM. En una integrada o con 2 GB fallaban o iban a ciegas; con 12–24 GB y 32 hilos se desaprovechaba el equipo.
- **Decisión.**
  - **Perfil de IA en el núcleo** (`Rodaje.Media/Ai`, puro y probado con equipos simulados): de la VRAM dedicada y compartida, si la GPU es integrada, la RAM total y libre y los hilos, `AiHardwarePlan` decide por módulo la variante (Whisper turbo, small o base), el dispositivo, las capas del traductor en la GPU (descarga parcial calculada: 82 MB por capa más 450 de búferes), el lado de trabajo de MODNet (384, 512 o 640), si BiRefNet cabe en la GPU, el lote, los hilos y cuántos tramos o cuadros van a la vez.
  - **Presupuesto de VRAM:** la dedicada menos lo de la vista previa (3/8, como en D-031, pero **hasta 3 GB**: con 24 GB quedan 21 para la IA). En una integrada, la reserva propia más un cuarto de la compartida, sin pasar de un cuarto de la RAM ni de 2 GB (1,5 con «Rápida», 3 con «Máxima»). Con 9 GB o más para la IA conviven dos módulos pesados; con 18 GB, tres.
  - **CPU:** un hilo de cómputo por núcleo físico (la mitad de los lógicos desde 8); trabajos de IA por CPU a la vez según el equipo (1 con 4 hilos o 8 GB de RAM, 2 hasta 12 hilos, 3 desde ahí): el resto espera «Esperando la CPU» en Trabajos.
  - **Por el protocolo, sin versión nueva:** el plan viaja en los parámetros de cada llamada, como campos opcionales. Los módulos 1.0 ya entendían casi todos (`device`, `threads`, `model`, `cpuModel`, `gpuLayers`, `dispositivo`) e ignoran los nuevos; subtítulos y visión 1.1 suman `parallel` y `lado`, `hilos`, `paralelo`. Si la GPU falla a mitad, cada módulo sigue en la CPU con el modelo de la CPU que también se le pasa.
  - **Aviso antes de lanzar:** cada diálogo muestra el tiempo estimado en este equipo y dónde corre; si la memoria no alcanza, lo dice y ofrece la alternativa (calidad normal, CPU, Whisper base). La estimación parte de una tabla de referencia (RTX 3050 de 4 GB, 16 hilos) y, en cuanto la función corre una vez, usa lo medido en el equipo (`ia-tiempos.json`).
  - **Ajuste manual:** Ver › Calidad de la IA: automática, rápida o máxima.
  - **Pruebas:** `RODAJE_SIMULAR_VRAM_MB` y `RODAJE_SIMULAR_RAM_MB` cambian lo que ve el perfil (no los módulos); solo para pruebas.
- **Medido** (RTX 3050 de 4 GB, 16 hilos, con otros 8 procesos de compilación y pruebas en marcha; `AiProfileRealTests`, 12 s de voz, 90 cuadros con MODNet y 15 con BiRefNet): todas las funciones terminan con el perfil real (2477 MB para la IA: turbo en la GPU, 24 capas del traductor en la GPU), con 2 GB simulados (small en la GPU, 10 capas; la calidad alta pasa a la CPU, 228 s en lugar de 59) y sin GPU (todo en la CPU: subtítulos en 12,5 s, traducción en 32 s, MODNet en 19 s). En la 3050 el reparto es casi el de antes y, con el equipo cargado, los tiempos quedaron dentro del ruido (turbo 4,5 s frente a 3,6; traducción 10 s frente a 8,4): la ganancia está en los extremos, donde antes se probaba a ciegas. Lo que sí acelera en la 3050 son los tramos a la vez de Whisper: 3 min de voz en 17,7 s con dos en la GPU frente a 29,6 con uno (WER 3,3 % en los dos), y en la CPU 111 s con dos de 4 hilos frente a 167 con uno de 8 (WER 10,2 %); por eso van dos desde que caben (1850 MB con turbo) y desde 16 hilos.
- **Consecuencias.** Las decisiones dependen de cifras de memoria medidas en un solo equipo; en AMD e Intel el reparto es el mismo, pero las velocidades de la tabla no se han medido. El módulo de subtítulos 1.1 pesa 57 MB más (Whisper base). Un traductor más pequeño que Qwen3-4B queda pendiente: con poca RAM solo se avisa.
## D-038. Complementos profesionales: looks de cámara, preajustes, sonidos y video 360 (12 de octubre de 2026)

- **Contexto.** Lo profesional va como complemento aparte en el GitHub de Dathinel (pendiente del 11-oct): looks de cámara, preajustes de exportación, biblioteca de efectos de sonido y video 360. El formato ya nombraba `sound`, pero sin lector ni uso, y no tenía preajustes de exportación.
- **Decisión.**
  - **Cuatro repositorios de contenido, CC0 y sin código:** `rodaje-camaras` (LUT 33³ de log a Rec.709 calculadas con las fórmulas publicadas por cada fabricante), `rodaje-preajustes-pro`, `rodaje-sonidos` (síntesis propia por script, sin muestras ajenas) y `rodaje-360`.
  - **Tipo `export-preset`** (`rodaje.exportpreset` v1): el lector de `Rodaje.Packages` es neutro (nombres de contenedor y códec como texto) y la app lo traduce a sus ajustes; un códec que no conoce se rechaza con «actualiza el programa». Los preajustes de paquete van en el diálogo entre los de fábrica y los propios.
  - **Entrelazado al exportar** (para la entrega a televisión): se compone a la tasa de campos y FFmpeg teje los pares con filtros LGPL (`separatefields`, `select`, `weave`). Solo ProRes, que lo codifica por campos.
  - **`sound` es un WAV** (PCM de 16, 24 o 32 bits o float): al usarlo se copia a la carpeta de medios del proyecto (`<proyecto>.medios\sonidos`), así el proyecto no depende del paquete instalado.
  - **Video 360: el motor trae el código y el complemento lo activa.** `rodaje.reframe360` está en el registro con `Feature = "360"`: se aplica siempre que un proyecto lo traiga (nada se rompe al desinstalar), pero la interfaz solo lo ofrece con `rodaje-360` instalado. Los metadatos esféricos (Spherical Video V2) los escribe un editor de cajas MP4 propio después de FFmpeg, que no los escribe desde la línea de comandos.
- **Consecuencia.** Un Rodaje anterior no entiende `export-preset`: `rodaje-preajustes-pro` le resulta un paquete sin elementos y no lo instala. Los efectos de `rodaje-360` en un Rodaje sin el reencuadre se conservan en el proyecto, pero no se aplican.

## D-039. Títulos profesionales: unidades en un atlas, formato 9 y `rodaje.textstyle` v2 (12 de octubre de 2026)

- **Contexto.** D-029 dejó para después la animación por letra o palabra. Los títulos tenían un solo borde y una sombra, color liso, sin formato dentro del texto, sin tipografía fina ni arco, y el karaoke cambiaba de textura en cada palabra.
- **Decisión.**
  - **Un atlas por título, no un rasterizado por cuadro.** Un título por unidades (animación por línea, palabra o letra, arco o karaoke cuadro a cuadro) se rasteriza una vez: cada unidad en su celda (sombra, borde, relleno y relleno resaltado) de un atlas con mipmaps. En cada cuadro el compositor las coloca con su pose en un intermedio y de ahí sigue el camino de siempre (transformación, efectos, mezcla). El desenfoque por unidad sale del nivel de mip; el barrido del karaoke, de recortar la celda resaltada y la normal. Así la vista previa y la exportación son el mismo cálculo y animar no cuesta rasterizar.
  - **El motor solo manda la fase.** `TextMotion` (fase, avance y palabra dicha con su avance) va por valor en la capa; las poses salen de `TextAnimator` del núcleo, con las mismas interpolaciones de los keyframes (`KeyframeMath`, rebote y elástico incluidos). El desfase es una fracción de la duración, así el motor no necesita saber cuántas unidades hay.
  - **Las sombras se juntan antes que los bordes y los bordes antes que los rellenos**, para todas las unidades: en reposo, un título por letras se ve como el bloque.
  - **Tramos en el clip, no en el estilo:** el formato de una palabra es del texto, se mueve con él al escribir y un estilo nuevo no lo pisa.
  - **Formato 9 y `rodaje.textstyle` v2**, todo opcional; «Guardar como estilo» escribe la versión 1 si el estilo no usa nada nuevo, así lo sigue leyendo un Rodaje anterior.
- **Consecuencia.** Un emoji de color junto a una letra animada puede asomar en su celda (se dibuja con su paleta, no con el pincel que oculta al resto). Un atlas 4K de tres líneas por letra pesa unos 55 MB con mips y tarda unos 120 ms en el hilo de títulos; la composición por cuadro no reserva memoria.

## D-040. Mezclador: inserciones en orden, fader después de ellas, buses y formato 10 (12 de octubre de 2026)

- **Las inserciones de audio suenan todas, en el orden de la pila.** Antes sonaban solo el primer ecualizador y el primer compresor, siempre el ecualizador antes. La migración 9 → 10 deja igual lo que sonaba (ese ecualizador pasa delante y los que no sonaban se desactivan).
- **El volumen de la pista es un fader después de sus inserciones**, como en una mesa: bajar la voz no cambia lo que hace su compresor. Cambia el sonido de un proyecto con compresor de pista y volumen de pista a la vez; los dos llegaron en la misma versión sin publicar.
- **Buses solo en la secuencia principal y sin buses que salgan a buses:** no hay ciclos que comprobar. Las pistas se mezclan por delante lo que retrasan los buses a los que llegan (compensación del retraso), con el mismo mecanismo que las llaves de sidechain.
- **Automatización «tocar» con comandos:** cada pase se escribe en keyframes dentro de un gesto (un paso del historial) y lo que se oye es lo que queda escrito, sin un camino aparte para la vista previa.
- **A/B por inserción solo en la vista previa**, como el de Dinámica: la etapa sigue procesando y sale la entrada con su retraso.

## D-041. Línea de tiempo y biblioteca profesionales, sincronía de enlazados y formato 11 (12 de octubre de 2026)

- **Contexto.** Faltaban las herramientas de un editor de oficio: cuchilla, ripple, slip y rango; reemplazar, ajustar a rellenar y superponer desde el origen; grupos, colores y alto de pista; huecos; edición por teclado; aviso de desfase; sincronía por forma de onda y multicámara. La biblioteca no tenía valoración, etiquetas, colecciones, metadatos buscables, subclips ni avisos de medios sin conexión o repetidos.
- **Decisión.**
  - **Formato 11, solo opcional:** `color` y `groupId` en el clip y `height` en la pista. La migración 10 → 11 solo cambia el número (reemplaza la reservada `ReservedEleven`), para que un Rodaje anterior rechace el archivo en vez de perder los grupos al guardar.
  - **Un grupo no es un enlace.** El enlace (`LinkId`) recorta, corta y corre junto y no admite dos clips en una pista; el grupo solo se elige y se mueve junto (`MoveClips`, sin pisar nada) y puede tener varios clips en la misma pista. Así agrupar no cambia ninguna regla de recorte.
  - **Insertar ya no desincroniza.** `TrackOps.InsertSpaceLinked` parte lo que pasa por el punto con sus enlazados, pasa a la mitad derecha lo que estaba enlazado entero después del corte y corre los enlazados de lo que se corre (y lo que les sigue en su pista). Lo usan insertar medios, mover con inserción (un solo espacio para todo el grupo) y la edición de tres puntos. Lo encontró la propiedad nueva de sincronía, que también encontró dos desfases que ya había: el ripple (`RippleEach`, y `RippleShift` en los dos alcances) ahora corre la pista de un enlazado desde el inicio de ese enlazado, no desde el punto del corte, y el desfase de dos clips a velocidad constante se mide exacto (diferencia de entradas menos lo recorrido entre inicios) en vez de muestrear el mapeo. Un borrado ripple que aun así desincronizaría (un enlazado que empieza antes del tramo) se rechaza.
  - **El desfase se mide, no se guarda.** `LinkSync` compara el material de cada clip con el de su primer enlazado del mismo medio; solo se rompe editando con «ignorar grupos» o con una pista bloqueada que no se corre. «Volver a sincronizar» mueve o desliza. Cerrar todos los huecos deja los que desincronizarían.
  - **Sincronía por forma de onda propia** (`Rodaje.Analysis.Sync`): correlación por FFT de la subida de energía en bloques de 1 ms (toda la grabación, sin guardar el audio) y refinado muestra a muestra en los 4 s con más señal, con parábola en el pico. Error de 0 muestras en las pruebas; sin sonido común, la confianza baja y no se usa.
  - **Multicámara básica sin modelo nuevo:** los ángulos y sus desfases viven en la biblioteca; cortar a un ángulo (1 a 9, también reproduciendo) parte el clip de la principal y le cambia el medio en el mismo instante del reloj común. El sonido no cambia.
  - **La biblioteca sigue fuera del `.rodaje`** (como sus carpetas): valoración, rechazados, etiquetas, subclips, colecciones inteligentes (reglas, no listas) y multicámaras van en el archivo de organización, versión 2. Fecha de grabación y cámara se leen del archivo (`MediaTags`) y se cachean con los códecs.
- **Consecuencia.** Un proyecto copiado a otro equipo llega sin etiquetas, subclips ni multicámaras (los cortes ya hechos sí). Un Rodaje anterior aparta el archivo de organización v2 y empieza con la biblioteca en la raíz. La semilla `0pZ2Mq9N8IE2` de regresión de velocidad sale de la lista: insertar arma otro proyecto con ella.

## D-042. Transiciones profesionales: alineación, curva, mezclas nuevas en la GPU, desenfoque de movimiento y audio (12 de octubre de 2026)

- **Contexto.** Las transiciones iban siempre centradas en el corte, con avance lineal, seis mezclas y un cruce de audio único. Faltaba lo de un editor profesional: alinearlas a un lado del corte, darles curva, más mezclas de calidad, desenfoque de movimiento, bordes de color, disolución por luma con imagen, varias formas de cruce de audio y una vista previa fiel.
- **Decisión.**
  - **Alineación en el modelo** (`alignment`: centrada, antes o después del corte). La regla de que no se pisen pasa de «la mitad cabe en cada clip» a «las dos partes que caen en un clip suman a lo sumo su duración»; al acortar un clip, `TransitionOps.Reconcile` reparte el clip entre las dos (la de la izquierda le guarda a la siguiente lo que usa, hasta la mitad), así ninguna desaparece.
  - **Curva del avance con las fórmulas de los keyframes** (`KeyframeMath`), recortada a 0–1 y exacta en los extremos. La misma curva mueve la mezcla, las curvas de un paquete y el cruce de audio: lo que se ve y lo que se oye van juntos. El rebote que se pasa del final es una mezcla propia («Empujar con rebote»), no una curva.
  - **Nueve mezclas nuevas de fábrica en `PsTransition`** (deslizar, zoom con desenfoque, giro, barrido con luz, fallo digital, quemado, destello, luma y empuje con rebote): necesitan shader y los paquetes solo traen primitivas (D-025). Las nuevas son exactas en 0 y 1 por construcción; el ruido es un hash de enteros, igual en la GPU, en WARP y en la referencia de la CPU.
  - **Desenfoque de movimiento de la transición como promedio de la mezcla en el obturador** (16 avances entre la apertura y el cierre, centrados en el cuadro y cerrados en los extremos de la transición), calculado por el motor (`LayerTransition.Shutter`): igual en vista previa y exportación. Va en una variante aparte del shader (`MOTION`) para que las demás no carguen con el bucle.
  - **Disolución por luma con imagen gris** por el mismo camino que las máscaras de imagen (`IEffectResources.TryGetMatte` con `file:`), sin un tipo de recurso nuevo.
  - **Cruces de audio como tipos de transición** (potencia constante, ganancia constante y exponencial), solo en pistas de audio; una transición de imagen en una pista de audio sigue sonando con potencia constante.
  - **Miniaturas con el compositor de verdad** (`Compositor.RenderTransitionStill` y `TransitionPreview.Frames`, la misma resolución que el plan) entre dos imágenes de muestra: la galería y el inspector muestran lo que se exporta.
  - **Formato 12**: solo cambia el número; un Rodaje anterior rechaza el archivo en vez de ver centrada una transición alineada.
- **Consecuencias.** Con desenfoque de movimiento una transición 4K cuesta 7,5–10,5 ms en una RTX 3050 Laptop (sin él, 1,4–4,5 ms según la mezcla). Ctrl+T queda para la transición por defecto (ajuste de la app, no del proyecto).

## D-043. Seguimiento de puntos, anclaje de esquinas y formato 13 (12 de octubre de 2026)

- **Contexto.** Solo se podía seguir una región para mover una máscara. Faltaba un seguidor de puntos con subpíxel, pegar otra cosa a lo seguido (un título, una pantalla con perspectiva), estabilizar por un punto y tapar caras que se mueven, con datos que se revisan y corrigen.
- **Decisión.**
  - **Seguidor propio en la CPU** (`PointTracker`): por punto, búsqueda gruesa por ZNCC (reducida a ½ o ¼ si la zona es grande) a través de la deformación del cuadro anterior, y Lucas y Kanade inverso compuesto afín contra el patrón original con la luz normalizada; el patrón no se actualiza, así no hay deriva. Predicción con la velocidad o con los otros puntos; un punto perdido se busca en una zona que crece y solo se da por encontrado con confianza ≥0,85 y donde lo ponen los demás. No va en la GPU: trabaja en ventanas de unos cientos de píxeles (≈7 ms por cuadro con cuatro puntos, igual en 4K) y subir cada cuadro costaría más; manda decodificar.
  - **Seguimientos guardados en el clip como efecto `rodaje.track`** (etapa diferida: no dibuja), con los puntos de partida y los cuadros en texto compacto (`PointTrack`, tiempos del origen y confianza por punto). Así se copian, se deshacen y viajan con el proyecto sin tocar el modelo; pegar atributos no los copia.
  - **Aplicar es escribir keyframes normales** en un paso del historial (no un vínculo vivo): el cuadro del cursor es la referencia (desfase) y los cuadros perdidos no ponen keyframe. Se retocan como cualquiera.
  - **Anclaje de esquinas `rodaje.cornerpin`** como desplazamiento de cada esquina en píxeles de la secuencia (todo en 0 no cambia nada; restablecer y keyframes como cualquier parámetro), aplicado antes de la transformación como una homografía. En el render, una w por esquina en el vértice: la capa sigue siendo un cuadrilátero por todos los caminos, sin pasadas nuevas.
  - **Formato 13** (los 10 a 12 quedan para el mezclador, la línea de tiempo y las transiciones): solo cambia el número (los tipos son nuevos y opcionales), para que un Rodaje anterior rechace el archivo en vez de dibujar una pantalla sin su perspectiva.
- **Consecuencia.** Un seguimiento largo pesa en el `.rodaje` (unos 33 caracteres por punto y cuadro; tope de 4 MiB por seguimiento, unos 25 minutos de un punto a 30 cuadros por segundo). El anclaje de esquinas solo se aplica a clips de medio (no a títulos: su tamaño lo conoce el rasterizador).

## D-044. Borrar a un lado del cursor (Q/W) con ripple por pista no desfasa enlazados (13 de octubre de 2026; amplía D-041)

- **Contexto.** D-041 rechaza el borrado ripple por pista que desincronizaría enlazados, pero no decía nada de Q/W. El fuzz de la sesión del editor (#105) encontró dos casos: Q dejaba atrás a la pareja que empieza justo en el cursor (no pasa por él, así que no se recortaba ni cerraba su tramo) y desfasaba enlazados que empiezan en instantes distintos (cada pista cerraba un tramo de distinto largo).
- **Decisión.**
  - **Q/W con ripple por pista sigue la regla de `RippleDelete` por pista:** si al cerrar los tramos algún grupo enlazado quedaría desfasado (`LinkSync.EnsureNoNewDesync`), la edición se rechaza entera. Con todas las pistas no hace falta: se quita el mismo tramo de todas.
  - **Un recortado arrastra a sus parejas solo si alguna no se recortó** (con Q, la que empieza en el cursor): así se corre con él. Si se recortaron todas, cada una ya cierra su propio tramo.
- **Consecuencia.** Q sobre un video y su audio enlazados que empiezan en instantes distintos no hace nada con ripple por pista; con «todas las pistas» sí se puede.
- **Nota (13 de octubre, tarea 144): reversa, curva y comparación por par.** `LinkSync.OffsetBetween` daba «no comparable» a toda pareja con reversa o curva salvo la idéntica, así que el rechazo de arriba no las protegía. Ahora la reversa a velocidad constante se mide exacta, como hacia adelante con el ancla en `SourceOut` y lo recorrido restado; con la misma curva y la misma fase (`Offset − Start`) el desfase es exacto, y con otra fase se da la mayor diferencia en los instantes en que alguno pasa por un nudo de la curva (no depende de los recortes y no se anula aunque empiecen en el mismo cuadro). El congelado sigue sin medirse. Además, `EnsureNoNewDesync` compara cada par de enlazados con su estado de antes (desfase y, con curva, fase) en vez de buscar el tamaño entre los de antes. Lo que cambia: Q/W y el borrado ripple por pista que desfasarían una pareja en reversa o con curva se rechazan; un par que pasa a desfasarse con el tamaño o el signo de otro desfase previo también; el aviso de desfase muestra esas parejas, y «Volver a sincronizar» sigue sin moverlas (pide velocidad normal).

## D-045. Gemini como agente que escribe, con Claude de revisor (14 de octubre de 2026). Sustituida por D-069

- **Contexto.** Para gastar menos cuota de Claude, Gemini (Antigravity CLI, `agy`) escribe tareas pequeñas y Claude las guía, las revisa y las une. Medido en un clon aparte, con `agy` 1.3.4 y Gemini 3.8 Flash:
  - Una corrida exploratoria, con esfuerzo alto y sin nombrar archivos, leyó 42 archivos y gastó el 1,89 % de la cuota semanal. Nombrando el archivo fuente y el destino exactos, con esfuerzo medio, cada corrida gasta entre 0,03 y 0,07 puntos semanales (entre 37 000 y 52 000 tokens, de 38 a 69 s).
  - Sin pantalla (`-p`), `agy` niega escribir archivos aunque haya una regla `write_file` acotada, tanto en `settings.json` como en `config.json`. Aun así sale con código 0 y `status` `SUCCESS`, con la respuesta vacía.
  - Con `--mode plan` y `--json-schema`, devuelve el archivo en la salida estructurada sin necesitar permisos. Primer resultado: `SafeZonePresetTests`, 30 pruebas en verde.
- **Decisión.**
  - **Gemini no escribe ni ejecuta nada.** Se lanza con `--mode plan`, `--sandbox`, `--json-schema` y `--output-format json`, sin reglas de permisos y nunca con `--dangerously-skip-permissions`. Devuelve el contenido del archivo. Lo escribe `build\gemini-cola.ps1`, que ignora cualquier ruta que dé el modelo y escribe solo en el destino fijo de la tarea. El script no sobrescribe, tiene un tope de tamaño y comprueba que la respuesta no está vacía y que el archivo existe: **el código 0 y `SUCCESS` no prueban nada**.
  - **Un agente a la vez,** sin subagentes. Lo lanza Daniel a mano, una tarea cada vez, sin `/schedule` ni automatizaciones (los términos de Antigravity no aclaran el uso con scripts).
  - **Trabajo en un `git worktree`** de `origin/main` (sin `.proceso` ni `.entorno`), en la rama `gemini/<tema>`, nunca en `main`. El commit lo hace el script o Claude, no el agente. Cada pieza entra por un PR en borrador con la CI en verde y la revisión de Claude. Claude lee el diff antes de ejecutar nada de lo generado.
  - **Al agente no le llega nada privado ni de terceros:** sin URLs, sin comandos y sin el texto de issues o PR de otros, que se trata siempre como dato porque el repo es público. Solo recibe la instrucción de la tarea.
  - **Alcance:** pruebas, documentación y correcciones pequeñas en Core, Paquetes y Playback. **Excluido:** serialización, tiempos y sincronización, Render, Engine, instalador y verificación de paquetes, `LICENSE`, `UpstreamAttribution.cs`, `CLAUDE.md`, `build/`, `.github/` y los scripts de publicación.
  - **Cada tarea de la cola** lleva `Agente` (`gemini-local` o `claude-nube`), el archivo fuente exacto, el destino y el criterio de aceptación. Se registra en `.proceso/gemini/metricas.md` con la cuota antes y después.
  - **Ritmo:** un tope provisional de 10 tareas al día, hasta tener más mediciones. Se para al primer error de cuota.
- **Ampliación (14 de octubre): prueba, reintento, caza y commit.** `build\gemini-cola.ps1` arma el worktree desde la raíz del repo principal (antes lo anidaba en el worktree desde el que corría).
  - Antes de ejecutar lo generado, rechaza el archivo si usa procesos, archivos, red, registro, código nativo o `Thread.Sleep`. Después corre las pruebas de su clase con `build\dotnet-local.cmd` y el `.entorno` del repo principal.
  - Si fallan o hay advertencias en el archivo, le devuelve a Gemini la salida recortada a 200 líneas, con 2 reintentos como máximo. `resultado.json` guarda rondas, tokens y desenlace.
  - Si algo sale mal, borra el worktree y la rama. Si sale bien, hace un commit local con `Assisted-by: Gemini (<modelo>) vía Antigravity CLI`; con `-Publicar`, push y PR en borrador.
  - Aplica el tope diario contando las filas del día en `metricas.md`.
  - **Tipo `caza`:** con `Documento`, Gemini escribe pruebas de lo que el documento promete y cita, por prueba, la frase literal. Se omiten con `Skip` las pruebas sin cita que aparezca tal cual en el documento. Las que fallan sobre el código actual quedan como **defecto candidato**, con `Skip`, la cita y el fallo, y no se corrige nada. Implementado, sin corrida real todavía.
  - **Medido:** con el script anterior, la tarea 294 (pruebas de `SafeZonePreset`) costó 95 085 tokens en 148 s. Con este, 2 rondas, 162 285 tokens y 427 s: en la primera fallaron dos casos justo en el margen del 1 % por redondeo, y la segunda los corrigió. Cada reintento cuesta más o menos lo mismo que la ronda inicial.
- **Lote (14 de octubre).** `build/generar-cola-caza.ps1` arma la cola de cazas, sin ningún modelo, a partir de los enlaces de `docs/arquitectura`. Deja fuera lo excluido, las interfaces, las clases con pruebas directas y los archivos grandes, y ordena por commits de arreglo de los últimos 30 días.
  - `gemini-cola.ps1 -Lote` trabaja en un solo worktree y una sola rama, `gemini/lote-<fecha>`. Cada tarea corre en su propio proceso, con 1 reintento y 12 minutos como máximo, y hace su propio commit. Sin push ni PR.
  - **Presupuestos:** 25 tareas, 4 000 000 de tokens y 7 h. Pausa fija de 120 s entre tareas.
  - **Paradas inmediatas:** cuota, autenticación, menciones de suspensión o términos, tres fallos seguidos, o más de 200 000 tokens de media en las tres primeras tareas.
  - **Continuidad y cierre:** el estado y el latido van en `.proceso/gemini/estado-lote.json`, sin repetir fuentes tras un corte. Mantiene el equipo despierto con `SetThreadExecutionState`, escribe `informe-noche.md` y borra las salidas de más de 7 días.
  - Probado con respuestas guardadas y `GEMINI_COLA_SIN_AGY`, sin cuota.
- **Primer lote (14 de octubre), medido:** 21 cazas contra `docs/arquitectura` en 130 min y 2 002 031 tokens (unos 95 000 por tarea). 16 salieron con commit y 5 fallaron. **0 defectos reales.**
  - 7 candidatos, todos falsos: las pruebas suponían mecanismos que el documento no promete, como excepciones en un setter que se valida en otra capa o un `Advance` que avanza con el reloj en pausa.
  - 33 afirmaciones sin cita literal, porque esos documentos describen estructura, no contratos.
  - Lo útil fueron los 16 archivos de pruebas de caracterización (97 pruebas) de clases que no tenían ninguna.
  - **Siguiente uso:** cobertura a partir del código fuente, o cazas contra documentos con contratos explícitos (formato de paquetes, protocolo de módulos), siempre con las exclusiones de arriba.
- **Consecuencia.** Una tarea crea un solo archivo, lo que basta para pruebas y documentación. Las correcciones en `src/` que toquen varios archivos siguen en manos de Claude.

## D-046. Tres carriles de trabajo: Gemini local, sesiones en la nube con crédito y Claude Code local (14 de octubre de 2026). Sustituida por D-069

- **Contexto.** El crédito de sesiones en la nube (USD 250, vence el 4 de noviembre) solo cubre las sesiones que se inician a mano, no las rutinas. Por eso la rutina de depuración gastaba los límites del plan. Medido: una sesión pequeña lanzada a mano bajó el crédito de 238 a 237 dólares y no movió ni la barra semanal (86 %) ni la de la sesión (2 %).
- **Decisión.** El trabajo se reparte en tres carriles:
  - **Gemini local (D-045):** pruebas de cobertura de un solo archivo. No gasta tokens de Claude y lo lanza Daniel a mano.
  - **Sesiones en la nube con crédito:** defectos que se verifican en Linux (Core, Packages, Playback). Las lanzan a mano Daniel o Claude con `build/nube-sesion.ps1`, como máximo 3 a la vez y sin que dos toquen los mismos archivos, nunca como rutina.
    - Cada sesión empieza comprobando en `origin/main` si la tarea sigue viva; si ya está resuelta, no abre PR.
    - El saldo se mira antes de lanzar y se para por debajo de USD 20.
    - Sus PR, en borrador, los juzga `build/revisar-pr.ps1`: con «unir» se unen con squash, y el resto queda para Daniel.
  - **Claude Code local:** lo que solo se comprueba en Windows, más la revisión y la unión de los PR de rutina con `build/revisar-pr.ps1` y squash.
- **Bolsas de gasto independientes.**
  - Gemini gasta la cuota de Antigravity (semanal y de 5 h).
  - Las sesiones en la nube gastan el crédito, hasta que se acabe o venza; después, el plan.
  - Claude Code local gasta los límites del plan.
  - Ninguno gasta la bolsa de otro, así que pueden trabajar a la vez.
- **Convivencia.**
  - Un lote de Gemini se lanza sobre un `main` actualizado y después de unir lo pendiente.
  - Gemini solo añade archivos nuevos en `tests/` para clases sin pruebas; la nube arregla `src/` y sus pruebas.
  - Un conflicto entre carriles pasa a «revisar» y nunca se une solo.
  - Los dos carriles pasan por `build/revisar-pr.ps1` y dejan los pendientes en el mismo resumen (`.proceso/nube/pendientes-revision.md`).
  - `gemini-lote.ps1` y `nube-ciclo.ps1` siguen siendo scripts separados, sin un orquestador único.
- **Ciclo automático (`build/nube-ciclo.ps1`).** No invoca ningún modelo y lo lanza Daniel a mano.
  - Lanza hasta 3 sesiones a la vez sin cruzar caminos, como máximo 12 por pasada.
  - Consulta por REST los PR de ramas `claude/` y les pasa `revisar-pr.ps1`. Une con squash, sin `--admin`, los de veredicto «unir», con los checks terminados, sin conflictos y con el mismo commit que se revisó, como máximo 10 por pasada.
  - Anota las uniones (para poder revertir) y los pendientes.
  - Se para con 3 sesiones seguidas sin PR, si falla `gh`, a las 6 h o al llegar a los topes. Cuenta sesiones, no dólares, porque el saldo no se puede leer desde la consola.
- **Unir sin preguntar un PR de «revisar» o «bloqueado» (Daniel, 14-oct)** solo si se cumplen las tres: (a) la única razón es el tamaño, o una aserción cambiada que la tarea pedía; (b) la CI está en verde en Linux y Windows, y se leyeron el diff y la descripción; (c) no toca `build/`, `.github/`, `CLAUDE.md`, `LICENSE`, `TRADEMARK.md`, dependencias ni `UpstreamAttribution.cs`. En cualquier otro caso se le pregunta a Daniel.
- **Consecuencia.** Las tareas de la cola llevan `Agente` (`gemini-local` o `claude-nube`), y sin él son de la sesión local. Hay pocas tareas que se verifiquen solo en Linux, así que las sesiones en la nube sirven sobre todo para cazas contra documentos con contratos explícitos.

## D-047. Coste medido de Gemini y de Claude dentro de Antigravity (14 de octubre de 2026). Sustituida por D-069

- **Contexto.** Antigravity tiene dos bolsas separadas, cada una con su límite semanal y su ventana de 5 h: Gemini (Flash y Pro) y «Claude y GPT» (Opus, Sonnet y GPT-OSS). Lo medido a continuación sale del `/usage` de Daniel, con `gemini-cola.ps1` y una sola corrida por caso.
- **Medido.**
  - **Sonnet, caza 1001 (`CompositionTypes`):** 69 004 tokens en 2 rondas y 97 s. Falló porque las 12 pruebas citaban los comentarios del código, no el documento. Costó 5,39 puntos de la semanal (de 100 a 94,61 %) y 9,79 de la de 5 h (de 100 a 90,21 %).
  - **Gemini Flash, cobertura 2001 (`CompositionTypes`):** 158 189 tokens en 2 rondas y 468 s; 49 pruebas en verde y 527 líneas. Junto con una llamada de prueba de 30 227 tokens, la bolsa de Gemini bajó de 94,70 a 92,69 % en la semanal y de 87,53 a 85,47 % en la de 5 h.
  - **Sonnet, la misma cobertura 2001:** 92 223 tokens en 2 rondas y 130 s; 66 pruebas en verde y 496 líneas. Costó 7,51 puntos de la semanal (de 94,61 a 87,10 %) y 15,01 de la de 5 h (de 90,21 a 75,20 %).
- **Por 100 000 tokens:** Sonnet, unos 8 puntos semanales y 16 de 5 h; Gemini Flash, alrededor de 1 punto en esta corrida, aunque antes se habían medido 0,03–0,07 por corrida de unos 45 000 tokens. Hacen falta más mediciones de Gemini.
- **Decisión.** Gemini sigue siendo el que escribe, porque su bolsa rinde mucho más. Sonnet hizo más pruebas con menos tokens y en menos tiempo, pero su bolsa da para unas 12 tareas a la semana y para unas 6 en cada ventana de 5 h. Se reserva para revisiones consultivas acotadas (`build/revisar-pr-agy.ps1`) y para tareas que Gemini no saque adelante. No hay respaldo automático de Gemini a Claude en el lote; si algún día se hace, con un tope de 5 tareas por lote.
- **Nota sobre las cazas.** Al repetir con las respuestas guardadas las 4 cazas con pruebas descartadas o candidatas, ya con las citas comparadas sin sintaxis Markdown, las 33 descartadas siguen descartadas: citan comentarios del código fuente, no `docs/arquitectura`. Los 4 candidatos de `ManualClock` siguen siendo falsos. Se mantiene: 0 defectos reales en esas 21 cazas.

## D-048. Las sesiones en la nube con crédito son el motor de la depuración para la 1.0.1 (14 de octubre de 2026). Sustituida por D-069

- **Contexto.** El trabajo que sí encontró defectos reales fueron las cazas en la nube contra documentos con contratos explícitos: #298 (contenido de paquetes) y #303 (`CloseAllGaps`). En cambio, el lote de cobertura de Gemini del 14 de octubre intentó 3 tareas, no terminó ninguna, gastó 145 974 tokens y se paró por un `Eligibility check failed: UNAVAILABLE (503)`. Además, la semanal del plan de Daniel está casi agotada hasta el 18 de octubre.
- **Decisión.**
  - **La nube con crédito es el motor.** Gemini queda como herramienta opcional, que se usa a mano para tareas simples, sin lotes.
  - **`build/generar-cola-nube-caza.ps1`** (sin modelo) crea una tarea `claude-nube` por cada sección de nivel 2 con reglas verificables de los documentos cuyo código se prueba en Linux: `formato-paquete.md`, `formato-proyecto.md`, `arquitectura/nucleo.md` y `arquitectura/reproduccion.md`. Excluye WinUI, instalador y hardware, y anota en `.proceso/nube/cazado.md` las secciones ya cazadas.
  - **Instrucción de cada sesión:** una prueba por promesa, con su frase literal; el defecto se arregla con el cambio mínimo y una regresión que falla sin el arreglo; un defecto por PR, en borrador. Las discrepancias sin claro ganador no tocan el código y van a «Pendiente».
  - **`build/nube-continuo.ps1`** (sin modelo, desacoplado y con el equipo despierto) rellena la cola cuando quedan menos de 6 tareas, encadena pasadas de `nube-ciclo.ps1` (3 a la vez, hasta 8 por pasada) y, entre pasadas, reintenta la CI intermitente y aplica la regla de unión. Topes: 50 sesiones y 10 h por lanzamiento, contando sesiones porque el saldo no se puede leer. Escribe `.proceso/informe-continuo.md` cada 2 h. `build/nube-ver.ps1` lo muestra en vivo.
  - **Regla de unión** (squash, sin `--admin`, como máximo 12 al día):
    - (a) `revisar-pr.ps1` da «unir»; o
    - (b) da «revisar» solo por tamaño o por un área sensible en `src/`, sin archivos prohibidos, con la CI en verde en Linux y Windows, con una descripción que dice que la regresión falla sin el arreglo y con «unir» de `revisar-pr-agy.ps1` (6 al día; un error 503 o de cuenta deja el PR pendiente, sin reintento).
    - Lo demás va a `pendientes-revision.md`.
    - Reintentos de CI: como máximo 2 por PR, solo con intermitencias conocidas o pruebas ajenas a los archivos del PR, anotadas en `intermitentes.md`.
  - **Frenos:** si main queda en rojo tras una unión y no es una intermitencia conocida, se congelan las uniones, se para y no se revierte nada sin Daniel. También para con 4 sesiones seguidas sin PR útil, si falla `gh` o al llegar a los topes.

## D-049. Gemini audita en solo lectura: uniones y zonas de la interfaz (14 de octubre de 2026). Sustituida por D-069

- **Decisión.** `build/auditar-agy.ps1` usa Gemini 3.8 Flash vía `agy` (modo plan, `--sandbox`, salida JSON con esquema) solo para leer. El material va como archivos de datos y nunca como instrucciones, y los informes van a `.proceso/gemini/`. Hay dos modos:
  - `-Uniones`: audita los PR unidos que todavía no se auditaron, con su diff y su descripción. Devuelve ok o sospechoso; los sospechosos van a `pendientes-revision.md` y nunca se revierte nada.
  - `-Area <zona>`: revisa la interfaz de una de las 5 zonas. Devuelve incongruencias, una propuesta de organización y qué probar.
  - Topes: 12 ejecuciones al día y 300 000 tokens por ejecución, con el material limitado de antemano (20 archivos o 150 KB). Un aviso de cuenta, términos o autenticación para sin reintentar; un 503 se reintenta una vez a los 30 min.
  - `agy` solo deja leer dentro de su carpeta de trabajo, así que arranca en la carpeta de datos.
- **Medido el 14 de octubre:**
  - Uniones: 12 PR y 3 sospechosos, con 421 885 tokens.
  - Zonas: biblioteca, 6 incongruencias y 575 428 tokens; inspector, 22 y 418 059; línea de tiempo, 7 y 549 571.
  - Diálogos y flujos de IA no dieron resultado: Gemini intentó ejecutar órdenes, que están prohibidas.
  - Todas las ejecuciones pasaron de los 300 000 tokens, porque Gemini relee los archivos. El tope sirve de aviso, no de límite real.

## D-050. Imágenes fijas como medios de duración libre y formato 14 (18 de octubre de 2026)

- **Decisión.** PNG, JPEG, WebP, BMP y TIFF entran como `MediaRef.IsStillImage`, con duración propia cero, sin tasa de cuadros ni audio. Los clips reciben 5 s desde `DefaultStillImageDuration`, preparado para Preferencias, y su origen virtual admite recortes sin límite de material. El formato 14 guarda el indicador; 13 → 14 conserva los medios anteriores como estaban.
- **Motor.** La foto sigue el carril de video con sus transformaciones, efectos, máscaras, transiciones y keyframes en tiempo del origen virtual. Solo pide el cuadro 0; `VideoDecoder` lo decodifica y retiene una vez por lector abierto. La subida BGRA conserva el alfa y premultiplica el color una sola vez para filtrar sin halos; los shaders lo desmultiplican al aplicar efectos y componen sobre las pistas inferiores. No se generan ni usan proxies de video para fotos.
- **Por qué.** Los generadores de títulos no representan archivos de la biblioteca. Mantener el medio y reutilizar el pipeline común evita otro compositor y sirve por igual a vista previa y exportación.

- **Ampliación de D-050 (18 de octubre de 2026; decisión provisional, Daniel puede cambiarla).** Se guarda en formato 13 si la biblioteca no contiene ninguna imagen fija, para conservar la apertura en Rodaje 1.0.1. Solo los proyectos con alguna foto se escriben en formato 14; en memoria se mantiene la versión actual.

## D-051. Distribución de la línea de tiempo y rueda como en Resolve (18 de octubre de 2026)

- **Contexto.** Con la línea de tiempo fija en 300 px y la fila de herramientas encima, a 1366×728 se veía una sola pista y ningún clip; el separador de 4 px no se encontraba, el zoom no se ajustaba al contenido y la rueda desplazaba en el tiempo, al revés que Resolve, CapCut y Final Cut. Sustituye la parte de D-033 sobre la barra de herramientas rápidas.
- **Decisión (de Claude, provisional; Daniel puede cambiarla).**
  - El alto de la línea de tiempo es el 42 % de la ventana, nunca menos de lo que deja ver tres pistas, y se guarda como proporción (`ajustes.json` versión 4 pasa el alto viejo a su proporción). Separador de 8 px con pestaña; doble clic y Ver › Distribución: «Equilibrada» (42 %), «Más visor» (30 %) y «Más línea de tiempo» (55 %).
  - El zoom se ajusta a toda la secuencia al abrir un proyecto y con su primer clip; Mayús+Z es «Ajustar a la secuencia».
  - Estilo Rodaje: la rueda baja por las pistas (o desplaza en el tiempo si se ven todas), Mayús+rueda desplaza en el tiempo, Ctrl+rueda hace zoom y Alt+rueda cambia el alto de la pista. Clásico sigue como Premiere.
  - Las herramientas rápidas pasan a un botón «Herramientas ▾» en la barra de la línea de tiempo, con los mismos grupos que el menú y la misma ayuda.

## D-052. Convertir HDR a SDR en el compositor común (24 de octubre de 2026)

- **Contexto.** La importación detectaba PQ y HLG, pero las texturas solo transportaban matriz YUV y rango. El compositor trataba los códigos HDR como SDR y la exportación los etiquetaba BT.709, sin convertir la transferencia ni los primarios.
- **Decisión (de Claude, provisional; Daniel puede cambiarla).** Primero HDR → SDR; el proyecto, los efectos y la salida siguen trabajando en SDR. La transferencia y los primarios viajan con `VideoColor` desde el flujo o el cuadro hasta la textura. `RenderShaders.SampleRgb`, compartido por los caminos simple y con efectos, convierte una sola vez antes de componer: PQ/HLG → luz lineal → primarios BT.2020 a BT.709 → Hable → curva BT.709. Los intermedios ya convertidos no repiten el mapeo.
- **Mapeo.** Hable, normalizado al blanco elegido y aplicado mediante una ganancia común a RGB, ofrece un hombro suave y conserva las proporciones de los canales dentro de la gama. Se elige frente a BT.2390 por su implementación compacta y porque no exige incorporar ahora los metadatos de mastering. PQ usa la EOTF absoluta de ST 2084; HLG usa inversa de OETF y OOTF de luminancia, gamma 1,2 a 1000 nits. Referencias: [ITU-R BT.2100](https://www.itu.int/rec/R-REC-BT.2100), [adaptación HLG de EBU](https://qc.ebu.io/apps/r167/) y [Hable en FFmpeg](https://ffmpeg.org/doxygen/trunk/vf__tonemap_8c_source.html).
- **Control.** «Brillo de referencia HDR», en Propiedades, se guarda en `rodaje.transform/hdrReferenceNits`, sin un formato de proyecto nuevo. Reutiliza keyframes, interpolación, deshacer y evaluación comunes a vista previa y exportación. 0 selecciona automáticamente 100 nits de blanco PQ o 1000 nits de pico HLG; 1–10000 fija la referencia. Desactivar la transformación devuelve la referencia automática, sin desactivar la conversión HDR.
- **Límites.** El blanco de referencia se normaliza a blanco SDR; luces PQ superiores se recortan, recuperables aumentando la referencia. Se limitan los colores fuera de BT.709; no se implementan gamut mapping perceptual, salida HDR ni metadatos dinámicos. La importación pasa a aviso informativo. SDR toma la misma rama anterior, sin operaciones de transferencia añadidas.
- **Verificación.** Cuadros sintéticos NV12/P010 creados en las pruebas: blanco, negro, tonos medios y colores contra vectores de referencia; igualdad de bytes de composición y exportación RGBA a igual resolución sin tramado; controles animables y etiquetas del decodificador; comparación de bytes SDR con el shader anterior congelado como fuente de prueba (sin binarios añadidos).

## D-053. Camino a HDR, 10 bits y RAW en cuatro fases (24 de octubre de 2026; propuesta, pendiente de Daniel)

- **Contexto.** Daniel pidió HDR → SDR y al revés, trabajar en HDR, 10 bits y RAW. Medido en [`hdr.md`](hdr.md): el intermedio RGBA16F (D-016) y la exportación de 10 bits ya conservan los 10 bits (877 de 877 desde una textura P010; 812 desde un archivo de rango completo, por aislar); se pierden en el visor (8 bits), las imágenes fijas, las fuentes de 12 bits, el intermedio del RAW (ProRes 10 bits Rec.709 recortado) y el color, que no conoce BT.2020, PQ ni HLG.
- **Propuesta (de Claude).**
  - Orden: A, HDR → SDR (D-052, Codex); B, cerrar los bordes de 8 bits; C, secuencias HDR en luz lineal BT.2020 (1,0 = 203 nits), visor HDR en scRGB, exportación HDR10/HLG con metadatos y SDR → HDR opcional por clip (BT.2446 A); D, RAW de 12–16 bits con intermedio de 12 bits y curva logarítmica.
  - El intermedio sigue en RGBA16F: basta para 10 bits en gamma y para HDR en lineal; RGBA32F duplicaría la memoria sin ganancia medible fuera del RAW.
  - La mezcla en gamma de D-016 se mantiene en SDR; en una secuencia HDR se mezcla en lineal (cambio de D-016 solo para HDR).
  - SDR → HDR se presenta como realce, no como recuperación: no está activado por defecto.
- **Pendiente de Daniel.** El orden (C antes que D o al revés), si «trabajar en HDR» entra en la 1.1 o más tarde, y el tamaño aceptable del intermedio RAW (ProRes 4444 XQ, unas 2,5 veces el HQ).

## D-054. Secuencias HDR en dos partes: primero el formato y la salida, después el compositor (24 de octubre de 2026)

- **Contexto.** La fase C de [`hdr.md`](hdr.md) (trabajar en HDR, SDR → HDR, exportar HDR10/HLG, visor HDR) no cabe en una sesión y toca el formato del proyecto, todos los shaders y el visor. Codex no tenía cuota; Claude hizo las partes 1 y 2 del encargo y dejó el resto descrito como encargo.
- **Decisión (de Claude, provisional; Daniel puede cambiarla).** La secuencia lleva `colorSpace` (`sdr-709`, `hdr-pq`, `hdr-hlg`; formato 15, que solo se escribe si hay una secuencia HDR, como el 14 con las fotos de D-050). La exportación de una secuencia HDR en HEVC Main 10, AV1 de 10 bits y ProRes sale en BT.2020 con PQ o HLG: el conversor de exportación codifica la composición (hoy SDR BT.709) a lineal → BT.2020 → PQ o HLG con el blanco en 203 nits (BT.2408), en una variante del shader (`#ifdef HDR`) para que el bytecode SDR sea el mismo de antes, byte a byte. En PQ, `ffmpeg.exe` recibe la pantalla de masterizado (BT.2020, D65, 1000/0,0001 nits) y MaxCLL/MaxFALL como opciones de entrada (`-mastering_display`, `-content_light`): NVENC, SVT-AV1 y x265 los escriben como SEI y MP4/MOV/MKV como `mdcv`/`clli`. HLG no lleva metadatos de masterizado. Las miniaturas y la tira de fotogramas convierten el HDR en la CPU con la misma curva que el compositor (`HdrToneMap`).
- **Lo que no cambia todavía.** El compositor sigue en SDR (D-052): las capas HDR se mapean a SDR y una secuencia HDR exporta, de momento, el rango SDR codificado en PQ o HLG (nada por encima de 203 nits). Por eso no hay todavía selector de espacio de color en la interfaz: se activa con la parte 2 (compositor en luz lineal BT.2020 con 1,0 = 203 nits, mezcla en lineal solo en HDR, SDR → HDR opcional, visor scRGB), descrita en `.proceso/diseno/encargos/hdr-fase-c-2.md`.
- **MaxCLL/MaxFALL.** Son valores declarados (`ExportColor.MaxCll`/`MaxFall`; 0 no los declara). Medirlos en la exportación exige conocerlos antes de arrancar el codificador: la medida va con la parte 2, como pasada previa opcional o por metadatos del contenedor al terminar.
- **Verificación.** Bytecode del shader SDR igual al congelado de antes; blanco SDR → 573 (PQ) y 721 (HLG) en 10 bits limitado en WARP; exportación real con NVENC, SVT-AV1 y ProRes leída con ffprobe (curva, primarios, matriz, metadatos y el blanco en el archivo); ida y vuelta del formato 15 y migración 14 → 15; vectores de referencia del mapa HDR → SDR de la CPU.

## D-055. Secuencias HDR en luz lineal BT.2020 y visor scRGB (24 de octubre de 2026; propuesta, pendiente de Daniel)

- **Contexto.** Con D-054 una secuencia HDR exportaba el rango SDR codificado en PQ o HLG: el compositor seguía en SDR y nada pasaba de 203 nits. La parte 2 de la fase C de [`hdr.md`](hdr.md) pone el compositor en HDR y abre el selector en la interfaz.
- **Decisión (de Claude, provisional; Daniel puede cambiarla).** En una secuencia con `colorSpace` HDR el compositor trabaja en luz lineal BT.2020 en RGBA16F con 1,0 = 203 nits (BT.2408) y sin recortar por arriba (`Compositor.ColorSpace`; la constante `hdr.w` llega a todos los shaders desde `QuadPipeline.Draw`). Cada capa entra por su curva: PQ y HLG a lineal sin Hable (el «Brillo de referencia HDR» de D-052 solo fija el pico HLG) y una capa SDR, un título o una imagen fija a 203 nits sin expandir. La mezcla de capas, las transiciones y los efectos van en lineal (cambio de D-016 solo en HDR): el color, la LUT, las ruedas, las curvas, la nitidez, el grano y el resplandor recortan solo por abajo (`Clip`) y el resplandor ya no pasa por gamma 2,2; lo que es [0, 1] por definición (índices de LUT y curvas, rampas, máscaras, modos de mezcla por shader) no cambia. La salida: el conversor de exportación codifica el lineal a PQ o HLG (variante `HDR`; la bandera 64 conserva el camino desde una composición SDR), o lo lleva a SDR BT.709 recortando lo que pasa de 203 nits (variante `TONEMAP`) cuando el códec o los bits no dan HDR; el presentador hace lo mismo en una pantalla SDR (`PresentHdr`, modo 1) y en una pantalla en modo HDR de Windows usa una cadena `R16G16B16A16_FLOAT` en scRGB (BT.709 lineal × 203/80; modos 2 y 3) con la preferencia «Visor HDR» Auto/Sí/No, como el visor de 10 bits de la fase B. «Formato del proyecto…» ofrece el espacio de color (SDR BT.709, HDR10 (PQ), HLG) en el mismo paso del historial que las medidas; el aviso de importación «HDR: se convierte a SDR» no sale en una secuencia HDR; la barra del visor dice «HDR10 (PQ) → SDR» cuando se ve recortado y el panel de exportación dice si la salida va en HDR10/HLG o por qué cae a SDR.
- **Por qué recortar y no Hable en la vista SDR.** Hable normalizado al blanco aclara los medios tonos (100 nits → 0,61 lineal en vez de 0,49): una capa SDR en una secuencia HDR no se vería igual que en una secuencia SDR. Con el recorte a 203 nits el SDR se ve exactamente como siempre y solo las luces HDR se saturan en pantalla, nunca en el archivo. Es la misma regla para el visor y para la exportación SDR de una secuencia HDR (`HdrLinearCompositorTests` lo compara a ±1).
- **Lo que no cambia.** Una secuencia SDR da los mismos bytes de antes: la capa (`LegacySdrShaders.Layer`), el presentador (`LegacySdrShaders.Present`) y el conversor SDR (bytecode congelado) se comparan en las pruebas; `hdr.w` vale 0 y todos los `Clip` son `saturate`.
- **Fuera de esta parte** (`.proceso/diseno/encargos/hdr-fase-c-3.md`): MaxCLL/MaxFALL medidos (siguen declarados), SDR → HDR por clip (BT.2446 A), LUT y curvas con entrada en PQ en HDR (hoy lo que pasa de 203 nits toma el borde de la tabla), la miniatura JPEG de la exportación y los osciloscopios en HDR (leen el lineal tal cual), y el blanco SDR del sistema en scRGB (se fija en 203 nits).
- **Verificación.** Blanco SDR en una secuencia PQ → 573 y en HLG → 721; un parche PQ de 1000 nits (código 723) sale en 723 del compositor lineal y recortaba a ≤ 575 en SDR; el color no recorta en HDR; bytes del presentador SDR iguales al shader congelado; vista previa HDR → SDR igual a la exportación `TONEMAP` (±1); exportación real del parche con NVENC y ProRes leída con ffprobe (`ExportBitDepthTests`); la elección Auto/Sí/No del visor HDR y la cadena scRGB en WARP.

## Se mantiene tras la revisión de bloque del 24 de octubre de 2026

- «Fotograma» para una imagen suelta y «cuadros/s» para la cadencia (#450).
- Lo escrito a mano en un cuadro numérico puede llegar al tope del modelo (10 000 % en escala) aunque el deslizador pare antes.
- El formato 15 solo se escribe cuando hay una secuencia HDR (D-054); las preguntas de D-053 siguen para Daniel.

## D-056. Personalización: tema, acento, escala y temas propios, sin skins (24 de octubre de 2026)

- **Contexto.** Daniel pidió la personalización de Rodaje (pendiente desde el 10-oct: pistas por defecto) y la pantalla de temas completa. La paleta era fija (grafito de D-027, `Palette.xaml` y `ControlColors.xaml` con colores literales) y Preferencias solo decía «La apariencia sigue el tema de Windows».
- **Decisión.**
  - **Qué entra:** tema por nombre (de serie Grafito, Claro y Alto contraste; propios en `%LOCALAPPDATA%\Rodaje\temas\<nombre>.rodaje-tema`, JSON con versión), acento (ocho de paleta o personalizado), escala de la interfaz (90–125 %), tamaño del texto de la línea de tiempo, editor de temas por grupos con vista previa en vivo y comprobación AA, espacios de trabajo desde Preferencias, formato y carpeta de los proyectos nuevos y el perfil `.rodaje-perfil` (apariencia, tema activo, espacios, proyecto nuevo, atajos y ratón).
  - **Qué no entra:** skins ni editor de controles (formas, tipografía, iconos). Los controles de WinUI toman del tema solo claro/oscuro y el acento: la familia del naranja de fábrica pasa al acento y los grises opacos se invierten en un tema claro; no toman un tinte de color. Las pistas de video y audio no tienen color propio (van con paneles y barras).
  - **Cómo se aplica en vivo:** los `SolidColorBrush` de la paleta y de `ControlColors.xaml` se recoloran en caliente (`ThemeResources.ApplyTheme`, el mismo camino que el contraste alto); nada de `RequestedTheme`, que exige reiniciar y dejaría los diálogos (fijados en oscuro) desacompasados. La escala es un `ScaleTransform` sobre la raíz con su tamaño dividido por la escala; los diálogos y menús flotantes quedan al 100 %.
  - **Contraste:** el acento se ajusta solo hasta 3:1 sobre los paneles (AA de controles) y se avisa; el editor lista las parejas texto/fondo bajo 4,5:1 y bordes bajo 3:1 sin impedir guardar. El tema «Claro» de serie sale de invertir los grises del grafito y oscurecer el naranja hasta 3:1.
  - **Lo que viene de fuera** (`.rodaje-tema`, `.rodaje-perfil`) pasa por `SafeText` (nombres), `WindowsFileNames` (archivos) y `Normalize` (valores acotados); un archivo roto no tumba la app: se ignora con aviso y se arranca en Grafito. Los temas de serie no se editan: se duplican.
- **Consecuencia.** `AppSettings` suma tema, acento, escala, fuente y formato de proyecto (sin subir la versión: valores con fábrica). «Seguir a Windows» se evalúa al arrancar y al guardar Preferencias, no al cambiar Windows en caliente. (Tres de estas reglas cambian en D-057.)

## D-057. Personalización, segunda vuelta: Windows en caliente, pistas con color y controles teñidos (31 de octubre de 2026; para la 1.0.3)

- **Contexto.** Daniel pidió la segunda vuelta de D-056 para la 1.0.3: «Seguir a Windows» sin reiniciar, color propio de las pistas de video y de audio, que un tema con paneles de color no deje los controles de WinUI en el gris de fábrica, el tamaño del texto de la línea de tiempo aplicado a lo ya dibujado y la región de arrastre de la barra de título comprobada con la escala.
- **Decisión.** Cambia tres reglas de D-056 (lo demás sigue):
  - **«Seguir a Windows» en caliente.** `ThemeResources` se suscribe a `UISettings.ColorValuesChanged` (llega en otro hilo y varias veces seguidas: pasa por `DispatcherQueue.RunLater`) y `WindowsThemeFollower`, sin WinUI, decide volver a aplicar solo si los ajustes siguen a Windows y el modo claro/oscuro es distinto del que se aplicó. Los botones de la ventana (minimizar, maximizar, cerrar) siguen al tema por el mismo evento. Con Preferencias abierto, la vista previa manda hasta que se cierre.
  - **Pistas con color.** `VideoTrackBrush` y `AudioTrackBrush` (filas y cabeceras; la principal conserva el tinte del acento) en `Palette.xaml`, `Themes.Slots`, el contraste alto y las parejas AA (texto principal sobre ellas). El `.rodaje-tema` sube a la **versión 2**: al leer uno de la 1 (suelto o dentro de un `.rodaje-perfil`), las pistas toman el color de los paneles, que es lo que se veía; `Themes.Normalize` migra y una versión mayor se sigue rechazando.
  - **Controles teñidos.** `ControlTint` (sin WinUI) deriva cada gris de `ControlColors.xaml` de la clave del tema de su nivel: fondo, barra, panel, control, al pasar, pulsado, borde y texto; los intermedios (fondo desactivado, borde de un menú, pista del deslizador) son mezclas entre dos claves con la cantidad que reproduce el gris en Grafito, así Grafito queda byte a byte como de fábrica y Claro igual que la inversión de antes. El blanco del texto al pasar va al polo del texto (blanco en un tema oscuro, negro en uno claro). Lo que no es un gris de fábrica (acento, peligro, transparente) no pasa por aquí; los pinceles de fábrica de WinUI siguen con la regla de D-056 (inversión en un tema claro). Una prueba lee `ControlColors.xaml` y exige que todos sus grises estén en la tabla.
  - **Texto en vivo.** `ThemeChanged` se dispara también con contraste alto (solo para el tamaño del texto); la línea de tiempo lo escucha: `TimelineRenderer.RefreshFonts` cambia los rótulos ya creados y las cabeceras se rearman porque `HeaderSignature` incluye el factor de fuente.
  - **Región de arrastre.** Ya no se deja a `Window.SetTitleBar` (mide el elemento sin la `ScaleTransform` de la raíz): `AppWindow.TitleBar.SetDragRectangles` con `TitleBarDragRegion` (sin WinUI), que pasa la posición y el tamaño del elemento en DIP sin escalar a píxeles con la escala de la interfaz y la del monitor y recorta a los botones de la ventana; se recalcula al cambiar el tamaño de la ventana, de la barra o la escala. Los diálogos y los menús flotantes siguen al 100 % y así se documenta.
- **Consecuencia.** Nada de esto entra en la 1.0.2: va en la 1.0.3 del CHANGELOG. Un tema propio guardado por la 1.0.2 se abre en la 1.0.3 sin tocar nada (migra solo); uno guardado por la 1.0.3 (versión 2) lo rechaza la 1.0.2 con el aviso de versión más nueva, como estaba previsto.

## D-058. HDR, fase C, parte 3: MaxCLL/MaxFALL medidos, SDR → HDR anclado en el gris, LUT y curvas por PQ, monitor de la ventana (31 de octubre de 2026; propuesta, pendiente de Daniel; va en la 1.0.3)

- **Contexto.** D-055 dejó para la parte 3 lo que faltaba para trabajar en HDR de verdad: los metadatos de luz eran declarados, un clip SDR no podía subir de 203 nits, la LUT y las curvas tomaban el borde de la tabla por encima del blanco, la miniatura de exportación y los osciloscopios leían el lineal tal cual, y «Visor HDR: Siempre» quemaba la imagen en un monitor SDR (hallazgo 79 del Reproductor). Detalle en [`hdr.md`](hdr.md), «Parte 3, hecha».
- **Decisión (de Claude, provisional; Daniel puede cambiarla).**
  - **MaxCLL/MaxFALL medidos, opcionales.** Una casilla del panel de exportación (solo con salida HDR10) añade una pasada previa que compone cada cuadro y lo reduce en la GPU (`ContentLightMeter`): el máximo y la media por cuadro de max(R, G, B) × 203 nits sobre la composición lineal entera. Opcional porque compone cada cuadro dos veces; sin ella siguen los valores declarados de D-054. Lo medido sale en el trabajo y en la notificación. Se mide la composición entera, no el recorte ni la escala de la salida.
  - **SDR → HDR anclado en el gris del 18 %, no el método A literal.** «Expandir a HDR» (`hdrExpand` de `rodaje.transform`, apagado) usa la curva inversa de BT.2446-1 método A normalizada al pico (`hdrReferenceNits`, 203–1000; 0 usa 1000) como forma del realce, pero con la ganancia anclada en el gris del 18 %: por debajo no cambia nada. El método literal multiplica el gris por 2,4 (18 → 76 nits de 100 → 1000) y un clip SDR dejaría de verse como en una secuencia SDR, contra la regla de D-055 (el SDR se ve exactamente como siempre; solo cambian las luces). La ganancia es una sola por píxel (conserva las proporciones RGB), como el mapeo de D-052. En una secuencia SDR no actúa.
  - **LUT y curvas en PQ.** En una secuencia HDR, una LUT se interpreta con entrada y salida en PQ BT.2020 (la convención de las LUT de HDR10) y las curvas se dibujan sobre la señal PQ; la luz lineal se codifica antes y se decodifica después (`LinearToPq`/`PqToLinear`). Una LUT pensada para SDR en gamma da otro resultado en HDR: se documenta, no se adivina.
  - **Miniatura y osciloscopios como el visor.** Recortan a SDR BT.709 lo que pasa de 203 nits (variante `TONEMAP` de la miniatura; `space.x` en los monitores), la misma regla que `PresentHdr` y la exportación SDR de D-055.
  - **HDR del monitor de la ventana.** `DisplayHdr` pregunta por DisplayConfig si el monitor de la ventana tiene el color avanzado activo; «Siempre» fuerza scRGB solo si no se sabe que ese monitor está en SDR, y «Automático» lo usa solo si se sabe que está en HDR. Si DisplayConfig no contesta, se cae a DXGI (algún monitor del adaptador) como hasta ahora.
- **Lo que no cambia.** Una secuencia SDR da los mismos bytes: `hdr.w` = 0 y `hdr.y` no se lee; el bytecode del conversor SDR sigue congelado y la miniatura SDR hace lo mismo de antes; los valores declarados siguen siendo la salida por defecto.
- **Fuera.** El blanco SDR del sistema en scRGB (`DISPLAYCONFIG_SDR_WHITE_LEVEL`), el cambio de monitor en caliente y la medida de luz sobre el recorte o la escala de la salida.
- **Verificación.** `SdrExpansionTests` (monotonía, gris del 18 % a ±1 %, blanco al pico; Linux), `HdrExpandTests` (la opción y el pico desde el motor), `HdrPart3Tests` (shader contra la referencia a ±3 códigos PQ, secuencia SDR sin cambios, LUT y curvas identidad con el parche de 1000 nits entero, miniatura y osciloscopios recortados, medidor de luz en WARP), `ViewerBitDepthTests` (la regla del visor con monitor conocido o no) y, larga, `ExportBitDepthTests.Measured_light_levels_reach_the_file` (lo medido llega al archivo por ffprobe con NVENC y ProRes).

## D-059. HDR, fase D, primera parte: el RAW se revela en la GPU del editor, con LibRaw de respaldo (1 de noviembre de 2026; propuesta, pendiente de Daniel; va en la 1.0.3)

- **Contexto.** La fase D de [`hdr.md`](hdr.md) (RAW sin perder profundidad) tenía dos trabajos distintos: el intermedio (ProRes 4444 XQ con curva logarítmica) y el revelado mismo, que hacía LibRaw en la CPU dentro de `modulo-raw` (AHD o lineal, hilos del módulo) y devolvía rgba16f por memoria compartida (70,8 MB por cuadro 4K). Daniel pidió el revelado en la GPU con respaldo en la CPU.
- **Decisión (de Claude, provisional; Daniel puede cambiarla).**
  - **El módulo lee, el editor revela.** `modulo-raw` 1.1.0 entrega el mosaico de Bayer sin interpolar con `mosaico` y el editor lo revela en la GPU con Malvar-He-Cutler (`GpuRawDeveloper`). El contrato entre el módulo y los reveladores es `RawDevelopParameters` (`Rodaje.Core/Raw`), con `MosaicDeveloper` como referencia en la CPU para las pruebas. La receta completa del revelado, el orden de las operaciones y las tolerancias están documentados en [`hdr.md`](hdr.md#d-raw-de-1216-bits).
  - **Respaldo en la CPU, sin cambios.** Sin GPU por hardware (WARP no cuenta), con un módulo sin `mosaico`, con un cuadro que no es Bayer RGB de 2×2 (X-Trans, Foveon, DNG lineal, girado o de píxeles anchos) o si Direct3D no crea el revelador, la importación va por `revelar` (LibRaw) exactamente como en la 1.0.2. Un módulo viejo con un editor nuevo y un módulo nuevo con un editor viejo siguen funcionando: la función nueva solo se llama si el saludo la anuncia.
  - **Un solo interpolado en la GPU.** «Calidad del revelado» (AHD o lineal de LibRaw) solo se ofrece en la CPU: en la GPU el interpolado es siempre el de Malvar-He-Cutler, mejor que el lineal y algo por debajo de AHD en bordes finos, y tan barato que no vale la pena ofrecer dos. El diálogo dice en cuál de los dos se revela y la notificación del final trae los milisegundos por fotograma, que es la cifra que falta medir en el RTX 3050 ([`hdr.md`](hdr.md#d-raw-de-1216-bits)).
  - **Lo que queda igual.** El intermedio sigue siendo ProRes 422 HQ Rec.709 de 10 bits con las luces recortadas en el blanco, con `espacio` y `curva` fijos en Rec.709; el GPU no recupera luces ni reduce ruido. La segunda parte de la fase D (intermedio de 12 bits con curva logarítmica, espacio a elegir, entrada en lineal a una secuencia HDR) sigue en [`hdr.md`](hdr.md#d-raw-de-1216-bits) como pendiente.
- **Consecuencia.** `modulo-raw` pasa a 1.1.0 (hay que empaquetarlo con `build\empaquetar-modulo.ps1` y subirlo al catálogo; la 1.0.0 instalada sigue revelando en la CPU). `SyntheticDng` expone el mosaico y los parámetros de revelado para las pruebas sin LibRaw.
- **Verificación.** Pruebas de la referencia en CPU, el shader en WARP y la importación de CinemaDNG detalladas en [`hdr.md`](hdr.md#d-raw-de-1216-bits) (`MosaicDeveloperTests`, `RawGpuDeveloperTests`, `MosaicTests` y `CinemaDngImportTests`).

## D-060. Render en caché por huella de cuadro, en ProRes 422 HQ, con carril virtual exclusivo (15 de noviembre de 2026; aprobada por Daniel como bloque; después de la 1.0.3)

- **Contexto.** Componer en la GPU es barato, pero apilar efectos 4K, desenfoque de movimiento, títulos por letra o muchos decodificadores tira cuadros, y sin GPU todo es lento (componer en WARP cuesta ~54 veces lo de la GPU). Los proxies bajan la resolución del origen, no ese coste. Diseño en [`propuestas/render-en-cache.md`](propuestas/render-en-cache.md); cifras en [`render-en-cache.md`](render-en-cache.md).
- **Decisión.**
  - **Huella por cuadro.** `FrameRecipe` reduce a 128 bits (SHA-256 truncado) todo lo que decide los píxeles de un cuadro, evaluado por `FrameEvaluator`, el mismo que usa la exportación (`OfflineTimeline`). Cada propiedad de los tipos de la composición está clasificada como incluida o excluida (el instante y el id del clip no entran: mover o deshacer conserva el verde) y una prueba con reflexión exige que no quede ninguna sin clasificar. El medio entra por `ContentFingerprint` (tamaño y SHA-256 de principio, medio y final), nunca por la ruta: sirve entre equipos. Sin receta: proxy, contenido que falta o aún carga (tomado de lo pedido, no de lo cargado), transición de paquete caída a fundido, análisis de estabilizar ausente, fuente que falta y reducción de ruido temporal activa.
  - **Fragmentos.** Hasta 2 s de cuadros seguidos en ProRes 422 HQ sin audio (también en 4K: la CPU lo decodifica a 1,65×; 4444 no llega), con su `.json` de huellas, en `%LOCALAPPDATA%\Rodaje\render` o `RODAJE_RENDER`; escritura atómica, tope con huellas protegidas y limpieza como los proxies. Nada en el `.rodaje`.
  - **Reproducir.** La cobertura se aplica al plan: un carril del caché encima y los carriles vivos recortados fuera de lo cubierto, así la selección caché / vivo es exclusiva para la demanda y la presentación sin tocar el planificador. `Reload` la retira en el acto y solo vuelve la de la revisión vigente.
  - **Calcular.** Cada fragmento es una exportación de un tramo con pausa cooperativa; el servicio calcula tras 3 s de reposo, uno a la vez, lo rojo antes que lo amarillo, y pausa al reproducir.
  - **Al exportar**, solo con la casilla «Usar el render en caché» (apagada por omisión) y en los cuadros equivalentes. Fuera de la primera versión: reducción de ruido temporal en caché y copia directa de fragmentos.
- **Consecuencia.** Nueva carpeta desechable y `RODAJE_RENDER`; `MediaDuplicates` usa `ContentFingerprint`; `TimelineStats.LateFrames`.
- **Verificación.** `FrameRecipeTests` (mutación de las 71 propiedades incluidas), `RecipeBuilderTests` (huella igual si y solo si la exportación compone lo mismo, cuadro a cuadro), `RenderCacheStoreTests`, `CacheCoverageTests` (2000 seeks y reproducción cruzando caché y vivo sin refrescos tarde), `RenderCacheJobTests` (fragmento igual byte a byte a una exportación ProRes HQ; pausa ≤12 ms en WARP), `RenderCacheServiceTests`, `RenderCostModelTests` y `RenderCacheBaselineTests` (medición).
- **En la app (F5b, 16-nov).** `RenderCacheHost` recorre en otro hilo cada plan del reproductor (150 ms después de la edición), pone la cobertura solo en la sesión y la revisión de las que salió, pinta la franja y calcula cada trozo sobre una copia del proyecto **del plan recorrido** (nunca de uno más nuevo: publicaría píxeles nuevos con huellas viejas). Franja de 4 px arriba de la regla, Secuencia › Calcular de entrada a salida (**Ctrl+Mayús+R**), Preferencias › Rendimiento, fila en Trabajos, casilla al exportar y captura `regla-cache` en la autoprueba. En la autoprueba y las medidas el modo es Apagado. `RecipeFormat.Chain` lleva la huella de los shaders (`RenderChain`), el preajuste y la versión de FFmpeg. Calcular va a 19,3 cuadros/s en 1080p con GPU (13,0 en WARP; antes 10,2 y 9,0): domina codificar ProRes en `ffmpeg.exe`; 2× tiempo real queda pendiente.
- **Tomado al construir (provisional).** La franja va arriba de la regla, no abajo junto a la marca de entrada y salida, para no taparse con ella. En modo Apagado la previsión y la franja siguen (no se calcula nada en disco). La previsión estima decodificar por la resolución del medio y abrir el decodificador en el primer cuadro de cada clip (45 ms por 2 Mpx); las transiciones no suman. «Borrar el render en caché» retira antes la cobertura, pero un fragmento que el decodificador aún tenga abierto se borra en la limpieza siguiente.
- **Revisión de bloque de F5b (Gemini, 16-nov).** Arreglado con su prueba: los recursos `file:` (LUT suelta, máscara) se resolvían mal y dejaban sin caché esos cuadros; la exportación seguía en la carpeta vieja tras cambiarla en Preferencias; un trozo corto pedido tras el último tramo pesado se encolaba antes de tiempo; sin saber el espacio libre (ruta de red) el cálculo quedaba bloqueado; un cuadro no consecutivo del mismo fragmento ganaba a otro continuo; el host retenía el último trabajo; la carpeta del proyecto no llegaba al recorrido ni a los trabajos. Pendiente: recorrer primero la ventana visible y 30 s alrededor del cursor en secuencias de horas; sumar las transiciones a la previsión; un contador de bytes en el almacén en vez de enumerar la carpeta.

## D-061. Editar por el texto: la transcripción es del medio y la línea de tiempo manda (15 de noviembre de 2026; aprobada por Daniel; después de la 1.0.3)

- **Contexto.** Quitar lo que sobra de lo que se dice (frases repetidas, muletillas, pausas) se hacía escuchando y cortando. Diseño completo en [`propuestas/editar-por-texto.md`](propuestas/editar-por-texto.md).
- **Decisión.** Una transcripción por medio, en tiempo del origen, guardada en el proyecto (`transcripts`, formato 16, solo si hay alguna: sin ella el archivo sigue en 15, 14 o 13). El panel es una vista calculada de la secuencia (`TranscriptDocument`), no un segundo modelo: cortar, recortar o cambiar la velocidad de un clip actualiza el texto sin hacer nada. Borrar y mover texto son las ediciones de siempre (`AnalysisEdits.RemoveSpans`, pegar insertando) en un solo paso del historial. Sin texto libre ni hablantes automáticos.
- **Opciones tomadas (las recomendadas del diseño).** La transcripción va dentro del `.rodaje`; sin fundido de audio en los cortes; una sola pista guía elegible; hablantes manuales; sin texto libre (F2 corrige una palabra); copiar clips a otro proyecto no lleva la transcripción; con «todas las pistas», una música que atraviesa la frase hace fallar el borrado entero con un aviso.
- **Tomado al construir (provisional).** La transcripción guarda las palabras en una sola línea del JSON (una hora pesa ~0,5 MB en vez de ~1,1). Mover una frase que cruza un hueco entre clips se rechaza («muévela por partes») en vez de copiar el hueco. Borrar algo que dura menos de un cuadro avisa en vez de no hacer nada. Un medio de más de tres horas se sigue subtitulando por clip, sin guardar la transcripción. Las teclas del panel (Supr, Retroceso, Ctrl+X/V/A/F) son fijas y solo valen con el foco en él. Las muletillas portuguesas se comparan con tildes («hã» sí, «há» no) y «é» es dudosa, no segura.
- **Pendiente tras la revisión de las fases 5 y 6 (Gemini).** «Recuperar» copia la velocidad del clip de audio también a su video y solo encuentra el video si es del mismo medio (con audio de grabadora externa enlazado, recupera solo el audio); «Mostrar lo quitado» no ve lo cortado de un medio si entre sus dos clips hay un plano de otro; asignar hablante a palabras de dos medios avisa en vez de repartirlo.
- **Revisión de bloque final (16-nov, Claude con lectura de ChatGPT).** Arreglado con su prueba: «Subtítulos automáticos» reutilizaba la transcripción tras reenlazar a un medio de otra duración (ahora pide otra pasada si difiere más de un cuadro); una palabra de más de 60 s con el centro dentro del clip no salía; «Empezar párrafo aquí» no partía el texto de un clip en reversa; «Recuperar» tras borrar sin ripple alargaba la secuencia en vez de llenar el hueco, y daba al video enlazado el tramo de origen del audio aunque tuvieran desfase. Medido además (Release, sin cobertura): borrar 50 frases en una hora con 200 clips enlazados entra en los 150 ms (prueba nueva de Rendimiento); guardar y abrir una hora transcrita suma unos 70 ms y no los 30 del diseño (probablemente porque la lectura pasa todo el JSON por `JsonNode` antes de migrarlo; con la cobertura activa, `ActiveWord` mide 3,5 µs en vez de 2). Pendiente: (1) el panel usa siempre `RippleScope.Track` y no el alcance elegido en la línea de tiempo; antes de pasarlo, `MoveWords` con `AllTracks` debe abrir el mismo espacio al pegar que el que cierra al borrar (hoy el pegado solo corre las pistas copiadas y desincroniza lo demás); (2) hecho: el panel avisa «puede no coincidir» tras reenlazar con otra duración; (3) el corte en el punto más bajo del nivel (`cutPoint` con `LevelEnvelope`) no se pasa desde la app: se corta en la mitad del hueco; (4) los tramos con voz sin palabra («[…]», riesgo 1) no se ofrecen; (5) una selección con muletillas de menos de un cuadro borra las demás y calla esas; (6) bajar lo que suma abrir una transcripción larga (leer `transcripts` sin pasar por `JsonNode`); (7) la prueba con un `ModuleManager` falso que cuente llamadas y las cifras de reproducir con el panel abierto (RTX 3050 y WARP).

## D-062. Intercambio de líneas de tiempo con EDL, FCPXML y OpenTimelineIO, en C# propio dentro del núcleo (15 de noviembre de 2026; aprobada por Daniel como bloque; después de la 1.0.3)

- **Contexto.** Rodaje solo entregaba renders; no podía llevar un montaje a etalonaje o sonido ni abrir uno hecho en otro editor.
- **Decisión.** Importar y exportar EDL CMX 3600, FCPXML 1.10 (se lee 1.8 a 1.13) y OpenTimelineIO en `Rodaje.Core/Interchange`, sin la librería de OTIO ni dependencias nuevas (`System.Text.Json` y un lector y escritor de XML mínimos propios: `System.Xml` sumaba 3,9 MB al exe con AOT, medido). La importación crea una secuencia nueva y reutiliza el reenlazado existente. Cada formato declara qué conserva (`Fidelity`), y de esa misma regla salen el informe de pérdidas y las pruebas de ida y vuelta. Rodaje → OTIO → Rodaje no pierde nada si nadie editó el archivo fuera, gracias a `metadata.rodaje`; si otro programa lo editó, manda lo estándar y solo recuperan sus ajustes de Rodaje los clips cuya huella coincide. Formato de proyecto 16 con `startTimecode` en la secuencia y `timecode`/`reel` en el medio, escrito solo si se usan. AAF y FCP 7 XML quedan fuera (FCP 7 XML, fase opcional).
- **Preguntas tomadas con la opción recomendada.** AAF no (se llega con el adaptador de OTIO o con Resolve); muestras escritas a mano según la especificación hasta tener exportaciones reales de Resolve, con la transformación de FCPXML marcada como aproximada; el menú nombra formatos, no programas; importar crea una secuencia nueva; TC de inicio por defecto `01:00:00:00`; sin CDL en la EDL; al leer una EDL, la tasa de la secuencia activa (29,97 con `DROP FRAME`).
- **Verificación.** Tablas de `SmpteTimecode`, ida y vuelta por propiedad con semillas fijas por formato, muestras con valor esperado, edición externa simulada, corpus hostil, rendimiento con 10 000 clips y paso nuevo de la autoprueba. Detalle en [`intercambio.md`](intercambio.md).
- **Resultado (15-nov).** Construido en F0–F6 (#508, #509, #519, #523, #525, #526, #530, #531 y el de F5): las tres ida y vuelta pasan con 500 semillas cada una, OTIO también sin `metadata.rodaje` y con edición externa; el exe crece 0,81 MB; la autoprueba con el paso nuevo pasa en 57,7 s. Cambios sobre el diseño: `SmpteTimecode` (ya existía `Rodaje.Engine.Presentation.Timecode`); XML propio en vez de `System.Xml` (3,9 MB medidos); importar pone la secuencia nueva como clip compuesto enlazado en pistas nuevas de la secuencia activa, porque la app no tiene dónde elegir otra secuencia principal; la huella de OTIO firma lo que el lector relee de la parte estándar. Los arreglos de la revisión de bloque (ChatGPT) están hechos; lo que queda está en «Pendiente» de `intercambio.md`.

## D-063. Interpolación de fotogramas por flujo óptico clásico en la GPU, sobre los planos del origen (15 de noviembre de 2026; aprobada por Daniel como bloque; después de la 1.0.3)

- **Contexto.** Una cámara lenta, una rampa de velocidad o un clip de 24 en una secuencia de 30 repiten cuadros y saltan. `FrameSampling` guardaba `blend` y `opticalFlow` desde el formato 4, pero estaban reservados y se veían como `nearest`. Diseño en [`propuestas/flujo-optico.md`](propuestas/flujo-optico.md); resumen en [`interpolacion.md`](interpolacion.md).
- **Decisión.** `opticalFlow` es flujo clásico propio (DIS de ida y vuelta en pirámide, consistencia para oclusiones, flujos al instante t de Super SloMo) en compute shader D3D11, el mismo en la vista previa y en la exportación, sin modelo ni descarga. Se interpola en los planos del origen (NV12, P010, P016) y sale un cuadro del mismo formato, así la geometría, el color y el HDR no cambian. Por encima de 4× cae a mezcla; en un corte de escena sale el cuadro más cercano. Un clip a 1× conserva el modo para conformar otra cadencia (`Normalize` y copiar atributos; `IsIdentity` no cambia). Sin subir el formato.
- **Opciones tomadas (las recomendadas).** F7 (calidad «IA» con RIFE en `modulo-vision`) queda para cuando Daniel la pida; los clips nuevos siguen en «Cuadro más cercano»; el modo vale también a 1×; marca «≈» junto a «◀» sin franja de render.
- **Verificación.** Pruebas del par y la fracción en Engine, referencia en la CPU (`FlowReference`) con PSNR sobre patrones sintéticos, el shader en WARP frente a la referencia, autoprueba con mezcla y flujo, y exportación larga medida contra la verdad. Detalle en [`interpolacion.md`](interpolacion.md).
- **Resultado (16 de noviembre de 2026).** F0 a F6 en `main` (#538, #550, #559, #547, #562, #558, #539 y el PR de F6). El shader iguala a la referencia (traslación de 8 px a t = 0,5: 76,87 dB los dos; oclusión: 43,69 dB los dos; corte de escena decidido igual). RTX 3050 Laptop: 2,42 ms por cuadro en 1080p y 8,70 ms en 4K, con 13,9 y 55,6 MiB de VRAM (objetivos 4 y 12 ms, 64 y 200 MB). Exportación a 0,25× de un patrón que se traslada 8 px por cuadro: flujo 40,65 / 40,89 / 40,93 dB en t = 0,25 / 0,5 / 0,75 (un cuadro real del origen da 40,33), mezcla 29,39 / 27,12 / 29,36 y cuadro más cercano 25,55 / 19,84 / 16,68; la vista previa en pausa y la exportación coinciden byte a byte. Revisión de bloque de Gemini: lo corto, arreglado; lo demás en «Pendiente» de [`interpolacion.md`](interpolacion.md).

## D-064. Plantillas de movimiento: datos con huecos con nombre que se instancian en lo que el motor ya dibuja (16 de noviembre de 2026; aprobada por Daniel como bloque el 15-nov; después de la 1.0.3)

- **Contexto.** Un rótulo inferior se armaba a mano con varios títulos y se copiaba y editaba cada vez; un estilo cubre una capa y un efecto o una transición traen valores fijos. Diseño completo en [`propuestas/plantillas-movimiento.md`](propuestas/plantillas-movimiento.md).
- **Decisión.** Elemento de paquete nuevo `motion-template` con el documento `rodaje.template` v1: `kind` (`title`, `transition` o `effect`), `body` (capas de título con su estilo completo, un `rodaje.preset` v2 o un `rodaje.effect` v1) y `parameters` con destinos por ruta sobre `body` (el segmento tras `layers` es el id de la capa). Instanciar es copiar `body`, escribir los valores y pasarlo por los lectores que ya existen, que siguen siendo la frontera de confianza. En el proyecto, un título de plantilla es un clip con generador `template` (no un clip compuesto: hoy los compuestos no se copian, al dividirlos comparten la secuencia y el historial solo captura una): guarda el documento como texto, los valores y las capas instanciadas, que es lo que dibuja el motor (una capa = un título más). Formato 16 solo si algún clip lleva un generador `template` (las transiciones y efectos de plantilla van en las opciones y no lo piden). Transiciones y efectos de plantilla guardan sus valores en las opciones y se reaplican.
- **Opciones tomadas (las recomendadas del diseño).** Formato 16 solo cuando hay plantillas; sin edición por dentro (primero «Convertir en títulos»); solo capas de texto (formas, como bloque aparte); el repositorio `rodaje-plantillas` se crea privado y CC0 hasta que Daniel lo publique; «Actualizar a» la versión nueva de una plantilla nunca es automático; la miniatura animada se genera en la máquina.
- **Hecho (16-nov).** Fases 0 a 5 en `main` (#541, #544, #553, #549, #548, #560): lector e instanciador, formato 16, edición y plan por capas, transiciones y efectos con valores, 22 plantillas en `rodaje-plantillas` (privado) y la interfaz (biblioteca «Plantillas» con miniatura animada, panel del inspector, «Guardar como plantilla…», exportar con `PackageWriter`, «Actualizar a X» y paso «plantilla» de la autoprueba). Revisión de bloque de Gemini sobre las fases 0 a 4, arreglada en #561: topes de los valores anidados y de `template.values`, validador que no revienta con `text` nulo, destinos sobre el id de una capa, capas con `start + end` ≥ duración y «Convertir en títulos» que borraba el clip sin capas visibles. Segunda revisión de Gemini, sobre la fase 5, arreglada en #563: un clip de plantilla ya no cuenta como título para el editor de texto; «Guardar como plantilla» respeta el borde en el mínimo del tamaño, no escribe animaciones desactivadas y da nombres de archivo válidos; «Actualizar a X» exige el mismo tipo y que los valores conservados valgan juntos; dejar un campo sin tocarlo no añade un paso al historial; la pista al arrastrar se elige con la duración real; miniaturas con temporal propio y tope de 64 MB; `PackageWriter` rechaza nombres reservados.
- **Verificación.** `TemplateReaderTests`, `TemplateInstantiatorTests` (mediana 0,71 ms con 16 capas), `TemplateModelTests`, `TemplateEditsTests`, `TemplateFormatTests` (500 rótulos guardados y reabiertos en 588 ms), `PackageWriterTests`, `MotionTemplateTests`, `MotionTemplateReviewTests` y el paso «plantilla» de la autoprueba (52,9 s en total, 0 cuadros perdidos). Tabla completa de lo medido en [`propuestas/plantillas-movimiento.md`](propuestas/plantillas-movimiento.md#24-rendimiento-cifras-objetivo).
- **Revisión local del 20 de diciembre.** El inspector permite restablecer cada valor o todos en un paso, avisa de familias ausentes e ignora la escritura pendiente de un control de otro clip. La vista previa conserva el último cuadro completo al editar en pausa. La autoprueba separa la espera hasta presentar el nuevo texto de la captura que lee la GPU. Las mediciones del visor y la biblioteca están en la [tabla de rendimiento](propuestas/plantillas-movimiento.md#24-rendimiento-cifras-objetivo).
- **Pendiente.** Corregir las pérdidas al arrancar con dos capas y al reproducir cuatro en 1080p60. Falta medir la composición con y sin rótulo y el coste por miniatura en un lote de plantillas distintas. El inspector no edita los parámetros de las plantillas de transición y de efecto, que tampoco tienen miniatura; no hay plantillas de fábrica ni `preview` del manifiesto mientras se genera la miniatura; «Guardar como plantilla» no lleva keyframes, efectos del clip ni formato por palabra. La caché de transiciones con valores no tiene tope de entradas (importará cuando el inspector las edite). Queda unificar cómo calculan la ventana de cada capa `TemplateEdits.ConvertToTitles` y `GeneratedClipPlan`, y revisar el nombre «Texto» de las pistas que crea «Convertir en títulos». Repaso con ratón en [`pruebas-a-mano.md`](pruebas-a-mano.md).
- **Preguntas abiertas (con la opción tomada).** Al convertir en títulos, los efectos del clip se copian a cada capa (no se recomponen como grupo: un desenfoque sobre cinco capas no se ve igual). Un trozo que ya quedó por debajo de `minSeconds` al dividir no se puede acortar más, solo alargar. Las plantillas propias de transición y de efecto salen en «Plantillas», no en Transiciones ni en Efectos. La miniatura quieta es el cuadro del medio, no el primero (que suele caer en plena entrada).

## D-065. HDR, fase D, segunda parte: intermedio FFV1 de 16 bits en PQ BT.2020, opcional, en lugar de ProRes 4444 XQ (15 de noviembre de 2026; aprobada por Daniel como bloque; después de la 1.0.3)

- **Contexto.** [`hdr.md`](hdr.md#d-raw-de-1216-bits) pedía ProRes 4444 XQ de 12 bits con curva logarítmica, pero el ProRes de ffmpeg solo codifica 10 bits y ni 12 bits con ninguna curva que guarde luces dan los 2000 niveles del criterio. Diseño: [`propuestas/hdr-12-bits.md`](propuestas/hdr-12-bits.md).
- **Decisión.** «Importar CinemaDNG» ofrece un segundo intermedio, FFV1 `yuv444p16le` en MKV, PQ BT.2020 con 1,0 = 203 nits, convertido por `zscale` desde media precisión lineal en planos (`GbrPlanes`). Los reveladores (GPU y LibRaw) dan lineal BT.2020 con la exposición sin recortar arriba. El diálogo propone el HDR si la secuencia activa es HDR; el ProRes 422 HQ Rec.709 sigue siendo el de las secuencias SDR, sin cambios. No cambian el módulo, el decodificador, los shaders ni el formato del proyecto.
- **Preguntas tomadas con la opción recomendada.** FFV1 de 16 bits y no ProRes 4444 XQ PQ de 10 bits (es lo único que da más de 2000 niveles); el modo por defecto sigue a la secuencia; sin CinemaDNG real, las cifras de tamaño son sintéticas; revelar al vuelo (fase E) queda anotado sin plan; sin P3 ni HLG en el intermedio.
- **Consecuencia.** Los intermedios HDR pesan unas 5–8 veces el ProRes HQ y FFV1 de más de 10 bits desde 1080p va con proxy. La curva logarítmica propia se descarta.
- **Verificación.** `GbrPlanesTests`, `CinemaDngImportTests` (rampa: 3030 niveles por la GPU y 2954 por LibRaw; PQ(203) y PQ(812) a +2 EV por los dos caminos), `RawIntermediateReadTests` (812 nits → 4,0; −2 EV → 1,0; ProRes SDR → 0,25) y `CinemaDngHdrMeasureTests` (RTX 3050: HDR/SDR 0,97 por la GPU y 1,00 por LibRaw; `GbrPlanes` 15,9 ms por cuadro 4K). Cifras en [`hdr.md`](hdr.md#d-raw-de-1216-bits).

## D-068. Rodaje se puede manejar por órdenes: puerta para agentes, apagada por defecto (9 de diciembre de 2026; aprobada por Daniel; para la 1.0.6)

- **Contexto.** Daniel quiere que un agente de IA arme, corte y exporte sin controlar la pantalla, y que eso mismo sirva para probar Rodaje de fondo. D-031 decía «la IA no edita»: sus módulos proponen y la persona aplica. Eso no cambia; lo nuevo es una entrada aparte para un agente que la persona conecta a propósito.
- **Decisión.** Va dentro de `Rodaje.exe`, no como complemento: modos `--cli`, `--mcp` y `--guion`, sin ventana, como `--autoprueba`. Con la app abierta hablan por una tubería con nombre que solo existe si se activa en Preferencias (apagada por defecto), solo para el usuario actual y con un token que la app genera al activarla. Las órdenes son un catálogo cerrado y versionado ([`api-agentes.md`](api-agentes.md)) que ejecuta los mismos comandos con deshacer que la interfaz: cada orden es un paso «Agente · …» del historial. La tubería reutiliza el marco del protocolo de módulos (D-031) con los papeles invertidos, sin cambiarlo.
- **Seguridad.** Ninguna orden ejecuta programas. Toda ruta debe caer en una carpeta autorizada. Quitar medios y sobrescribir una exportación piden confirmación (a la persona con la app abierta; `confirmar` explícito de fondo). `simular` prueba una orden sobre una copia. Cada llamada queda en `<datos>\agentes\registro.jsonl`. La puerta no escribe durante un gesto de la persona ni dentro de una sala de colaboración.
- **Límite conocido.** El token y el nombre de la tubería están en un archivo que solo lee el usuario: otro programa de ese mismo usuario puede leerlo. El token protege frente a otros usuarios, procesos aislados y conexiones accidentales, no frente a un programa malicioso que ya corre como el usuario (ese ya puede leer los proyectos).
- **Alternativas descartadas.** Un complemento `rodaje-agentes` en el catálogo (no es pesado y duplicaría la exportación fuera de la app); un protocolo propio (el de módulos ya da marco, límites, cancelación y AOT); mover la lógica de edición de la interfaz a `Rodaje.Core` (depende de `Rodaje.Media`, `Rodaje.Packages` y Preferencias).
- **Fuera de la v1.** Linux, un cliente de consola aparte para uso interactivo, la puerta dentro de una sala y las órdenes de las ~140 fábricas restantes, que entran por familias.
- **Verificación.** Pruebas de `Rodaje.App.Tests` (sin el interruptor no existe ninguna tubería; token erróneo; ruta fuera de carpeta; gesto abierto; sala) y los guiones de `tests/escenarios` con `build\escenarios.ps1`.

## D-069. La coordinación de agentes sale del repositorio (1 de enero de 2027; aprobada por Daniel)

- **Contexto.** D-045 a D-049 repartían el trabajo entre Gemini, la nube y Claude con trece scripts propios en `build/`. Ya no se usan: la delegación la hace T3 Code.
- **Decisión.** `AGENTS.md` dice cómo se reparte, se revisa y se integra. En `build/` solo queda lo que compila, prueba o publica Rodaje. Los scripts retirados (`gemini-*`, `nube-*`, `generar-cola-*`, `auditar-agy`, `revisar-pr*`) siguen en el historial de Git.
- **Ramas.** Solo `main` y `test` son permanentes. Daniel autoriza llevar `test` a `main` con las pruebas verificadas; etiquetas, releases y catálogo siguen pidiendo su permiso.
