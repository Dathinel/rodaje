# Rodaje {{VERSION}} · {{FECHA}}

**Este programa deriva de un proyecto libre y gratuito.** [Repositorio oficial de Rodaje](https://github.com/Dathinel/rodaje)

Esta actualización para Windows x64 corrige fallos que podían perder o estropear trabajo. Si tienes la 1.0.8, usa el instalador para actualizar. La edición portátil se puede descomprimir en una carpeta nueva.

## Novedades

- **Guardar y recuperar.** Dos ventanas ya no se pisan el guardado y los cambios hechos con un diálogo abierto ya no se pierden al confirmar.
- **Curvas, fotogramas clave y subtítulos.** Invertir, pegar, seguir máscaras y partir o unir subtítulos conservan lo que tenías.
- **Intercambio.** Correcciones en EDL, FCPXML y OTIO: transiciones, carriles conectados, velocidad inversa y archivos con errores.
- **Exportación e imagen.** Los fallos ya no quedan ocultos al cancelar y los videos con transparencia no acumulan memoria de video.
- **Colaboración y bibliotecas.** Las órdenes atrasadas de otra sala ya no cambian tu proyecto y guardar plantillas a la vez no las pisa.

El detalle completo está en el [historial de cambios](https://github.com/Dathinel/rodaje/blob/v{{VERSION}}/CHANGELOG.md).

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
