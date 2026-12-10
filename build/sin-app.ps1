# CLI Native AOT local: un lote interactivo comparte los ids devueltos sin inventar alias de guion.
[CmdletBinding(PositionalBinding = $false)]
param([switch]$SinPublicar)

$ErrorActionPreference = 'Stop'
$Raiz = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $PSScriptRoot 'comun.psm1') -DisableNameChecking -Force
$E = Inicializar-Rodaje $Raiz
$Base = [IO.Path]::GetFullPath((Join-Path $Raiz 'TestResults\sin-app'))
$Exe = Join-Path $Raiz 'dist\Rodaje\app\Rodaje.exe'
$Utf8 = New-Object Text.UTF8Encoding($false)
$Codigo = 1
$Procesos = New-Object System.Collections.Generic.List[Diagnostics.Process]

function Dentro([string]$ruta) {
    $completa = [IO.Path]::GetFullPath($ruta).TrimEnd('\')
    if (-not $completa.StartsWith($Base + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "Fuera de la prueba: $completa" }
    for ($p = $completa; $p; $p = Split-Path -Parent $p) {
        if ((Test-Path -LiteralPath $p) -and ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "No se usan enlaces: $p" }
    }
    return $completa
}

function Citar([string]$texto) {
    return '"' + [regex]::Replace([regex]::Replace($texto, '(\\*)"', '$1$1\"'), '(\\+)$', '$1$1') + '"'
}

function Sin-Puerta($p) {
    if (@([IO.Directory]::GetFiles('\\.\pipe\', "Rodaje.Agentes.$($p.Id)-*")).Count -gt 0) { throw "El proceso $($p.Id) abrio una tuberia." }
    if (Test-Path -LiteralPath (Join-Path $Base "datos\agentes\puerta-$($p.Id).json")) { throw 'El proceso anuncio una puerta.' }
}

function Iniciar([string[]]$Argumentos, [string]$Nombre) {
    $inicio = New-Object Diagnostics.ProcessStartInfo
    $inicio.FileName = $Exe
    $inicio.Arguments = (@('--cli') + $Argumentos | ForEach-Object { Citar $_ }) -join ' '
    $inicio.WorkingDirectory = $Base
    $inicio.UseShellExecute = $false
    $inicio.CreateNoWindow = $true
    $inicio.RedirectStandardInput = $true
    $inicio.RedirectStandardOutput = $true
    $inicio.RedirectStandardError = $true
    $inicio.StandardOutputEncoding = $Utf8
    $inicio.StandardErrorEncoding = $Utf8
    $inicio.EnvironmentVariables['RODAJE_DATOS'] = Join-Path $Base 'datos'
    $inicio.EnvironmentVariables['RODAJE_PROXIES'] = Join-Path $Base 'proxies'
    $inicio.EnvironmentVariables['RODAJE_RENDER'] = Join-Path $Base 'render'
    $inicio.EnvironmentVariables['TEMP'] = Join-Path $Base 'temp'
    $inicio.EnvironmentVariables['TMP'] = Join-Path $Base 'temp'
    $p = [Diagnostics.Process]::Start($inicio)
    $Procesos.Add($p)
    return [pscustomobject]@{ Proceso = $p; Error = $p.StandardError.ReadToEndAsync(); Reloj = [Diagnostics.Stopwatch]::StartNew(); Nombre = $Nombre; Lineas = New-Object System.Collections.Generic.List[string] }
}

function Esperar($corrida, $tarea) {
    while (-not $tarea.IsCompleted) {
        Sin-Puerta $corrida.Proceso
        if ($corrida.Reloj.Elapsed.TotalMinutes -ge 5) { throw "La corrida $($corrida.Nombre) agoto 5 minutos." }
        Start-Sleep -Milliseconds 50
    }
    return $tarea.GetAwaiter().GetResult()
}

function Leer($corrida) {
    $linea = Esperar $corrida ($corrida.Proceso.StandardOutput.ReadLineAsync())
    if ([string]::IsNullOrWhiteSpace($linea)) { throw "Falta una linea JSON en $($corrida.Nombre)." }
    $corrida.Lineas.Add($linea)
    [IO.File]::WriteAllLines((Join-Path $Base ($corrida.Nombre + '.jsonl')), $corrida.Lineas, $Utf8)
    $json = ConvertFrom-Json -InputObject $linea
    if ($null -eq $json.ok) { throw "Linea sin envoltura JSON: $linea" }
    return $json
}

function Terminar($corrida, [int]$Esperado) {
    $corrida.Proceso.StandardInput.Close()
    $resto = Esperar $corrida ($corrida.Proceso.StandardOutput.ReadToEndAsync())
    if ($resto.Length -ne 0) { throw "Salida adicional inesperada: $resto" }
    while (-not $corrida.Proceso.WaitForExit(50)) {
        Sin-Puerta $corrida.Proceso
        if ($corrida.Reloj.Elapsed.TotalMinutes -ge 5) { throw 'La app no termino en 5 minutos.' }
    }
    Sin-Puerta $corrida.Proceso
    $errores = Esperar $corrida $corrida.Error
    [IO.File]::WriteAllText((Join-Path $Base ($corrida.Nombre + '.stderr.txt')), $errores, $Utf8)
    if ($corrida.Proceso.ExitCode -ne $Esperado) { throw "Salida $($corrida.Proceso.ExitCode), se esperaba $Esperado. $errores" }
}

function Orden($corrida, [string]$Nombre, [hashtable]$Datos = @{}) {
    $linea = ConvertTo-Json -InputObject @{ orden = $Nombre; args = $Datos } -Depth 20 -Compress
    $bytes = $Utf8.GetBytes($linea + "`n")
    $corrida.Proceso.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
    $corrida.Proceso.StandardInput.BaseStream.Flush()
    $respuesta = Leer $corrida
    if ($respuesta.ok -ne $true) { throw "${Nombre}: $($respuesta.error.codigo) $($respuesta.error.mensaje)" }
    Write-Host "${Nombre}: OK"
    return $respuesta.resultado
}

try {
    if (@(Get-Process Rodaje -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Raiz + '\', [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0) { throw 'Ya hay un Rodaje del worktree abierto.' }
    if (-not $SinPublicar) {
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'app.ps1') -SoloPublicar
        if ($LASTEXITCODE -ne 0) { throw 'Fallo la publicacion.' }
    }
    if (-not (Test-Path -LiteralPath $Exe)) { throw "Falta $Exe" }
    foreach ($nombre in @('datos', 'trabajo', 'proxies', 'render', 'temp', 'fuera')) {
        $carpeta = Dentro (Join-Path $Base $nombre)
        if (Test-Path -LiteralPath $carpeta) {
            if (Get-ChildItem -LiteralPath $carpeta -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint } | Select-Object -First 1) { throw "Hay enlaces en $carpeta" }
            Remove-Item -LiteralPath $carpeta -Recurse -Force
        }
        New-Item -ItemType Directory -Path $carpeta -Force | Out-Null
    }
    $trabajo = Join-Path $Base 'trabajo'
    $ajustes = Join-Path $Base 'datos\ajustes.json'
    # La preferencia activa NO debe crear una puerta ni autorizar la carpeta extra.
    [IO.File]::WriteAllText($ajustes, (ConvertTo-Json -InputObject @{ agentGate = $true; agentFolders = @((Join-Path $Base 'fuera')) }), $Utf8)
    $antes = (Get-FileHash -LiteralPath $ajustes).Hash
    $fecha = (Get-Item -LiteralPath $ajustes).LastWriteTimeUtc
    $clip = Join-Path $trabajo 'clip-prueba.mp4'
    $inicioClip = New-Object Diagnostics.ProcessStartInfo
    $inicioClip.FileName = Join-Path $E.FfmpegBin 'ffmpeg.exe'
    $inicioClip.Arguments = '-hide_banner -loglevel error -f lavfi -i testsrc2=size=320x180:rate=24 -t 3 -an -c:v mpeg4 -q:v 4 ' + (Citar $clip)
    $inicioClip.UseShellExecute = $false
    $inicioClip.CreateNoWindow = $true
    $generador = [Diagnostics.Process]::Start($inicioClip)
    $Procesos.Add($generador)
    if (-not $generador.WaitForExit(30000) -or $generador.ExitCode -ne 0) { throw 'No se pudo fabricar el clip de prueba.' }
    $proyecto = Join-Path $trabajo 'p.rodaje'
    $mp4 = Join-Path $trabajo 'corte.mp4'
    $lote = Iniciar @('--carpeta', $trabajo, '--lote') 'lote'
    $null = Orden $lote 'proyecto.nuevo' @{ nombre = 'CLI local' }
    $medio = Orden $lote 'medios.importar' @{ rutas = @($clip) }
    $anadido = Orden $lote 'clip.anadir' @{ medio = $medio.medios[0].id; entrada = 0; salida = 2 }
    $null = Orden $lote 'clip.cortar' @{ clip = $anadido.creados[0]; t = 1 }
    $null = Orden $lote 'proyecto.guardar' @{ ruta = $proyecto }
    $null = Orden $lote 'exportar' @{ ruta = $mp4; codec = 'h264'; ancho = 320; alto = 180 }
    Terminar $lote 0
    if ($lote.Lineas.Count -ne 6 -or -not (Test-Path -LiteralPath $mp4)) { throw 'Faltan respuestas o el MP4.' }
    $duracionTexto = & (Join-Path $E.FfmpegBin 'ffprobe.exe') -v error -show_entries format=duration -of default=noprint_wrappers=1:nokey=1 $mp4
    if ($LASTEXITCODE -ne 0) { throw 'ffprobe fallo.' }
    $duracion = [double]::Parse($duracionTexto, [Globalization.CultureInfo]::InvariantCulture)
    if ([Math]::Abs($duracion - 2) -gt 0.1) { throw "Duracion inesperada: $duracionTexto" }
    Write-Host "Lote: 6 ordenes, 6 lineas JSON, salida 0; MP4 $duracionTexto s (ffprobe)"

    $mp4Trabajo = Join-Path $trabajo 'trabajo.mp4'
    $asincrono = Iniciar @('--proyecto', $proyecto, '--lote') 'trabajo'
    $respuestaTrabajo = Orden $asincrono 'exportar' @{ ruta = $mp4Trabajo; codec = 'h264'; ancho = 320; alto = 180; esperar = $false }
    if ($respuestaTrabajo.trabajo -notmatch '^t[1-9][0-9]*$') { throw 'Exportar sin espera no devolvio trabajo.' }
    # Cerrar stdin justo tras la respuesta: salir antes de terminar dejaria el MP4 incompleto.
    Terminar $asincrono 0
    if ($asincrono.Lineas.Count -ne 1) { throw 'El trabajo produjo lineas adicionales.' }
    $duracionTrabajo = & (Join-Path $E.FfmpegBin 'ffprobe.exe') -v error -show_entries format=duration -of default=noprint_wrappers=1:nokey=1 $mp4Trabajo
    if ($LASTEXITCODE -ne 0) { throw 'El proceso salio antes de cerrar el MP4 del trabajo.' }
    if ([Math]::Abs([double]::Parse($duracionTrabajo, [Globalization.CultureInfo]::InvariantCulture) - 2) -gt 0.1) { throw "Duracion del trabajo inesperada: $duracionTrabajo" }
    Write-Host "Trabajo: id $($respuestaTrabajo.trabajo), una linea JSON, salida 0; MP4 completo $duracionTrabajo s (ffprobe)"

    $abrir = Iniciar @('--proyecto', $proyecto, 'secuencia') 'secuencia'
    $secuencia = Leer $abrir
    Terminar $abrir 0
    $clips = @($secuencia.resultado.pistas | ForEach-Object { $_.clips } | Where-Object { $null -ne $_ })
    if ($clips.Count -ne 2) { throw "Se esperaban 2 clips, llegaron $($clips.Count)." }
    Write-Host '--proyecto: secuencia con 2 clips, una linea JSON, salida 0'

    $rutaFuera = Join-Path $Base 'fuera\no.rodaje'
    $rechazo = Iniciar @('--carpeta', $trabajo, 'proyecto.guardar', '--args', (ConvertTo-Json -InputObject @{ ruta = $rutaFuera } -Compress)) 'fuera'
    $errorRuta = Leer $rechazo
    Terminar $rechazo 1
    # El contrato docs/api-agentes.md llama a este error fuera-de-carpeta.
    if ($errorRuta.error.codigo -ne 'fuera-de-carpeta' -or (Test-Path -LiteralPath $rutaFuera)) { throw 'La ruta ajena no se rechazo.' }
    Write-Host 'Ruta fuera: fuera-de-carpeta, salida 1; preferencias no autorizan rutas'

    if ((Get-FileHash -LiteralPath $ajustes).Hash -ne $antes -or (Get-Item -LiteralPath $ajustes).LastWriteTimeUtc -ne $fecha) { throw 'Se modificaron los ajustes.' }
    $registro = @(Get-Content -LiteralPath (Join-Path $Base 'datos\agentes\registro.jsonl') | ForEach-Object { ConvertFrom-Json -InputObject $_ } | Where-Object { $_.orden -notin @('cli.iniciar', 'trabajo.fin') })
    # Seis ordenes del lote + apertura y exportacion sin espera + apertura, secuencia y rechazo.
    $esperadas = @('proyecto.nuevo', 'medios.importar', 'clip.anadir', 'clip.cortar', 'proyecto.guardar', 'exportar', 'proyecto.abrir', 'exportar', 'proyecto.abrir', 'secuencia', 'proyecto.guardar')
    if (($registro.orden -join '|') -cne ($esperadas -join '|')) { throw 'El registro no contiene una linea por orden.' }
    if (@(Get-ChildItem -LiteralPath (Join-Path $Base 'datos') -Recurse -File | Where-Object { $_.Name -in @('atajos.json', 'cola-exportaciones.json') -or $_.FullName -match '\\Autoguardado\\' }).Count -gt 0) { throw 'Se escribieron datos de sesion.' }
    $finales = @(Get-Content -LiteralPath (Join-Path $Base 'datos\agentes\registro.jsonl') | ForEach-Object { ConvertFrom-Json -InputObject $_ } | Where-Object { $_.orden -eq 'trabajo.fin' })
    if ($finales.Count -ne 1) { throw 'Falta el final del trabajo en la auditoria.' }
    $fin = ConvertFrom-Json -InputObject $finales[0].resultado
    if ($fin.trabajo -ne $respuestaTrabajo.trabajo -or $fin.estado -ne 'terminado' -or $fin.ruta -ne $mp4Trabajo) { throw 'El trabajo no termino y se audito antes de salir.' }
    Write-Host 'Ajustes intactos; sin tuberias; registro: 11 ordenes y trabajo.fin'
    Write-Host 'Stdout: solo JSON, una linea por orden'
    $Codigo = 0
} catch {
    Write-Host "FALLO: $_"
} finally {
    foreach ($p in $Procesos) {
        try {
            if (-not $p.HasExited) {
                $inicio = New-Object Diagnostics.ProcessStartInfo
                $inicio.FileName = Join-Path $env:SystemRoot 'System32\taskkill.exe'
                $inicio.Arguments = "/PID $($p.Id) /T /F"
                $inicio.UseShellExecute = $false
                $inicio.CreateNoWindow = $true
                $inicio.RedirectStandardOutput = $true
                $killer = [Diagnostics.Process]::Start($inicio)
                try { $killer.WaitForExit() } finally { $killer.Dispose() }
                if (-not $p.WaitForExit(10000)) { throw 'No se pudo cerrar Rodaje.' }
                $Codigo = 1
            }
        } catch { Write-Host "FALLO al cerrar: $_"; $Codigo = 1 }
        finally { $p.Dispose() }
    }
    if (@(Get-Process Rodaje -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Raiz + '\', [StringComparison]::OrdinalIgnoreCase) }).Count -ne 0) { Write-Host 'FALLO: queda un Rodaje del worktree vivo.'; $Codigo = 1 }
}
Write-Host "sin-app: salida $Codigo"
exit $Codigo
