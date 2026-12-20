# Repaso del 19-20 dic (autoprueba, contraste alto y ratón)

**Build:** `repaso-raton\dist\Rodaje\app\Rodaje.exe`, 1.0.7 con los arreglos de la rama `claude/repaso-raton-19-dic` ([PR 761](https://github.com/Dathinel/rodaje/pull/761)). **Equipo:** Windows 11, RTX 3050 Laptop. **Material:** barras de color de 12 s y un Mandelbrot de 8 s (ffmpeg). Datos, render en caché y proxies aislados (`RODAJE_DATOS`, `RODAJE_RENDER`, `RODAJE_PROXIES`).

## Cómo se probó

- **Autoprueba de ventana** normal (105 capturas) y con `RODAJE_CONTRASTE_ALTO=1` (100 capturas), antes y después de los arreglos: las dos en verde. Escenarios por API (corte, efecto, título, transición) en verde sobre la 1.0.7.
- **Con el ratón** (control de pantalla, casi todo en segundo plano): los 9 menús leídos en orden con sus submenús, Preferencias, el desplegable de temas, el menú contextual de un clip y los diálogos que se abren desde el menú. Los desplegables de WinUI y el clic derecho necesitaron control de pantalla completo.
- **Límites:** Deshacer no se puede pulsar desde el menú en segundo plano, y un comando del menú pulsado por accesibilidad se ejecuta aunque haya un diálogo modal abierto (con ratón o teclado no pasa: el diálogo tapa la ventana). No puedo oír.

## Resultado por apartado

| Apartado | Resultado | Notas |
|---|---|---|
| Orden y nombres de los menús | ✔ | 9 menús y submenús; «…» solo donde se abre un diálogo; Editar con los mismos nombres que los atajos y el historial |
| Ver › Paneles › Transición sin transición | ✔ | Aviso «Elige una transición…» y se queda en Propiedades |
| Preferencias › Personalización con «Alto contraste» | ✔ | La casilla del relieve se desactiva y lo explica (desde el desplegable de Personalización) |
| Preferencias › Temas con «Alto contraste» | ✘ → arreglado | Elegido desde Temas, la casilla del relieve seguía activa (F2) |
| Preferencias: recordar la sección | ✔ | Al reabrir vuelve a Temas |
| Contraste alto del sistema (simulado) | ✔ | Autoprueba completa en verde; la casilla del relieve sale desactivada |
| Zonas seguras clásicas | ✔ | «Acción 93 %» y «Títulos 90 %» ya no se pisan (captura `zonas-clasicos`) |
| Transcripción | ✔ | «1 seleccionada · 0 resultados» |
| Menú contextual de clip | ✔ | Tras F3, igual que la barra de menús |
| Exportar | ✔ (sin exportar) | Diálogo, preajustes y aviso «Salida en 16:9» con secuencia 16:9 |
| Ir a tiempo, Formato del proyecto, Atajos, Complementos, Acerca de | ✔ | Abren, se leen bien y se cierran; Ir a tiempo lleva el cursor a 0:05 |
| Atajos › Avanzado › «preferencias» | ✔ | Las 8 acciones de Preferencias, en el grupo Archivo |
| Editar › Borrar a la izquierda del cursor | ✔ | La secuencia pasa de 0:20 a 0:15 y el historial lo llama igual |

## Fallos encontrados (todos arreglados en la rama)

**F1 · Render en caché: un trozo fallido dejaba un informe de fallo «recuperado»** · *molesta*
`RenderCacheService.Finish` contaba el trozo como fallido sin leer `Task.Exception`, y el finalizador lo convertía en `UnobservedTaskException` con la app sana. Arreglado: la excepción se observa.

**F2 · Preferencias › Temas: la casilla del relieve no se actualizaba** · *menor*
Al cambiar el tema desde la sección Temas (`OnEditThemeChanged`) no se llamaba a `UpdateDepthAvailability`. Arreglado.

**F3 · «Color automático…» y «Balance de blancos automático…» en la barra** · *menor*
Las dos se aplican al momento, sin diálogo; el menú contextual ya las mostraba sin «…». Arreglado en `TitleBar.xaml`.

Antes, en las capturas de la autoprueba: etiquetas de zonas encimadas, inspector en blanco con Transición, plural de Transcripción, relieve activo con contraste alto, nombres y puntos suspensivos de los menús y grupos del buscador de atajos (ver el CHANGELOG).

## Del equipo, no de Rodaje

**Las carpetas de `%LOCALAPPDATA%` movidas a `D:\Aplicaciones\datos-C` rechazan `CreateNew`.** Los enlaces (junction) del 5-nov (Rodaje, Dathinel, CrashDumps, Discord, Steam, NuGet…) devuelven «el archivo ya existe» (0x80070050) a cualquier archivo nuevo creado con `FileMode.CreateNew`, sea cual sea el nombre; `FileMode.Create` sí funciona, y un enlace nuevo al mismo destino también. El 17-dic aún funcionaba (hay un informe de fallo escrito ese día), así que empezó entre el 17 y el 19. Mientras dure, el render en caché del Rodaje instalado no puede guardar fragmentos (el último es del 10-dic), y lo mismo les pasaría al cerrojo del autoguardado, al registro de instancias y a los proxies del Rodaje instalado. El 20-dic rehíce solo el de Rodaje (`rmdir` del enlace y `mklink /J` al mismo destino, con Rodaje cerrado; 10 527 archivos antes y después) y `CreateNew` volvió a funcionar. Los de las otras apps siguen igual: se arreglan del mismo modo, con cada app cerrada.

## No probado

- Exportar de verdad y oír el resultado (cubierto por los escenarios, no a mano).
- Arrastres, recortes con el ratón y Ctrl/Mayús+clic (el control de pantalla no los transmite).
- Colaboración entre dos equipos.
