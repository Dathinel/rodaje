# Índice de la documentación de Rodaje

Mapa de los documentos técnicos y las guías de Rodaje. Cada documento aparece una sola vez y los directorios con varias páginas tienen su propio índice.

## Guía de usuario

| Documento | Qué cuenta |
|---|---|
| [Guía de Rodaje](guia/README.md) | Índice de las páginas para quien usa la app: instalar, primer proyecto, edición, montaje automático, imagen, audio, títulos, IA local, exportar, complementos, atajos y solución de problemas |

## Arquitectura

| Documento | Qué cuenta |
|---|---|
| [Arquitectura de Rodaje](arquitectura/README.md) | Capas del código, reglas que las atraviesan, herramientas de compilación y pruebas, con un documento por capa |
| [`IGpu`: la capa de GPU](igpu.md) | Contrato vigente de la capa de GPU para D3D11 y Vulkan, sincronización y nivel *Raster* de Unicomp |
| [Manifiesto de variantes de shader y compilación a SPIR-V](shaders-spirv.md) | Variantes de shader, manifiesto centralizado e infraestructura de compilación previa a SPIR-V |
| [Arranque y distribución](arranque-y-distribucion.md) | Tiempos de arranque, lanzador AOT, entrega portable e instalador, y por qué sigue con WinUI 3 |

## Formatos y extensiones

| Documento | Qué cuenta |
|---|---|
| [Formato de proyecto `.rodaje`](formato-proyecto.md) | Especificación del archivo JSON, tiempo en ticks racionales y validación |
| [Formato `.paquete`](formato-paquete.md) | Empaquetado zip para plantillas, filtros, transiciones, tablas LUT y contenido descargable |
| [Formatos compatibles](formatos.md) | Contenedores, códecs de video, audio e imágenes que se leen y exportan |
| [HDR, 10 bits y RAW](hdr.md) | Profundidad de color en cada punto de la cadena y plan de HDR, 10 bits y RAW |
| [Intercambio con otros editores](intercambio.md) | EDL CMX 3600, FCPXML y OpenTimelineIO: qué se conserva, código de tiempo y reenlazado |
| [Protocolo de módulos de IA](protocolo-modulos.md) | Comunicación con módulos de IA por tuberías nombradas y memoria compartida |
| [Descarga de complementos y distribución](descarga.md) | Catálogo firmado, paquetes, módulos y publicación de contenido |
| [Variables de entorno](variables-entorno.md) | Opciones `RODAJE_*` de depuración, carpetas de datos y ajustes de laboratorio |
| [Resoluciones estándar](resoluciones-estandar.md) | Tamaños estándar, aviso ante formatos raros y ajuste de formato al exportar |
| [API para agentes](api-agentes.md) | Órdenes para manejar Rodaje sin tocar la pantalla, con permisos y límites |

## Rendimiento

| Documento | Qué cuenta |
|---|---|
| [Rendimiento con keyframes y con material de muchos fps](rendimiento-keyframes.md) | Por qué se saturan los títulos con muchos keyframes y el material de alta cadencia, y qué se puede medir |
| [Rendimiento de la línea de tiempo](rendimiento-linea-tiempo.md) | Costes de indexación y validación en montajes largos y cómo se reducen |
| [Interpolación de fotogramas](interpolacion.md) | Cuadros intermedios por mezcla o flujo óptico en la GPU para cámara lenta, rampas y otra cadencia |
| [Render en caché](render-en-cache.md) | Tramos pesados precalculados a fragmentos ProRes 422 HQ por huella de cuadro |

## Linux y Mac

| Documento | Qué cuenta |
|---|---|
| [Linux y macOS: resultado de la fase 0](linux-y-mac/mac-y-linux-fase0.md) | Pruebas de concepto medidas en la CI, veredicto y semanas |
| [Linux y macOS: fases 1 y 2](linux-y-mac/mac-y-linux-fase1.md) | Núcleo portátil, protocolo de módulos por socket Unix, rutas, catálogo por sistema y FFmpeg LGPL |
| [Linux y macOS: fase 3](linux-y-mac/mac-y-linux-fase3.md) | Render y Export sobre `IGpu` en Windows, huellas de píxeles, rendimiento y arranque |
| [Linux y macOS: fase 4](linux-y-mac/mac-y-linux-fase4.md) | Motor Vulkan, compilación de shaders y pruebas en Linux y macOS |
| [Linux y macOS: fases 5, 6 y 7](linux-y-mac/mac-y-linux-fase5-7.md) | Títulos con HarfBuzz, audio con PulseAudio y CoreAudio, y módulos por sistema |
| [Linux y macOS: fase 8](linux-y-mac/mac-y-linux-fase8.md) | Interfaz con Uno en Linux y criterios de terminado |

## Legal

| Documento | Qué cuenta |
|---|---|
| [Fondo legal de Rodaje](legal/legal.md) | Licencia GPLv3, obligaciones de las dependencias y comprobaciones antes de distribuir |
| [Pendientes legales](legal/pendientes-legales.md) | Tareas legales abiertas antes de publicar o entregar ejecutables |
| [Crates de Rust en dependencias](legal/crates-ffmpeg.md) | Auditoría de crates incluidos en bibliotecas auxiliares |
| [Receta de FFmpeg LGPL en Unix](legal/ffmpeg-lgpl-unix.md) | Compilación reproducible de FFmpeg LGPL para Linux y macOS |
| [Configuración de compilación de FFmpeg](legal/ffmpeg-configure.txt) | Línea de configure exacta de las bibliotecas LGPL (texto plano) |
| [Developer Certificate of Origin](legal/DCO.txt) | Texto del DCO 1.1 que firman las contribuciones (texto plano) |
| [Contribuciones y fondo legal](legal/contribuciones.md) | Cómo se aceptan aportes, derechos de autor y DCO |

## Decisiones y pendientes

| Documento | Qué cuenta |
|---|---|
| [Registro de decisiones](decisiones.md) | Porqué de cada elección importante, con sustituciones cuando cambia |
| [Hoja de ruta](hoja-de-ruta.md) | Orden de versiones y bloques de trabajo, criterios de terminado y repaso con ratón |
| [Pendientes](pendientes.md) | Lo que queda abierto en Rodaje, por prioridad |
| [Propuestas](propuestas/README.md) | Diseños antes de construir: plan aprobado, acuerdos y propuestas de interfaz |
| [Pruebas a mano](pruebas-a-mano.md) | Lo que se repasa con la app abierta antes de unir o publicar |
| [Modo caos](caos.md) | Pruebas de estrés con una persona errática contra la app real |
| [Prueba de colaboración](prueba-colaboracion.md) | Guion para probar una sala entre dos países, con terceros y casos hostiles |
| [Progreso visible en operaciones largas](progreso-operaciones.md) | Componente común de barras de progreso, fases y cancelación |

## Referencias del repositorio

| Documento | Qué cuenta |
|---|---|
| [CONTRIBUTING.md](../CONTRIBUTING.md) | Requisitos, compilación, pruebas, estilo, commits y DCO |
| [CHANGELOG.md](../CHANGELOG.md) | Cambios de usuario por versión |
| [LICENCIAS.md](../LICENCIAS.md) | Licencias de las dependencias y componentes de terceros |
| [THIRD-PARTY-NOTICES.txt](../THIRD-PARTY-NOTICES.txt) | Avisos y textos de terceros que acompañan a la distribución |
| [LICENSE](../LICENSE) | Texto de la GPLv3 con los términos adicionales de Rodaje |
| [LICENSE-EXCEPTION](../LICENSE-EXCEPTION) | Permiso adicional para los componentes de Microsoft |
| [TRADEMARK.md](../TRADEMARK.md) | Normas sobre el nombre y los logotipos |
| [CODE_OF_CONDUCT.md](../CODE_OF_CONDUCT.md) | Normas de participación en la comunidad |
