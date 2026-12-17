#Requires -Version 7.2
# Prueba las herramientas MCP por stdio en el ejecutable real y vuelve a abrir el proyecto con --cli.
[CmdletBinding(PositionalBinding = $false)]
param([string]$Exe)

$ErrorActionPreference = 'Stop'
$Raiz = Split-Path -Parent $PSScriptRoot
$Entorno = $env:RODAJE_ENTORNO ?? (Join-Path $Raiz '.entorno')
$Ffmpeg = Join-Path $Entorno 'ffmpeg\bin\ffmpeg.exe'
$Ffprobe = Join-Path $Entorno 'ffmpeg\bin\ffprobe.exe'
if (!$Exe) { $Exe = Join-Path $Raiz 'dist\Rodaje\app\Rodaje.exe' }
$Exe = (Resolve-Path -LiteralPath $Exe).Path
$Base = Join-Path $Raiz ('TestResults\mcp\' + [guid]::NewGuid().ToString('N'))
foreach ($nombre in 'datos', 'proxies', 'render', 'temp', 'corte') {
    New-Item -ItemType Directory -Path (Join-Path $Base $nombre) -Force | Out-Null
}
$Carpeta = Join-Path $Base 'corte'
$Proyecto = Join-Path $Carpeta 'montaje.rodaje'
$Medio = Join-Path $Carpeta 'vídeo breve.mp4'
$Pelicula = Join-Path $Carpeta 'montaje.mov'
$Utf8 = [Text.UTF8Encoding]::new($false)

function Iniciar-RodajePrueba([string[]]$Argumentos) {
    $inicio = [Diagnostics.ProcessStartInfo]::new($Exe)
    foreach ($a in $Argumentos) { $inicio.ArgumentList.Add($a) }
    $inicio.WorkingDirectory = $Base
    $inicio.UseShellExecute = $false
    $inicio.CreateNoWindow = $true
    $inicio.RedirectStandardInput = $inicio.RedirectStandardOutput = $inicio.RedirectStandardError = $true
    $inicio.StandardInputEncoding = $inicio.StandardOutputEncoding = $inicio.StandardErrorEncoding = $Utf8
    foreach ($nombre in 'datos', 'proxies', 'render') {
        $inicio.Environment["RODAJE_$($nombre.ToUpperInvariant())"] = Join-Path $Base $nombre
    }
    $inicio.Environment['TEMP'] = $inicio.Environment['TMP'] = Join-Path $Base 'temp'
    $proceso = [Diagnostics.Process]::Start($inicio)
    $script:avisos = $proceso.StandardError.ReadToEndAsync()
    return $proceso
}

function Finalizar-RodajePrueba {
    try {
        $proceso.StandardInput.Close()
        if (!$proceso.WaitForExit(30000)) { throw 'Rodaje no cerró al terminar stdin.' }
        if ($proceso.ExitCode) { throw "Rodaje salió con $($proceso.ExitCode). $($avisos.Result)" }
        if ($avisos.Result) { $avisos.Result | Add-Content -LiteralPath (Join-Path $Base 'avisos.txt') }
    } finally {
        if (!$proceso.HasExited) { $proceso.Kill($true) }
        $proceso.Dispose()
    }
}

function Pedir-Mcp([string]$Metodo, [hashtable]$Parametros = @{}) {
    $script:Numero++
    $peticion = @{jsonrpc='2.0'; id=$Numero; method=$Metodo; params=$Parametros}
    $json = $peticion | ConvertTo-Json -Depth 12 -Compress
    if ($Metodo -eq 'initialize') {
        # El saludo debe contestarse aunque el salto de línea llene el búfer de 1024 bytes.
        $relleno = 1024 - $Utf8.GetByteCount($json + $proceso.StandardInput.NewLine)
        $json += ' ' * $relleno
    }
    $proceso.StandardInput.WriteLine($json)
    $linea = $proceso.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(90)).GetAwaiter().GetResult()
    if (!$linea) { throw "Rodaje cerró stdout en $Metodo." }
    $respuesta = $linea | ConvertFrom-Json -Depth 100
    if ($respuesta.jsonrpc -ne '2.0' -or $respuesta.id -ne $Numero -or $respuesta.error) { throw "Respuesta inválida en $Metodo. $linea" }
    return $respuesta.result
}

function Probar-Herramienta([string]$Nombre, [hashtable]$Argumentos = @{}, [string]$EsperaError = '') {
    $resultado = Pedir-Mcp 'tools/call' @{name=$Nombre; arguments=$Argumentos}
    $datos = $resultado.structuredContent
    if (!$datos -or [bool]$resultado.isError -ne [bool]$EsperaError -or ($EsperaError -and $datos.codigo -ne $EsperaError)) {
        throw "Falló $Nombre. Esperaba '$EsperaError'. $($resultado.content[0].text)"
    }
    if (!$EsperaError) { $Probadas.Add($Nombre) | Out-Null }
    return $datos
}

Write-Host "Resultados en $Base"
& $Ffmpeg -nostdin -v error -f lavfi -i 'testsrc2=size=320x180:rate=30:duration=6' -c:v mpeg4 -q:v 3 $Medio
if ($LASTEXITCODE) { throw 'No se pudo generar el medio de prueba.' }
$Numero = 0
$Probadas = [Collections.Generic.HashSet[string]]::new()
$proceso = Iniciar-RodajePrueba @('--mcp','--carpeta',$Carpeta)
try {
    $saludo = Pedir-Mcp 'initialize' @{protocolVersion='2025-11-25'; capabilities=@{}; clientInfo=@{name='prueba'; version='1'}}
    if ($saludo.serverInfo.name -ne 'rodaje') { throw 'El servidor no se identificó como Rodaje.' }
    $proceso.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
    $catalogo = (Pedir-Mcp 'tools/list').tools
    $ordenes = (Probar-Herramienta 'ordenes').ordenes
    if (Compare-Object @($ordenes.nombre -replace '\.', '_') @($catalogo.name)) { throw 'El catálogo no coincide con tools/list.' }
    $null = Probar-Herramienta 'efectos'
    $null = Probar-Herramienta 'proyecto_nuevo' @{nombre='Montaje de prueba'}
    $id = (Probar-Herramienta 'estado').proyecto.id
    if (!$id) { throw 'Falta el id del proyecto.' }
    $null = Probar-Herramienta 'proyecto_guardar' @{ruta=(Join-Path $Base 'fuera.rodaje')} 'fuera-de-carpeta'
    $null = Probar-Herramienta 'titulo_insertar' @{texto='Otro'; t=0; duracion=1; proyectoId='otro'} 'proyecto-cambiado'
    $m = (Probar-Herramienta 'medios_importar' @{rutas=@($Medio)}).medios[0].id
    $null = Probar-Herramienta 'medios_quitar' @{medio=$m} 'requiere-confirmacion'
    $null = Probar-Herramienta 'medios_quitar' @{medio=$m; confirmar=$true}
    foreach ($paso in 'deshacer','deshacer','rehacer','rehacer') { $null = Probar-Herramienta $paso }
    $m = (Probar-Herramienta 'medios_importar' @{rutas=@($Medio)}).medios[0].id
    $a = (Probar-Herramienta 'clip_anadir' @{medio=$m; entrada=1; salida=5; proyectoId=$id}).creados[0]
    $prueba = Probar-Herramienta 'clip_cortar' @{clip=$a; t=2; simular=$true}
    if (!$prueba.simulado -or $prueba.despues.clips -ne 2) { throw 'No se simuló el corte.' }
    $b = (Probar-Herramienta 'clip_cortar' @{clip=$a; t=2}).creados[0]
    $null = Probar-Herramienta 'clip_recortar' @{clip=$b; fin=3.5}
    $null = Probar-Herramienta 'clip_mover' @{clip=$b; t=5}
    $null = Probar-Herramienta 'clip_borrar' @{clips=@($b); ripple=$false}
    foreach ($paso in 'deshacer','rehacer','deshacer','deshacer','deshacer') { $null = Probar-Herramienta $paso }
    $null = Probar-Herramienta 'transicion_poner' @{clip=$a; duracion=0.5}
    $e = (Probar-Herramienta 'efecto_anadir' @{clip=$a; efecto='rodaje.color'}).creados[0]
    $null = Probar-Herramienta 'efecto_parametro' @{clip=$a; efecto=$e; parametro='exposure'; valor=0.5}
    $null = Probar-Herramienta 'titulo_insertar' @{texto='Rodaje · edición'; t=0.5; duracion=2}
    $null = Probar-Herramienta 'proyecto_guardar' @{ruta=$Proyecto}
    $null = Probar-Herramienta 'proyecto_abrir' @{ruta=$Proyecto}
    $secuencia = Probar-Herramienta 'secuencia'
    if (@($secuencia.pistas.clips | Where-Object id).Count -ne 3) { throw 'No se conservaron los tres clips.' }
    $trabajo = (Probar-Herramienta 'exportar' @{ruta=(Join-Path $Carpeta 'cancelar.mov'); codec='prores'; ancho=640; alto=360; esperar=$false}).trabajo
    $cancelado = Probar-Herramienta 'trabajo_cancelar' @{id=$trabajo}
    if ($cancelado.estado -notin 'cancelado','terminado') { throw 'La exportación no se detuvo.' }
    $null = Probar-Herramienta 'trabajos'
    $null = Probar-Herramienta 'trabajo_estado' @{id=$trabajo}
    $informe = Probar-Herramienta 'exportar' @{ruta=$Pelicula; codec='prores'; ancho=320; alto=180; entrada=0; salida=2}
    $video = & $Ffprobe -v error -count_frames -select_streams v:0 -show_entries stream=codec_name,nb_read_frames,width,height -of json $Pelicula | ConvertFrom-Json
    $pista = $video.streams[0]
    if ($LASTEXITCODE -or $pista.codec_name -ne 'prores' -or $pista.width -ne 320 -or $pista.height -ne 180 -or
        $informe.cuadros -ne 60 -or $pista.nb_read_frames -ne $informe.cuadros) { throw 'ffprobe no coincide con los 60 cuadros esperados del informe de exportación.' }
    if (Compare-Object @($catalogo.name) @($Probadas)) { throw 'Quedaron herramientas sin probar.' }
} finally { Finalizar-RodajePrueba }

$proceso = Iniciar-RodajePrueba @('--cli','--proyecto',$Proyecto,'estado')
try {
    $respuesta = $proceso.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(60)).GetAwaiter().GetResult() | ConvertFrom-Json
    if (!$respuesta.ok -or $respuesta.resultado.proyecto.id -ne $id -or $respuesta.resultado.secuencia.duracion -ne 4) {
        throw 'La CLI no reabrió el mismo proyecto de cuatro segundos.'
    }
} finally { Finalizar-RodajePrueba }

Write-Host "Correcto. $($Probadas.Count) herramientas MCP, $($informe.cuadros) cuadros ProRes verificados y reapertura por CLI."
