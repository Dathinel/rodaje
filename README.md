<p align="center">
  <img src="assets/marca/rodaje.svg" alt="Logotipo de Rodaje" width="128">
</p>

<h1 align="center">Rodaje</h1>

<p align="center">
  Editor de video nativo para Windows: rápido, por capas, con la comodidad de los editores modernos y la precisión de uno profesional.<br>
  Compilado de antemano con Native AOT: sin dependencias pesadas externas ni necesidad de instalar .NET.
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/licencia-GPLv3-E8833A?style=flat-square&labelColor=1D1D1D" alt="Licencia GPLv3"></a>
  <a href="https://github.com/Dathinel/rodaje/releases/latest"><img src="https://img.shields.io/github/v/release/Dathinel/rodaje?style=flat-square&labelColor=1D1D1D&color=E8833A&label=versi%C3%B3n" alt="Última versión publicada"></a>
  <a href="CHANGELOG.md#sin-publicar"><img src="https://img.shields.io/github/commits-since/Dathinel/rodaje/latest?style=flat-square&labelColor=1D1D1D&color=E8833A&label=cambios%20sin%20publicar" alt="Cambios desde la última versión"></a>
  <img src="https://img.shields.io/badge/Windows-x64-E8833A?style=flat-square&labelColor=1D1D1D" alt="Windows x64">
  <img src="https://img.shields.io/badge/.NET-10-E8833A?style=flat-square&labelColor=1D1D1D&logo=dotnet&logoColor=white" alt=".NET 10">
  <a href="https://github.com/Dathinel/rodaje/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/Dathinel/rodaje/ci.yml?branch=main&style=flat-square&labelColor=1D1D1D&label=CI" alt="Estado de la CI"></a>
</p>

> **[Montaje automático local (beta)](docs/guia/montaje-automatico.md)** · Abre **Herramientas › Montaje automático** y elige entre ocho estilos. Rodaje prepara una secuencia editable y conserva el original.

## Descargar

La última versión es la **[1.0.9](https://github.com/Dathinel/rodaje/releases/latest)**. Puedes elegir el **instalador** por usuario, el **portable** para abrirlo sin instalar o el **completo** con complementos y módulos de IA. Detalle en [Instalar Rodaje](docs/guia/instalar.md).

La 1.0.9 es una versión de correcciones: guardado y recuperación, curvas y fotogramas clave, subtítulos, intercambio EDL, FCPXML y OTIO, exportación y colaboración. El detalle está en el [historial de cambios](CHANGELOG.md).

Explora los controles con [relieve opcional y búsqueda de acciones](docs/guia/personalizacion.md), [carpetas de material en bruto](docs/guia/edicion.md#organizar-el-material-en-bruto), [MCP local](docs/guia/agentes.md), [complementos](docs/guia/complementos.md) y [mejoras para líneas de tiempo largas](docs/rendimiento-linea-tiempo.md).

## Qué es y qué hace

Rodaje es un editor de video no lineal (NLE) de alto rendimiento enfocado en la agilidad de montaje y el respeto a los recursos del sistema:

- **Montaje al fotograma exacto:** Cortar (S), recortar (Q/W), ripple, roll, slip, slide, edición de 3 y 4 puntos, clips compuestos y pista principal magnética. Todo cambio tiene soporte multinivel de deshacer (`Ctrl+Z`).
- **Aceleración por GPU:** Composición completa y corrección de color en Direct3D 11 con ruedas de 3 vías, curvas, tablas LUT `.cube`, máscaras bezier, transformaciones animadas con fotogramas clave y transiciones fluidas.
- **Títulos y subtítulos vectoriales:** Creación de rótulos sobre el visor con estilos configurables, plantillas y subtitulado automático local por IA con marca de tiempo precisa palabra por palabra.
- **Audio profesional:** Medición de sonoridad LUFS en tiempo real (EBU R128), ducking inteligente (bajar música bajo la voz), ecualización, compresor y grabación directa de voz en off.
- **IA local sin nube:** Subtitulado con Whisper, traducción, texto a voz, reducción de ruido neuronal, eliminación de silencios y reencuadre vertical. Todo se ejecuta en tu hardware: nada sale de tu equipo.
- **Exportación flexible y fiable:** Salida a MP4, MOV, MKV y WebM (H.264/HEVC por GPU, AV1, VP9, ProRes), cola persistente en segundo plano y verificación automática con `ffprobe`.

## Cómo se usa

1. **Crear o abrir:** Al iniciar, elige una plantilla (16:9 horizontal, 9:16 vertical para redes) o pulsa `Ctrl+N`.
2. **Importar medios:** Arrastra videos, fotos o canciones a la biblioteca o pulsa `Ctrl+I`.
3. **Editar en la línea de tiempo:** Arrastra clips a las pistas. Corta con `S`, elimina el sobrante con `Supr`, o recorta rápidamente con `Q` y `W`.
4. **Ajustar propiedades:** Selecciona un clip para modificar volumen, color, velocidad o efectos en el inspector de la derecha. Las funciones de IA (quitar fondo, reencuadre, subtítulos, reducir ruido) están en el menú **Herramientas**.
5. **Exportar:** Pulsa `Ctrl+E`, elige tu resolución y códec, y pulsa **Exportar**.

Consulta la [Guía de inicio paso a paso](docs/guia/primer-proyecto.md) para un tutorial completo de 10 minutos.

## Cómo se compila y prueba

El entorno de compilación (SDK de .NET 10 y bibliotecas LGPL de FFmpeg) se descarga automáticamente de forma aislada en `.entorno\`; no se instala nada en el sistema global.

### Requisitos
- Windows 10 (versión 19041 o posterior) o Windows 11 de 64 bits (x64).
- Visual Studio Build Tools 2022 con la carga «Desarrollo para el escritorio con C++» (necesario únicamente para la publicación con Native AOT).
- Tarjeta gráfica con soporte para DirectX 11.

### Pasos rápidos

| Tarea | Comando / Acción |
|---|---|
| **Compilar y abrir el editor** | Doble clic en `Rodaje.bat` (prepara el entorno en el primer inicio y publica en `dist\Rodaje\`) |
| **Correr toda la suite de pruebas** | Doble clic en `Probar.bat` (más de 15 000 pruebas automatizadas) |
| **Probar la interfaz nativa y la GPU** | `pwsh -NoProfile -File build/probar-interfaz.ps1` genera una toma con audio y deja capturas, lista de acciones y métricas en `TestResults`. Con `-PlanoFijo` se detiene el movimiento antes del giro. |
| **Probar MCP y la CLI** | Después de compilar, `pwsh -NoProfile -File build/probar-mcp.ps1` recorre las 24 herramientas con medios de prueba y verifica la exportación. |
| **Medir cobertura de código** | `Probar.bat cobertura` (Core ≥ 99 %, Export ≥ 90 %) |
| **Comandos de dotnet** | `build\dotnet-local.cmd <argumentos>` (ejemplo: `build\dotnet-local.cmd test`) |
| **Generar instalador y paquetes** | `powershell -ExecutionPolicy Bypass -File build\distribuir.ps1` |

## Cifras y evidencias técnicas

Medidas en banco de pruebas estándar (AMD Ryzen 7 7435HS, NVIDIA RTX 3050 Laptop GPU, Windows 11):

| Métrica / Prueba | Cifra comprobada | Evidencia |
|---|---|---|
| **Arranque en frío (Native AOT)** | **215 ms** (interfaz completa usable en ~750 ms) | [Arranque y distribución](docs/arranque-y-distribucion.md) |
| **Arranque en caliente** | **50 ms** hasta ventana visible | [Arranque y distribución](docs/arranque-y-distribucion.md) |
| **Precisión de salto de fotograma** | **2 864 de 2 864** saltos aleatorios en el cuadro exacto | `tests/Rodaje.Media.Tests/VideoDecoderAccuracyTests.cs` |
| **Sincronía audiovisual** | **0 cuadros de deriva** en reproducción de 10 minutos | Pruebas de integración de reloj WASAPI / D3D11 |
| **Velocidad de exportación** | 1 min 1080p con 2 capas y efectos a H.264 en **9 segundos** (~200 fps) | Exportador GPU NVENC con buffer de cuadro directo |
| **Matriz de compatibilidad de formatos** | **37 de 37** formatos de video/audio/imagen validados | [Matriz de formatos](docs/formatos.md) |
| **Suite de pruebas automáticas** | **Más de 15 000 pruebas** superadas en Windows; los proyectos multiplataforma, también en Linux y macOS | CI de GitHub Actions (`ci.yml`) |
| **Advertencias de compilación AOT** | **0 advertencias** (AOT y recortador limpios) | Compilación estricta con Native AOT |

## Auditoría de la 1.0.9

El 29 y el 30 de diciembre de 2026 se depuró Rodaje con varios modelos de IA (DeepSeek, ChatGPT/Codex, Claude y Gemini): unos buscaron fallos y otros los comprobaron y corrigieron.

| Dato | Cifra |
|---|---|
| Paquetes de código revisados en el barrido | 633 de 1 142 previstos |
| Fallos confirmados por lectura durante el barrido | 107 |
| Correcciones incluidas en la 1.0.9 | Más de 100 |
| Pruebas en Windows (CI) | 15 433 superadas, 291 omitidas, 0 fallidas |

Lo que queda pendiente:

- 509 paquetes del barrido sin revisar.
- El botón «Convertir en keyframes» sigue activo con animaciones por línea, palabra o letra; al pulsarlo avisa y no cambia nada.
- Una prueba de la puerta de agentes falló una vez con el equipo muy cargado.
- La colaboración está cubierta por pruebas automáticas, pero no se repasó a mano entre dos equipos.

Una auditoría reduce los fallos; no garantiza que no quede ninguno. Si encuentra uno, [abra un aviso](https://github.com/Dathinel/rodaje/issues).

## Documentación

- **[Guía de usuario completa](docs/guia/README.md):** [Instalación](docs/guia/instalar.md), [Primer proyecto](docs/guia/primer-proyecto.md), [Edición](docs/guia/edicion.md), [Color e imagen](docs/guia/imagen.md), [Audio](docs/guia/audio.md), [Títulos y subtítulos](docs/guia/titulos-y-subtitulos.md), [IA local](docs/guia/ia-local.md), [Exportación](docs/guia/exportar.md), [Atajos](docs/guia/atajos.md) y [Solución de problemas](docs/guia/solucion-de-problemas.md).
- **[Historial de cambios](CHANGELOG.md):** Novedades de la versión 1.0.9 y versiones previas.
- **[Cómo contribuir](CONTRIBUTING.md):** Entorno de trabajo, convención de commits, firma DCO y flujo de pull requests.
- **[Arquitectura interna](docs/README.md):** Documentación técnica detallada de cada capa (`Core`, `Media`, `Engine`, `Audio`, `Playback`, `Render`, `Export`, `App`).

## Licencia

Publicado bajo licencia [GNU General Public License v3.0 con términos adicionales](LICENSE) (Sección 7): código abierto para estudiar, modificar y redistribuir con crédito conservado. Los complementos que interactúan mediante las interfaces públicas pueden conservar la licencia que defina su autor. Un permiso adicional de la Sección 7 ([LICENSE-EXCEPTION](LICENSE-EXCEPTION)) permite distribuirlo junto al Windows App SDK, el Windows SDK, WebView2 y el runtime de Visual C++, que siguen bajo sus términos de Microsoft.

Marcas y logotipos sujetos a [TRADEMARK.md](TRADEMARK.md). Avisos de terceros en [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
