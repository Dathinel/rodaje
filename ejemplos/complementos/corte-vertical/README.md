# Corte · Vertical

Cuatro estilos de texto y dos guías para montar entrevistas y partidas en 9:16. Contenido original de ejemplo bajo CC0-1.0. El archivo `corte-vertical-1.0.0.paquete` contiene siete JSON. Las fuentes se toman del equipo, con Segoe UI como primera opción y Arial como alternativa.

## Montar una pieza

En **Complementos → Comunidad**, elige la carpeta que contiene el archivo y revisa sus seis muestras. Después de instalarlo, abre una secuencia vertical y elige una guía en **Zonas seguras** del visor. Selecciona un clip de texto y haz doble clic en un estilo en **Biblioteca → Texto**.

| Guía | Composición en 1080 × 1920 |
| --- | --- |
| Gameplay y reacción | Cámara cuadrada de 360 × 360 arriba a la izquierda, marcador a la derecha, partida horizontal de 864 × 486 y subtítulos debajo. |
| Entrevista a dos | Dos cámaras de 864 × 486 apiladas. Cada una tiene una franja propia de 864 × 180 para dos líneas breves. |

Las guías dejan espacio para los controles del lateral derecho y el pie del vídeo. Son referencias de composición. Ajusta la posición de cada clip en el visor y comprueba el resultado en el teléfono. Las líneas de las guías se quedan fuera de la exportación.

- **Reel · Mandarina** convierte un titular corto en mayúsculas. Prueba «Punto de partido».
- **Subtítulo · Brasa** sigue la locución con un barrido naranja sobre grafito.
- **Voz A · Cielo** alinea a la izquierda sobre azul claro. Colócala bajo la cámara superior.
- **Voz B · Ciruela** alinea a la derecha sobre violeta oscuro. Colócala bajo la cámara inferior.

El resaltado necesita tiempos por palabra. Para distinguir a las personas también por escrito, añade sus nombres al inicio de cada turno. Los estilos se adaptan al lado corto del cuadro y usan placas opacas.

## Generar el paquete

El [empaquetador de Plano](../empaquetar.py) permite construir una sola carpeta mediante `build`. Desde la raíz del repositorio, en PowerShell con Python 3.9 o posterior, ejecuta

```powershell
@'
from hashlib import sha256
from pathlib import Path
from runpy import run_path

base = Path("ejemplos/complementos")
build = run_path(str(base / "empaquetar.py"))["build"]
name, data = build(base / "corte-vertical")
folder = Path("../outputs/Rodaje-comunidad")
folder.mkdir(parents=True, exist_ok=True)
target = folder / name
if not target.exists():
    with target.open("xb") as stream:
        stream.write(data)
if target.read_bytes() != data:
    raise SystemExit("Ya existe un archivo distinto con ese nombre.")
print(sha256(data).hexdigest(), name)
'@ | python -B -
```

El ZIP usa fechas fijas y ordena los archivos. La función incluye el manifiesto y los seis elementos declarados. Si cambias el contenido para distribuir otra versión, actualiza `version` en `paquete.json`.
