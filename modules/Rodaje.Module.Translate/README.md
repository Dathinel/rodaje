# modulo-traducir

Módulo de IA de Rodaje: traduce los textos de una pista de subtítulos a otro idioma. La app crea
una pista nueva con los mismos tiempos; el módulo solo devuelve los textos con los mismos ids. Proceso aparte que
habla el protocolo v1 (`externo/sala/src/Rodaje.Modules.Protocol`).

- **Motor:** llama.cpp vía LLamaSharp 0.27.0 (MIT). La biblioteca nativa se elige al cargar el primer modelo: Vulkan
  si el controlador trae `vulkan-1.dll`, si no la de CPU (AVX512, AVX2, AVX o sin AVX).
- **Modelo:** Qwen3-4B-Instruct-2507 Q4_K_M (Apache-2.0), unos 2,5 GB. `build\preparar-modelos.ps1 -Traductor`
  lo baja a `.entorno\modelos` con SHA-256 fijado (ver la nota de `LICENCIAS.md`).
- **Reparto de capas**. Con `device: auto` se intenta cargar el número de capas que indica el perfil del editor,
  o todas si no se especifica. Si falla, se prueba con 18 cuando se pidieron más, y por último en la CPU.
- **Sin AOT:** LLamaSharp no declara soporte; el módulo se publica autocontenido con JIT
  (`dotnet publish -c Release --self-contained`), como prevé D-031.

## Función `ordenar-fragmentos`

Desde la versión 1.1.0, el montaje puede pedir una segunda opinión al mismo Qwen local para ordenar recortes de una transcripción. Comparte los pesos y el presupuesto de CPU y GPU del traductor. El editor comprueba que el módulo ofrece esta función y puede continuar con su orden original si falta, falla o devuelve una respuesta inválida.

El mensaje contiene `style` (Humor, TikTok, Mejores momentos o Gameplay) y `excerpts` (de 1 a 16 textos de hasta 160 caracteres, con al menos uno no vacío). Son opcionales `device`, `threads` y `gpuLayers`. No se envían archivos, rutas de modelos ni búferes de audio.

```json
{"style":"Gameplay","excerpts":["Ajusto el micrófono.","¡Ganamos en el último segundo!"]}
```

Una respuesta como `{"indices":[1,0]}` propone el segundo fragmento antes del primero. Los índices empiezan en cero. El módulo separa las citas del diálogo de instrucciones, neutraliza marcas de rol y valida la salida. El editor vuelve a exigir una permutación completa de enteros sin duplicados. Un resultado vacío descarta la recomendación. Los textos pueden influir en el criterio del modelo. La decisión editorial se revisa en la vista previa.

## Función `traducir`

Parámetros:

| Campo | Qué es |
|---|---|
| `target` | Idioma de destino (obligatorio): `es`, `en`, `pt-BR`, `pt-PT`, `fr`, `it`, `de`, `nl`, `ca`, `gl`, `eu`, `pl`, `ru`, `uk`, `tr`, `ar`, `hi`, `ja`, `ko`, `zh-Hans` (`pt` vale como `pt-BR`, `zh` como `zh-Hans`) |
| `source` | Idioma de origen o `auto` (por defecto) |
| `segments` | `[ { "id", "text" } ]`, hasta 5000, ids únicos de hasta 64 caracteres, textos de hasta 500 |
| `maxLineChars` | Caracteres por línea del resultado, 42 por defecto |
| `device` | `auto`, `gpu` o `cpu` |
| `model`, `threads`, `gpuLayers`, `batch` | Ruta del `.gguf`, hilos de CPU, capas en la GPU (−1 = todas), subtítulos por lote (8) |

Búferes opcionales, de bytes: si los subtítulos no caben en un mensaje (1 MiB), van como `{"segments":[…]}` en el
primero (sin `segments` en los parámetros); un segundo búfer (o el único, si los subtítulos van en los parámetros)
recibe el resultado, y `value` es entonces `{ "bytes": n }`.

Resultado:

```json
{ "source": "es", "target": "en", "device": "vulkan+cpu", "gpuLayers": 24, "untranslated": [],
  "segments": [ { "id": "clip-12", "text": "Good morning,\neveryone." } ] }
```

Mismos ids y en el mismo orden; cada texto viene partido en líneas de hasta `maxLineChars` con `\n`, en el mínimo de
líneas y con el corte más parejo. Un subtítulo vacío sale vacío. Si el modelo no devuelve nada para uno, queda el
texto original y su id va en `untranslated`.

`gpuLayers` indica la configuración que se pudo cargar después de los reintentos. El valor 0 indica CPU y
99 corresponde al modelo completo en la GPU. Las respuestas de módulos anteriores pueden omitir este campo.

### Cómo traduce

Cada lote lleva hasta 8 subtítulos seguidos por defecto (hasta 1.000 caracteres) y los dos anteriores de origen
como contexto. En el mensaje ChatML de Qwen se numeran con `[1] …` y la respuesta se lee por número. Lo que el
modelo junta, salta o repite se pide otra vez por separado.

Con Vulkan, incluso con parte de las capas en la CPU, el módulo avanza hasta cuatro lotes simultáneamente.
Cada uno tiene su propio historial, límite de respuesta y decodificador de caracteres. Se comparte únicamente
el prefijo idéntico de los mensajes. Antes de empezar se cuentan los tokens de entrada y se reserva el máximo
de cada respuesta. Cuando el grupo excede los 3.072 tokens de contexto o falta memoria para la decodificación
conjunta, el módulo lo divide en grupos menores. Las solicitudes individuales y el modo CPU siguen usando
`StatelessExecutor`.

La temperatura sigue en cero. Las diferencias numéricas al cambiar de dispositivo o agrupar secuencias pueden
producir variantes de redacción. Conviene revisar las traducciones, sobre todo nombres, términos y tiempos verbales.

### Verificar el módulo

Con el modelo instalado, desde la raíz del repositorio y con la GPU libre, se puede ejecutar la prueba de
rendimiento por separado en PowerShell.

```powershell
dotnet test tests/Rodaje.Module.Translate.Tests --settings build/mediciones.runsettings --filter 'FullyQualifiedName~A_hundred_subtitles' --logger trx
```

El cronómetro arranca después de cargar los pesos. El registro incluye los 100 pares de texto para comparar
el significado, además del criterio de 90 segundos, los identificadores y el límite de 42 caracteres por línea.
La clase `ModelTests` también comprueba que no se mezclen idiomas ni respuestas de distinta duración y que se
divida un grupo cuya reserva de respuesta sobrepasa el contexto.
