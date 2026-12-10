# Prueba el cliente Native AOT a través del lanzador y una app normal minimizada.
[CmdletBinding(PositionalBinding = $false)]
param([switch]$SinPublicar)

$ErrorActionPreference = 'Stop'
$Raiz = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $PSScriptRoot 'comun.psm1') -DisableNameChecking -Force
$E = Inicializar-Rodaje $Raiz
$Base = [IO.Path]::GetFullPath((Join-Path $Raiz 'TestResults\cli-vivo'))
$Exe = Join-Path $Raiz 'dist\Rodaje\app\Rodaje.exe'
$Lanzador = Join-Path $Raiz 'dist\Rodaje\Rodaje.exe'
$Utf8 = New-Object Text.UTF8Encoding($false)
$App = $null
$Codigo = 1
$Variables = @{}
$Anteriores = @{}

function Exigir-Dentro([string]$carpeta) {
    $completa = [IO.Path]::GetFullPath($carpeta).TrimEnd('\')
    if (-not $completa.StartsWith($Base + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "Fuera de la carpeta de prueba: $completa" }
    for ($p = $completa; $p; $p = Split-Path -Parent $p) {
        if ((Test-Path -LiteralPath $p) -and ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "No se usan enlaces: $p" }
    }
    if (Test-Path -LiteralPath $completa) {
        if (Get-ChildItem -LiteralPath $completa -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint } | Select-Object -First 1) { throw "La carpeta contiene un enlace: $completa" }
    }
    return $completa
}

function Detener-Arbol($proceso) {
    if (-not $proceso.HasExited) {
        $inicio = New-Object Diagnostics.ProcessStartInfo
        $inicio.FileName = Join-Path $env:SystemRoot 'System32\taskkill.exe'
        $inicio.Arguments = "/PID $($proceso.Id) /T /F"
        $inicio.UseShellExecute = $false
        $inicio.CreateNoWindow = $true
        $inicio.RedirectStandardOutput = $true
        $inicio.RedirectStandardError = $true
        $killer = [Diagnostics.Process]::Start($inicio)
        try { $killer.WaitForExit() } finally { $killer.Dispose() }
        if (-not $proceso.WaitForExit(10000)) { throw 'No se pudo terminar el árbol de Rodaje.' }
    }
}

# ProcessStartInfo.Arguments en Windows PowerShell 5.1: conserva comillas y barras de JSON y rutas.
function Citar([string]$texto) {
    return '"' + [regex]::Replace([regex]::Replace($texto, '(\\*)"', '$1$1\"'), '(\\+)$', '$1$1') + '"'
}

function Invocar-Cli([string[]]$Argumentos, [string]$Entrada = '', [int]$Esperado = 0, [string]$Programa = $Lanzador, [switch]$Rapido) {
    $inicio = New-Object Diagnostics.ProcessStartInfo
    $inicio.FileName = $Programa
    $inicio.Arguments = (@('--cli') + $Argumentos | ForEach-Object { Citar $_ }) -join ' '
    $inicio.WorkingDirectory = $Base
    $inicio.UseShellExecute = $false
    $inicio.CreateNoWindow = $true
    $inicio.RedirectStandardInput = $true
    $inicio.RedirectStandardOutput = $true
    $inicio.RedirectStandardError = $true
    $inicio.StandardOutputEncoding = $Utf8
    $inicio.StandardErrorEncoding = $Utf8
    foreach ($v in $Variables.Keys) { $inicio.EnvironmentVariables[$v] = $Variables[$v] }
    $reloj = [Diagnostics.Stopwatch]::StartNew()
    $p = [Diagnostics.Process]::Start($inicio)
    try {
        $salida = $p.StandardOutput.ReadToEndAsync()
        $errores = $p.StandardError.ReadToEndAsync()
        # PowerShell 5.1 no ofrece ProcessStartInfo.StandardInputEncoding.
        $entradaUtf8 = New-Object IO.StreamWriter($p.StandardInput.BaseStream, $Utf8)
        try { $entradaUtf8.Write($Entrada) } finally { $entradaUtf8.Dispose() }
        $ventana = $false
        do {
            $p.Refresh()
            # Si el proceso acaba entre Refresh y el getter, PowerShell recibe null.
            $hwnd = $p.MainWindowHandle
            if ($null -ne $hwnd -and $hwnd -ne [IntPtr]::Zero) { $ventana = $true }
            if ($reloj.Elapsed.TotalSeconds -gt 45) { throw 'El cliente agotó 45 s.' }
        } while (-not $p.WaitForExit(5))
        $reloj.Stop()
        if ($ventana) { throw "El cliente abrió una ventana. Salida $($p.ExitCode). $($errores.Result) $($salida.Result)" }
        if ($Rapido -and $reloj.Elapsed.TotalSeconds -ge 10) { throw 'El cliente tardó 10 s o más sin puerta.' }
        if ($p.ExitCode -ne $Esperado) { throw "CLI salió con $($p.ExitCode), se esperaba $Esperado. $($errores.Result)" }
        $lineas = @($salida.Result -split '\r?\n' | Where-Object { $_.Trim().Length -gt 0 } | ForEach-Object { ConvertFrom-Json -InputObject $_ })
        if ($lineas.Count -eq 0) { throw 'El lanzador no devolvió JSON.' }
        if ($Esperado -eq 0 -and @($lineas | Where-Object { $_.ok -ne $true }).Count -ne 0) { throw 'Una orden falló con salida 0.' }
        if ($Rapido) { Write-Host ('Sin puerta: salida 0, lista vacía, sin ventana, {0:0.000} s ({1})' -f $reloj.Elapsed.TotalSeconds, $Programa.Substring($Raiz.Length + 1)) }
        return $lineas
    } finally {
        try { Detener-Arbol $p } finally { $p.Dispose() }
    }
}

function Orden([string]$Nombre, [hashtable]$Datos = @{}) {
    $respuesta = @(Invocar-Cli @($Nombre, '--args', (ConvertTo-Json -InputObject $Datos -Depth 20 -Compress)))
    if ($respuesta.Count -ne 1) { throw "Se esperaba una línea para $Nombre." }
    Write-Host "${Nombre}: OK"
    return $respuesta[0].resultado
}

function Comprobar-Clips([int]$Cantidad) {
    $secuencia = Orden 'secuencia'
    $clips = @($secuencia.pistas | ForEach-Object { $_.clips } | Where-Object { $null -ne $_ })
    if ($clips.Count -ne $Cantidad) { throw "Se esperaban $Cantidad clips; llegaron $($clips.Count)." }
    Write-Host "Clips: $Cantidad (OK)"
}

try {
    $abiertas = @(Get-Process Rodaje -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe -or $_.Path -eq $Lanzador })
    if ($abiertas.Count -gt 0) { throw 'Ya hay un Rodaje de esta distribución abierto; ciérralo antes de probar.' }
    if (-not $SinPublicar) {
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'app.ps1') -SoloPublicar
        if ($LASTEXITCODE -ne 0) { throw 'Falló la publicación.' }
    }
    foreach ($programa in @($Exe, $Lanzador)) {
        if (-not (Test-Path -LiteralPath $programa -PathType Leaf)) { throw "Falta $programa." }
    }
    foreach ($nombre in @('datos', 'medios', 'salida', 'proxies', 'render', 'temp')) {
        $carpeta = Exigir-Dentro (Join-Path $Base $nombre)
        if ($nombre -eq 'datos' -and (Test-Path -LiteralPath $carpeta)) { Remove-Item -LiteralPath $carpeta -Recurse -Force }
        New-Item -ItemType Directory -Path $carpeta -Force | Out-Null
    }
    $Variables = @{
        RODAJE_DATOS = Join-Path $Base 'datos'
        RODAJE_PROXIES = Join-Path $Base 'proxies'
        RODAJE_RENDER = Join-Path $Base 'render'
        TEMP = Join-Path $Base 'temp'
        TMP = Join-Path $Base 'temp'
    }
    # La fuente se fabrica aquí: el guion también funciona en un worktree sin media-cache.
    $clip = Join-Path $Base 'medios\clip-prueba.mp4'
    if (-not (Test-Path -LiteralPath $clip)) {
        $clipTemporal = Exigir-Dentro (Join-Path $Base ('medios\clip-' + [Guid]::NewGuid().ToString('N') + '.mp4'))
        $ffmpeg = Join-Path $E.FfmpegBin 'ffmpeg.exe'
        $inicio = New-Object Diagnostics.ProcessStartInfo
        $inicio.FileName = $ffmpeg
        $inicio.Arguments = '-hide_banner -loglevel error -f lavfi -i testsrc2=size=320x180:rate=24 -t 3 -an -c:v mpeg4 -q:v 4 ' + (Citar $clipTemporal)
        $inicio.UseShellExecute = $false
        $inicio.CreateNoWindow = $true
        $p = [Diagnostics.Process]::Start($inicio)
        try {
            if (-not $p.WaitForExit(30000) -or $p.ExitCode -ne 0) { throw 'No se pudo fabricar el clip de prueba.' }
            Move-Item -LiteralPath $clipTemporal -Destination (Exigir-Dentro $clip)
        } finally {
            try { Detener-Arbol $p } finally { $p.Dispose() }
            if (Test-Path -LiteralPath $clipTemporal) { Remove-Item -LiteralPath $clipTemporal -Force }
        }
    }
    $ajustes = @{ agentGate = $true; agentFolders = @((Join-Path $Base 'medios'), (Join-Path $Base 'salida')) }
    [IO.File]::WriteAllText((Join-Path $Base 'datos\ajustes.json'), (ConvertTo-Json -InputObject $ajustes -Depth 10), $Utf8)

    foreach ($programa in @($Exe, $Lanzador)) {
        $vacias = @(Invocar-Cli -Argumentos @('--instancias') -Programa $programa -Rapido)
        if ($vacias.Count -ne 1 -or @($vacias[0].resultado.instancias).Count -ne 0) { throw 'Se esperaba una lista vacía antes de abrir la app.' }
    }
    foreach ($v in $Variables.Keys) {
        $Anteriores[$v] = [Environment]::GetEnvironmentVariable($v, 'Process')
        [Environment]::SetEnvironmentVariable($v, $Variables[$v], 'Process')
    }
    $App = Start-Process -FilePath $Exe -WorkingDirectory $Base -WindowStyle Hidden -PassThru
    $null = $App.Handle
    $puerta = Join-Path $Base "datos\agentes\puerta-$($App.Id).json"
    $espera = [Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-Path -LiteralPath $puerta)) {
        if ($App.HasExited) { throw "Rodaje cerró antes de abrir la puerta (salida $($App.ExitCode))." }
        if ($espera.Elapsed.TotalSeconds -gt 45) { throw 'La puerta no apareció en 45 s.' }
        Start-Sleep -Milliseconds 100
    }
    Write-Host 'Puerta activa: OK'
    $nombre = 'CLI vivo ñandú'
    $nuevo = Orden 'proyecto.nuevo' @{ nombre = $nombre }
    if ($nuevo.proyecto.nombre -cne $nombre) { throw 'proyecto.nuevo no conservó el nombre UTF-8.' }
    $importado = Orden 'medios.importar' @{ rutas = @($clip) }
    if (@($importado.medios).Count -ne 1) { throw 'No se importó el clip.' }
    $anadido = Orden 'clip.anadir' @{ medio = $importado.medios[0].id; entrada = 0; salida = 2 }
    $null = Orden 'clip.cortar' @{ clip = $anadido.creados[0]; t = 1 }
    $estado = Orden 'estado'
    if (-not $estado.puedeDeshacer) { throw 'El corte no dejó historial.' }
    Comprobar-Clips 2
    $null = Orden 'deshacer'
    Comprobar-Clips 1
    $rutaLote = Join-Path $Base ('salida\Lote ñandú café 日本語-' + [Guid]::NewGuid().ToString('N') + '.rodaje')
    $ordenLote = ConvertTo-Json -InputObject @{ orden = 'proyecto.guardar'; args = @{ ruta = $rutaLote } } -Depth 5 -Compress
    $lote = @(Invocar-Cli -Argumentos @('--lote') -Entrada "{`"orden`":`"estado`"}`n{`"orden`":`"secuencia`"}`n$ordenLote`n")
    if ($lote.Count -ne 3) { throw 'El lote no devolvió tres líneas.' }
    if ($lote[2].resultado.ruta -cne $rutaLote) { throw 'El lote no conservó el texto UTF-8.' }
    Write-Host '--lote: tres órdenes, tres líneas y texto UTF-8 OK'
    $invalida = @(Invocar-Cli -Argumentos @('orden-invalida') -Esperado 1)
    if ($invalida.Count -ne 1 -or $invalida[0].ok -ne $false -or $invalida[0].error.codigo -ne 'orden-desconocida') { throw 'La orden inválida no devolvió su código.' }
    Write-Host 'Orden inválida: salida 1, orden-desconocida (OK)'
    $Codigo = 0
} catch {
    Write-Host "FALLO: $_"
} finally {
    if ($null -ne $App) {
        try {
            if (-not $App.HasExited) {
                $null = $App.CloseMainWindow()
                if (-not $App.WaitForExit(15000)) {
                    Detener-Arbol $App
                    throw 'Hubo que matar la app porque no cerró en 15 s.'
                }
            }
            Write-Host 'App cerrada: OK'
        } catch { Write-Host "FALLO al cerrar: $_"; $Codigo = 1 }
        finally { $App.Dispose() }
    }
    foreach ($v in $Anteriores.Keys) { [Environment]::SetEnvironmentVariable($v, $Anteriores[$v], 'Process') }
}
Write-Host "cli-vivo: salida $Codigo"
exit $Codigo
