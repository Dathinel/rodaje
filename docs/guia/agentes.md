# Conectar un agente a Rodaje

Con un cliente MCP puedes pedirle a un agente que consulte la línea de tiempo, pruebe un corte, cree títulos o exporte un video. En Windows, Rodaje 1.0.7 incluye `--mcp`, `--cli` y `--guion`.

## Editar con la ventana abierta

1. Abre una copia de tu proyecto en Rodaje. En **Preferencias › Agentes**, marca **Permitir que agentes de IA controlen Rodaje**.
2. Pulsa **Añadir carpeta…** para cada carpeta de medios o de salida que el agente deba usar. Autoriza solo lo necesario. Para consultar la línea de tiempo no hace falta añadir carpetas.
3. En el cliente MCP, elige el transporte **stdio**, selecciona `Rodaje.exe` como ejecutable y escribe `--mcp` como único argumento. Puedes usar el ejecutable del portable o el de `%LOCALAPPDATA%\Programs\Rodaje`. Si el cliente pide una ruta absoluta, sustituye la variable por su valor.
4. Conecta el servidor y prueba con «Consulta `estado` y `secuencia`. Dime cuánto dura el proyecto y qué clips hay en la primera pista, sin cambiar nada».

Si tu cliente usa `mcpServers` en JSON, adapta esta ruta a tu instalación.

```json
{
  "mcpServers": {
    "rodaje": {
      "command": "C:/Aplicaciones/Rodaje/Rodaje.exe",
      "args": ["--mcp"]
    }
  }
}
```

Con un cliente que admita `mcp_servers` en TOML, el mismo ejemplo se escribe así.

```toml
[mcp_servers.rodaje]
command = 'C:\Aplicaciones\Rodaje\Rodaje.exe'
args = ["--mcp"]
```

Para probar una edición, pide «Simula un corte a la mitad del primer clip con `clip_cortar` y `simular`. Usa el id del proyecto como `proyectoId`. Dime el resultado antes de aplicarlo». Si decides aplicarlo, revisa el historial y usa **Ctrl+Z** para deshacer. El agente solo puede deshacer sus propios pasos. Dentro de una sala de colaboración, puede consultar el proyecto y simular ediciones. Debe esperar a que salgas de la sala para aplicar cambios.

**Cuida el contenido del proyecto.** El agente puede editar y exportar el proyecto abierto, incluidos los medios que ya contiene fuera de las carpetas autorizadas. Rodaje oculta sus rutas, pero muestra los nombres de archivo. Si usas un agente conectado a la nube, revisa qué información comparte con su proveedor. Conserva activadas las aprobaciones de herramientas de tu cliente. Guardar y exportar escriben archivos que Ctrl+Z no recupera.

Para desconectar la ventana, desmarca la opción en Preferencias. La conexión también se cierra al cambiar las carpetas. Reinicia el servidor MCP del cliente para volver a conectar. El registro de órdenes está en `%LOCALAPPDATA%\Rodaje\agentes\registro.jsonl`.

## Trabajar de fondo

Cambia los argumentos del ejemplo por `["--mcp", "--carpeta", "D:/Cortes/Prueba"]`. Rodaje crea un proyecto vacío en una sesión independiente. Para abrir un proyecto existente usa `["--mcp", "--proyecto", "D:/Cortes/Prueba/corte.rodaje"]`. Puedes repetir `--carpeta` para autorizar otras carpetas.

- En este modo autorizas la carpeta del proyecto y las que indiques en los argumentos. El interruptor y las carpetas de Preferencias solo rigen la ventana interactiva.
- Pide `proyecto_guardar` antes de desconectar si quieres conservar el montaje. Para el primer guardado, indica la ruta completa con la extensión `.rodaje`.
- De fondo, el agente puede enviar `confirmar: true` para quitar un medio o reemplazar un archivo. Trabaja con copias y revisa los argumentos antes de aprobar la herramienta. Con la ventana abierta, Rodaje pregunta directamente a la persona.
- Para una exportación larga usa `exportar` con `esperar: false` y consulta el id devuelto con `trabajo_estado`. `trabajo_cancelar` detiene una exportación en curso.

## Si algo falla

| Mensaje | Qué hacer |
|---|---|
| `sin-puerta` | Abre el editor, activa la opción de Agentes y vuelve a conectar el servidor MCP. |
| `elige-instancia` | Ejecuta `.\Rodaje.exe --cli --instancias \| Out-String` en PowerShell y añade `"--instancia", "1234"` a los argumentos del servidor, usando el pid elegido. |
| `fuera-de-carpeta` | Comprueba las carpetas del modo que usas y que la ruta sea absoluta. Evita enlaces y archivos en la nube pendientes de descargar. |
| `ocupado` | Termina el gesto, la operación de archivo o la exportación en curso. |
| `conexion-perdida` | Vuelve a conectar y consulta el estado antes de repetir la orden. Puede haberse aplicado. |

El [catálogo de la API](../api-agentes.md) incluye los argumentos de cada herramienta. En MCP los puntos se sustituyen por guiones bajos, así que `titulo.insertar` se llama `titulo_insertar`.
