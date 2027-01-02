<p align="center">
  <img src="assets/marca/rodaje.svg" alt="Logotipo de Rodaje" width="112">
</p>

<h1 align="center">Rodaje</h1>

<p align="center">
  Editor de video para Windows: nativo, rápido y por capas.<br>
  Con IA que corre en tu equipo y sin cuentas ni suscripción.
</p>

<p align="center">
  <a href="https://github.com/Dathinel/rodaje/releases/latest"><img src="https://img.shields.io/github/v/release/Dathinel/rodaje?style=flat-square&labelColor=1D1D1D&color=E8833A&label=versi%C3%B3n" alt="Última versión publicada"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/licencia-GPLv3-E8833A?style=flat-square&labelColor=1D1D1D" alt="Licencia GPLv3"></a>
  <img src="https://img.shields.io/badge/Windows%2010%20y%2011-x64-E8833A?style=flat-square&labelColor=1D1D1D" alt="Windows 10 y 11, x64">
  <a href="https://github.com/Dathinel/rodaje/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/Dathinel/rodaje/ci.yml?branch=main&style=flat-square&labelColor=1D1D1D&label=CI" alt="Estado de la CI"></a>
</p>

<p align="center">
  <b><a href="https://github.com/Dathinel/rodaje/releases/latest">Descargar</a></b> ·
  <a href="docs/guia/primer-proyecto.md">Primer proyecto en 10 minutos</a> ·
  <a href="docs/guia/README.md">Guía</a> ·
  <a href="CHANGELOG.md">Novedades</a>
</p>

<p align="center">
  <img src="docs/guia/img/rodaje.png" alt="Ventana de Rodaje: biblioteca a la izquierda, visor con un título sobre un atardecer, inspector a la derecha y línea de tiempo con títulos, video y música">
</p>

## Descargar

Hay tres descargas en la [última versión](https://github.com/Dathinel/rodaje/releases/latest):

| | Para quién | Tamaño |
|---|---|---|
| **Instalador** | Lo normal. Se instala en tu usuario, sin permisos de administrador | 73 MB |
| **Portable** | Abrir sin instalar, también desde una USB | 112 MB |
| **Completo** | Trae los complementos y los módulos de IA, para equipos sin internet | 1,3 GB |

Necesita Windows 10 (19041 o posterior) u 11 de 64 bits y una tarjeta gráfica con DirectX 11. No hace falta instalar .NET. Más detalle en [Instalar Rodaje](docs/guia/instalar.md).

## Qué hace

- **Montar al fotograma exacto.** Cortar, recortar, ripple, roll, slip y slide, edición de tres y cuatro puntos, clips compuestos y pista principal magnética. Todo se deshace con `Ctrl+Z`.
- **Color y efectos en la GPU.** Ruedas de tres vías, curvas, LUT `.cube`, máscaras, transiciones y fotogramas clave.
- **Títulos y subtítulos.** Estilos, animaciones y plantillas sobre el visor, y subtítulos automáticos palabra por palabra.
- **Audio.** Sonoridad LUFS, ecualizador, compresor, bajar la música bajo la voz y grabar voz en off.
- **IA en tu equipo.** Subtitular, traducir, texto a voz, quitar ruido, quitar fondo, quitar silencios, reencuadrar en vertical y [montaje automático (beta)](docs/guia/montaje-automatico.md). Nada se sube a la nube.
- **Exportar.** MP4, MOV, MKV y WebM en H.264, HEVC, AV1, VP9 y ProRes, con cola en segundo plano y comprobación del archivo final.
- **Trabajar con otros.** [Edición en sala](docs/guia/README.md) entre equipos, intercambio EDL, FCPXML y OpenTimelineIO, [complementos](docs/guia/complementos.md) y [control por agentes](docs/guia/agentes.md) (CLI y MCP local).

## Cifras

Medidas en un portátil con Ryzen 7 7435HS y RTX 3050, Windows 11.

| | | Detalle |
|---|---|---|
| Ventana a la vista | 50 ms en caliente, 215 ms en frío | [Arranque](docs/arranque-y-distribucion.md) |
| Saltos al cuadro exacto | 2 864 de 2 864 | `VideoDecoderAccuracyTests` |
| Exportar 1 min en 1080p, dos capas y efectos | 9 s en H.264 por GPU | NVENC |
| Formatos comprobados | 37 de 37 | [Formatos](docs/formatos.md) |
| Pruebas automáticas | más de 15 000 en Windows; las capas sin interfaz, también en Linux y macOS | [CI](https://github.com/Dathinel/rodaje/actions/workflows/ci.yml) |

## Compilar y probar

`Rodaje.bat` prepara el entorno la primera vez (SDK de .NET 10 y FFmpeg LGPL, dentro de `.entorno\`, sin tocar el sistema), compila y abre el editor. `Probar.bat` corre las pruebas.

Para publicar con Native AOT hacen falta las Build Tools de Visual Studio 2022 con «Desarrollo para el escritorio con C++». El resto de órdenes, la convención de commits y la firma DCO están en [Cómo contribuir](CONTRIBUTING.md); la arquitectura, en [`docs/`](docs/README.md).

| Carpeta | Qué hay |
|---|---|
| `src/` | El editor, por capas: `Core`, `Media`, `Engine`, `Audio`, `Playback`, `Render`, `Export` y `App` |
| `modules/` | Los módulos de IA, cada uno en su proceso |
| `tests/` | Las pruebas de cada capa |
| `build/` | Compilar, medir y armar los instaladores |
| `docs/` | La guía de uso y la documentación técnica |
| `schema/` | El formato del proyecto `.rodaje` |
| `ejemplos/` | Complementos de muestra para copiar |
| `externo/` | Sala, el protocolo de colaboración (submódulo) |

## Ayuda

Mira primero la [solución de problemas](docs/guia/solucion-de-problemas.md). Si encuentras un fallo, [abre un aviso](https://github.com/Dathinel/rodaje/issues); si es de seguridad, sigue [SECURITY.md](SECURITY.md). Lo que ya se sabe que falta está en [Pendientes](docs/pendientes.md).

## Licencia

[GPLv3 con términos adicionales](LICENSE): puedes estudiar, modificar y redistribuir el código conservando el crédito. Los complementos que usan las interfaces públicas llevan la licencia que elija su autor. Un [permiso adicional](LICENSE-EXCEPTION) deja distribuirlo junto a los componentes de Microsoft que usa.

El nombre y el logotipo siguen [TRADEMARK.md](TRADEMARK.md). Avisos de terceros en [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
