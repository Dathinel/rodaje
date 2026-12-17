# Complementos

Rodaje viene completo como editor y exportador. Lo demás (transiciones, filtros con LUT, looks de cámara, estilos de texto, zonas seguras, fuentes, sonidos, preajustes de exportación, video 360, los codificadores x264/x265 y los módulos de IA) llega como **complementos**: archivos `.paquete` que se instalan desde la app. Cada uno vive en su propio repositorio de GitHub con su licencia.

## El gestor

**Complementos › Gestor de complementos...** abre la página. Esc la cierra.

Escribe «quitar ruido», «subtitular», «narración» o «tipografía» para encontrar una herramienta y ver dónde se usa. También puedes buscar por el nombre de un elemento instalado, su autor o su licencia. Para consultar el contenido de un paquete instalado, pulsa **Ver elementos** o **Ver funciones** en su ficha.

Si un módulo instalado avisa de que un modelo está dañado, abre **Ver funciones › Verificar y reparar**. La ficha muestra los modelos y sus tamaños. Rodaje comprueba su SHA-256 en segundo plano, incluso cuando el tamaño parece correcto. Reutiliza las copias locales válidas y descarga lo que falte. Puedes cancelar la operación. La búsqueda habitual del gestor solo consulta tamaños para evitar leer gigabytes al abrir la ventana.

El filtro de estado permite ver los instalados, los que faltan, las actualizaciones y los módulos a los que les faltan modelos. Un mismo módulo puede necesitar tanto actualización como modelos. **Limpiar** vuelve a mostrar el catálogo. Si estás sin conexión puedes consultar el inventario local y usar **Instalar desde archivo…**.

- Arriba encontrarás **Abrir carpeta**, **Recargar archivos locales** e **Instalar desde archivo…**.
- Sección **Contenido**: los paquetes de contenido del catálogo, todos CC0 salvo las fuentes (OFL):

  | Complemento | Qué trae |
  |---|---|
  | Transiciones (`rodaje-transiciones`) | 45 transiciones: deslizar, empujar, zoom con desenfoque, giro, barrido con luz, glitch, quemado de película, destello, luma y más |
  | Filtros (`rodaje-filtros`) | 13 looks con su LUT |
  | Cámaras (`rodaje-camaras`) | 9 LUT de log a Rec.709: S-Log3, V-Log, C-Log2, C-Log3, LogC3, BMD Film Gen5, F-Log, N-Log y HLG |
  | Títulos (`rodaje-titulos`) | 15 estilos de texto, con subtítulos y karaoke |
  | Fuentes (`rodaje-fuentes`) | 10 familias tipográficas libres |
  | Zonas (`rodaje-zonas`) | 12 guías de zonas seguras por formato |
  | Sonidos (`rodaje-sonidos`) | 50 efectos de sonido sintetizados |
  | Preajustes pro (`rodaje-preajustes-pro`) | 15 preajustes de exportación: maestros ProRes y DNxHR, emisión, cine, archivo y web |
  | Video 360 (`rodaje-360`) | activa el reencuadre de video 360 y sus preajustes |
  | Codificadores GPL (`rodaje-codificadores-gpl`, GPLv3) | x264 y x265 para exportar H.264/HEVC por CPU con la máxima calidad |

- La sección **Módulos de IA y codificadores** agrupa los programas opcionales de tu equipo. Consulta las funciones y los modelos en [IA local](ia-local.md).
- Cada fila muestra el nombre, el estado («No instalado», «Instalado · 1.0.0» o «Incluido · 1.0.0» si viene en la distribución completa), cuántos elementos trae, «Funciona en: …» y el enlace a su repositorio.

## Instalar, actualizar, desinstalar

- **Instalar**: descarga el paquete de las releases de GitHub, comprueba la firma del índice y el SHA-256 del archivo, y lo instala. Mientras baja, se ve el porcentaje y «Cancelar»; lo descargado se guarda y «Instalar» sigue desde ahí la próxima vez (también tras un apagón).
- **Actualizar**: aparece cuando el catálogo tiene una versión más nueva. Descarga y reemplaza la instalada; si algo falla a mitad, la versión anterior sigue en su sitio.
- **Desinstalar**: pregunta «¿Desinstalar «X»?». Los proyectos que usan sus elementos siguen abriendo; esos elementos se muestran como «falta el paquete» hasta que lo vuelvas a instalar. Lo incluido con el programa y lo propio no se desinstala.
- **Instalar desde archivo…**: elige uno o varios `.paquete` (por ejemplo, uno que te pasaron o uno hecho por ti). También puedes **soltar el `.paquete` en la biblioteca**.

Con más de una ventana de Rodaje abierta, desinstalar y actualizar se desactivan («Cierra las otras ventanas de Rodaje…»); instalar uno nuevo sí se puede.

Sin conexión, la página lo dice («Ahora no se pudo consultar el catálogo: …») y queda «Instalar desde archivo…». La distribución completa (`-completo.zip`) ya trae todo instalado.

## Comunidad

En **Complementos › Gestor de complementos… › Comunidad…**, pulsa **Elegir carpeta…**. Puede ser una carpeta local, sincronizada o compartida por tu equipo. Rodaje lee los archivos `.paquete` del primer nivel y recuerda la ruta en `complementos/comunidad.txt`. Para volver a consultar esa carpeta, pulsa **Actualizar**. **Olvidar** quita la ruta guardada y conserva tanto los archivos como los paquetes instalados.

Busca un elemento, autor, versión o licencia. Al abrir la ficha verás la compatibilidad, la versión instalada, el nombre del archivo y su huella SHA-256. Elige un elemento en **Vista previa** para consultar sus datos. En los estilos se muestra una combinación de texto y fondo, en las guías se dibujan los márgenes y en los WAV de hasta 4 MiB se muestra la forma de onda normalizada. El tamaño de la onda sirve para comparar momentos del mismo sonido.

El catálogo oficial mantiene su índice firmado. En Comunidad, el autor y la licencia son declaraciones del paquete. Comprueba su origen antes de confirmar **Instalar…**. Si conoces la huella publicada por el autor, compárala con la de la ficha. Rodaje vuelve a comprobar el SHA-256 y detiene la instalación si el archivo cambió desde la consulta. **Actualizar…** en la ficha requiere una versión posterior del mismo paquete con el mismo autor declarado. Para desinstalarlo, pulsa **Volver al gestor** y busca el paquete en **Instalados**.

**Compartir paquete…** permite elegir un `.paquete` propio y una carpeta de destino diferente. Revisa la licencia y la ruta antes de confirmar. Rodaje valida el contenido y guarda una copia con el identificador y la versión, por ejemplo `plano-lectura-1.0.0.paquete`. Si ya existe ese nombre, elige otra carpeta o prepara una nueva versión. Se conservan el original y cualquier copia previa. Rodaje no sube archivos a un servidor. Si la carpeta está sincronizada, su servicio de sincronización puede distribuir la copia.

Se admiten estilos de texto, zonas seguras, WAV, preajustes de exportación, filtros, LUT, transiciones, efectos y plantillas de movimiento. Los módulos, ejecutables, fuentes y formatos desconocidos se omiten, igual que los identificadores reservados y los nombres del catálogo oficial. **Ver avisos** indica qué archivos necesitan atención. Cada consulta admite hasta 100 paquetes, 512 MiB en disco y 1 GiB descomprimido. Cada `.paquete` puede ocupar hasta 128 MiB en disco y 256 MiB descomprimido, con un máximo de 1024 entradas y 512 elementos. Divide las colecciones más grandes en varias carpetas.

## Ampliar el catálogo con material propio

La [colección Plano](../../ejemplos/complementos/) incluye los archivos originales y el script para generar paquetes locales. Puedes partir de un estilo de texto, una guía de encuadre o un preajuste de entrega. Elige un identificador de paquete nuevo y conserva los identificadores de los elementos entre versiones para que los proyectos puedan encontrarlos.

## Dónde quedan

`%LOCALAPPDATA%\Rodaje\complementos\`:

| Carpeta | Qué hay |
|---|---|
| `paquetes\<id>\` | Paquetes de contenido instalados |
| `modulos\<id>\` | Módulos de IA |
| `modelos\<sha256>` | Modelos de los módulos, uno por hash (compartidos entre módulos) |
| `propios\` | Lo que creas tú: transiciones guardadas desde el inspector, estilos de texto, zonas seguras |
| `descargas\` | Descargas a medias |

## Cómo se usa lo instalado

- **Transiciones, filtros y looks de cámara**: en la biblioteca, categorías Transiciones y Filtros (riel izquierdo). Se arrastran a la línea de tiempo o al clip, o doble clic para aplicarlos al clip seleccionado.
- **LUT**: en Filtros del inspector, el filtro Color y LUT ofrece las LUT de los paquetes y «Cargar .cube…».
- **Estilos de texto**: en la categoría Texto de la biblioteca; doble clic cambia el estilo del título seleccionado.
- **Zonas seguras**: en el menú de zonas del reproductor, debajo de las de fábrica.
- **Sonidos**: en Audio › Sonidos de paquetes de la biblioteca; el botón de preescucha o el menú permiten escuchar y detenerlos, el doble clic los añade en el cursor y también puedes arrastrarlos a la línea de tiempo.
- **Preajustes de exportación y codificadores**: aparecen en el diálogo de exportar.
- **Video 360**: el efecto de reencuadre aparece en Filtros con el complemento instalado.
- **Fuentes**: quedan disponibles en la pestaña Texto. Si abres un proyecto que usa una fuente de un paquete que no tienes, el panel Texto lo avisa.

## Crear los tuyos

Un `.paquete` es un zip con `paquete.json` en la raíz y los archivos que nombra. No lleva código. Mínimo:

```json
{
  "formatVersion": 1,
  "id": "mis-transiciones",
  "version": "1.0.0",
  "kind": "content",
  "name": "Mis transiciones",
  "author": "Tu nombre",
  "license": "CC0-1.0",
  "apps": ["rodaje"],
  "items": [
    { "id": "barrido-suave", "kind": "transition", "name": "Barrido suave", "file": "transiciones/barrido-suave.json" }
  ]
}
```

Tipos de elemento: `transition` (una transición hecha con keyframes y mezcla), `filter` (un look: ajustes de color más una LUT), `effect`, `lut` (`.cube` 3D), `text-style`, `safe-zones`, `font` (ttf/otf con su licencia), `template`, `sound` y `export-preset`. La forma de cada JSON está en [formato-paquete.md](../formato-paquete.md).

La forma más rápida de empezar es copiar uno de los repositorios de ejemplo, [`Dathinel/rodaje-transiciones`](https://github.com/Dathinel/rodaje-transiciones) o [`Dathinel/rodaje-filtros`](https://github.com/Dathinel/rodaje-filtros): cada uno trae el manifiesto, las fuentes y un `empaquetar.ps1` que deja `dist\<id>-<versión>.paquete`. Pruébalo con «Instalar desde archivo…».

Otra forma de empezar: lo que guardas desde la app («Guardar como transición…» en Propiedades, «Guardar como estilo» en Texto, «Guardar» en el editor de zonas seguras) queda como JSON en `complementos\propios\`; esos archivos sirven tal cual dentro de un paquete.

Para escribir un **módulo de IA** (un programa aparte, en cualquier lenguaje), la guía es [protocolo-modulos.md](../protocolo-modulos.md). Un complemento puede llevar la licencia que elija su autor (término 4 de `LICENSE`).
