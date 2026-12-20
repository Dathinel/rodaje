# Rodaje {{VERSION}} · {{FECHA}}

**Este programa deriva de un proyecto libre y gratuito.** [Repositorio oficial de Rodaje](https://github.com/Dathinel/rodaje)

Esta actualización para Windows x64 agiliza la edición de rótulos y curvas. Si tienes la 1.0.7, usa el instalador para actualizar. La edición portátil se puede descomprimir en una carpeta nueva.

## Novedades

- **Rótulos.** Restablece solo el nombre sin perder el color o devuelve la plantilla completa a sus valores originales. Puedes deshacer cada operación. Si falta una fuente, el inspector te avisa. Al cambiar de clip ya no se arrastra el texto del anterior.
- **Biblioteca.** Desplázate por tus plantillas y las instaladas por separado. Arrastra una transición al corte, un efecto al clip o un título al hueco que quieras ocupar. Consulta la [guía de plantillas](https://github.com/Dathinel/rodaje/blob/v{{VERSION}}/docs/guia/plantillas-de-movimiento.md).
- **Visor y animación.** Al escribir en pausa, el visor conserva la composición mientras prepara el texto. Las trayectorias con muchos fotogramas clave se calculan más rápido y la gráfica conserva la curva al mover el cursor.
- **Proyectos grandes.** Se reduce el trabajo para calcular qué partes de los clips superpuestos quedan visibles. El flujo óptico vuelve a reconocer cortes en material 6K y 8K.
- **Accesibilidad y automatización.** Se corrigieron las etiquetas de zonas seguras, el inspector de transiciones, el relieve en alto contraste y la cancelación de solicitudes MCP en cola.

En las pruebas de reproducción con cuatro capas de texto a 1080p60 todavía se observaron uno o dos cuadros perdidos en diez segundos. [Mediciones y condiciones de prueba](https://github.com/Dathinel/rodaje/blob/v{{VERSION}}/docs/propuestas/plantillas-movimiento.md#24-rendimiento-cifras-objetivo) · [Historial de cambios](https://github.com/Dathinel/rodaje/blob/v{{VERSION}}/CHANGELOG.md)

## Descargas

| Archivo | Uso | Tamaño |
|---|---|---:|
{{ARTEFACTOS}}

Para empezar con el [montaje automático local en beta](https://github.com/Dathinel/rodaje/blob/v{{VERSION}}/docs/guia/montaje-automatico.md), abre **Herramientas › Montaje automático**. Puedes revisar los cortes y conservar el original. El paquete completo trae los módulos y los modelos incluidos en la distribución. Qwen supera los 2 GiB y se descarga aparte. Para usarlo, instala el archivo adjunto `modulo-traducir-1.1.0.paquete` desde **Complementos** y pulsa **Bajar modelos**.

Compara la salida de `Get-FileHash` con `SHA256SUMS.txt` para verificar la descarga.{{AVISO_FIRMA}}

## Requisitos y código fuente

Windows 10 versión 2004 (19041) o posterior, o Windows 11 de 64 bits (x64), con GPU DirectX 11. No requiere instalar .NET.

El archivo `Rodaje-{{VERSION}}-fuentes.zip` incluye el [código del editor](https://github.com/Dathinel/rodaje/tree/v{{VERSION}}) y el submódulo Sala de esta versión. También están disponibles las [fuentes de FFmpeg para Windows](https://github.com/Dathinel/rodaje/releases/download/ffmpeg-n9.0.2-17-g2a571b6068-rodaje1/rodaje-ffmpeg-lgpl-fuente.tar).

Rodaje se distribuye bajo la [GNU GPLv3 con términos adicionales](https://github.com/Dathinel/rodaje/blob/v{{VERSION}}/LICENSE). El nombre y los logotipos se rigen por [TRADEMARK.md](https://github.com/Dathinel/rodaje/blob/v{{VERSION}}/TRADEMARK.md). Las licencias de terceros figuran en `THIRD-PARTY-NOTICES.txt`.
