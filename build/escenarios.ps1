# Ejecuta la app real de fondo; cada proceso tiene sus datos, temporales y exportaciones.
# Ejemplo: build\escenarios.ps1 -Paralelo 2 -Comparar
[CmdletBinding(PositionalBinding = $false)]
param(
    [string]$Guion = '*',
    [ValidateRange(1, 64)][int]$Paralelo = 1,
    [switch]$Comparar,
    [switch]$GuardarReferencia,
    [string]$Referencia,
    [string]$Exe
)

$ErrorActionPreference = 'Stop'
$Raiz = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $PSScriptRoot 'comun.psm1') -DisableNameChecking -Force
$E = Inicializar-Rodaje $Raiz
$Base = [IO.Path]::GetFullPath((Join-Path $Raiz 'TestResults\escenarios'))
$ReferenciaPorDefecto = Join-Path $Base 'referencia'
if (-not $Referencia) { $Referencia = $ReferenciaPorDefecto }
if (-not $Exe) { $Exe = Join-Path $Raiz 'dist\Rodaje\app\Rodaje.exe' }
$Exe = [IO.Path]::GetFullPath($Exe)
$Ffprobe = Join-Path $E.FfmpegBin 'ffprobe.exe'
$Activos = New-Object System.Collections.ArrayList
$Pendientes = New-Object System.Collections.Queue
$Resumen = @{}
$Utf8 = New-Object System.Text.UTF8Encoding($false)

function Escribir-Json($objeto, [string]$ruta) {
    [IO.File]::WriteAllText($ruta, (ConvertTo-Json -InputObject $objeto -Depth 100), $Utf8)
}

function Exigir-Dentro([string]$carpeta) {
    $completa = [IO.Path]::GetFullPath($carpeta).TrimEnd('\')
    if (-not $completa.StartsWith($Base + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "La carpeta no está dentro de $Base : $completa"
    }
    # Ninguna limpieza atraviesa un enlace o una unión, ni siquiera en sus padres.
    for ($p = $completa; $p; $p = Split-Path -Parent $p) {
        if ((Test-Path -LiteralPath $p) -and ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "No se usan enlaces como carpetas de resultados: $p"
        }
    }
    if (Test-Path -LiteralPath $completa) {
        $enlace = Get-ChildItem -LiteralPath $completa -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint } | Select-Object -First 1
        if ($enlace) { throw "La carpeta contiene un enlace: $($enlace.FullName)" }
    }
    return $completa
}

function Detener-Arbol($proceso) {
    if (-not $proceso.HasExited) {
        $kill = New-Object Diagnostics.ProcessStartInfo
        $kill.FileName = Join-Path $env:SystemRoot 'System32\taskkill.exe'
        $kill.Arguments = "/PID $($proceso.Id) /T /F"
        $kill.UseShellExecute = $false
        $kill.CreateNoWindow = $true
        $killer = [Diagnostics.Process]::Start($kill)
        try { $killer.WaitForExit() } finally { $killer.Dispose() }
        if (-not $proceso.WaitForExit(10000)) { throw "No se pudo terminar el árbol del proceso $($proceso.Id)." }
    }
}

function Iniciar-Guion($trabajo) {
    $carpeta = Exigir-Dentro (Join-Path $Base $trabajo.Nombre)
    if (Test-Path -LiteralPath $carpeta) { Remove-Item -LiteralPath $carpeta -Recurse -Force }
    foreach ($nombre in 'datos', 'proxies', 'render', 'temp', 'salida') {
        New-Item -ItemType Directory -Path (Join-Path $carpeta $nombre) -Force | Out-Null
    }
    $inicio = New-Object Diagnostics.ProcessStartInfo
    $inicio.FileName = $Exe
    $inicio.Arguments = '--guion "' + $trabajo.Archivo + '" --sin-audio'
    $inicio.WorkingDirectory = $carpeta
    $inicio.UseShellExecute = $false
    $inicio.CreateNoWindow = $true
    $variables = @{
        RODAJE_DATOS = Join-Path $carpeta 'datos'
        RODAJE_PROXIES = Join-Path $carpeta 'proxies'
        RODAJE_RENDER = Join-Path $carpeta 'render'
        TEMP = Join-Path $carpeta 'temp'
        TMP = Join-Path $carpeta 'temp'
        RODAJE_GUION_SALIDA = Join-Path $carpeta 'salida'
        RODAJE_GUION_MEDIOS = $Medios
        RODAJE_FORZAR_WARP = '1'
        RODAJE_HUELLAS_PIXELES = Join-Path $carpeta 'huellas.txt'
        HTTP_PROXY = 'http://127.0.0.1:9'
        HTTPS_PROXY = 'http://127.0.0.1:9'
        ALL_PROXY = 'http://127.0.0.1:9'
        NO_PROXY = ''
    }
    foreach ($v in $variables.Keys) { $inicio.EnvironmentVariables[$v] = $variables[$v] }
    $trabajo.Carpeta = $carpeta
    $trabajo.Proceso = [Diagnostics.Process]::Start($inicio)
    $trabajo.Reloj = [Diagnostics.Stopwatch]::StartNew()
    Write-Host "$($trabajo.Nombre): iniciado (PID $($trabajo.Proceso.Id))"
    return $trabajo
}

function Inspeccionar([string]$archivo) {
    $inicio = New-Object Diagnostics.ProcessStartInfo
    $inicio.FileName = $Ffprobe
    $inicio.Arguments = '-v error -count_frames -show_entries format=format_name,duration:stream=codec_type,codec_name,width,height,avg_frame_rate,nb_read_frames,duration -of json "' + $archivo + '"'
    $inicio.UseShellExecute = $false
    $inicio.CreateNoWindow = $true
    $inicio.RedirectStandardOutput = $true
    $inicio.RedirectStandardError = $true
    $p = [Diagnostics.Process]::Start($inicio)
    try {
        $salida = $p.StandardOutput.ReadToEndAsync()
        $errorTexto = $p.StandardError.ReadToEndAsync()
        if (-not $p.WaitForExit(60000)) { Detener-Arbol $p; throw "ffprobe agotó 60 s: $archivo" }
        if ($p.ExitCode -ne 0) { throw "ffprobe: $($errorTexto.Result)" }
        return ($salida.Result | ConvertFrom-Json)
    } finally { $p.Dispose() }
}

function Resultado($trabajo, [int]$codigo) {
    $fallos = New-Object System.Collections.Generic.List[string]
    $archivos = [ordered]@{}
    $salida = Join-Path $trabajo.Carpeta 'salida'
    foreach ($archivo in Get-ChildItem -LiteralPath $salida -File -Recurse | Sort-Object FullName) {
        $nombre = $archivo.FullName.Substring($salida.Length + 1).Replace('\', '/')
        try { $archivos[$nombre] = Inspeccionar $archivo.FullName }
        catch { $fallos.Add("${nombre}: $_") }
    }
    $estado = $null
    try {
        $estado = Get-Content -LiteralPath (Join-Path $trabajo.Carpeta 'datos\estado-final.json') -Raw -Encoding UTF8 | ConvertFrom-Json
        # Las referencias sirven también desde otro worktree: solo estas dos raíces son variables.
        foreach ($medio in $estado.medios) {
            foreach ($par in @(@($Medios, '$MEDIOS'), @($salida, '$SALIDA'))) {
                if ($medio.ruta.StartsWith($par[0].TrimEnd('\', '/') + '\', [StringComparison]::OrdinalIgnoreCase)) {
                    $medio.ruta = $par[1] + '/' + $medio.ruta.Substring($par[0].TrimEnd('\', '/').Length + 1).Replace('\', '/')
                    break
                }
            }
        }
    } catch { $fallos.Add("estado-final.json: $_") }
    $huellas = Join-Path $trabajo.Carpeta 'huellas.txt'
    # Get-Content añade propiedades de PowerShell a cada texto; ConvertTo-Json 5.1 intenta serializarlas también.
    $lineas = @(if (Test-Path -LiteralPath $huellas) { [IO.File]::ReadAllLines($huellas) | Where-Object { $_.StartsWith('exportacion', [StringComparison]::Ordinal) } | Sort-Object -CaseSensitive })
    if ($archivos.Count -gt 0 -and $lineas.Count -eq 0) { $fallos.Add('Faltan las huellas de exportación.') }
    if (Test-Path -LiteralPath (Join-Path $trabajo.Carpeta 'datos\rodaje-error.txt')) { $fallos.Add('La app dejó rodaje-error.txt.') }
    $resultado = [pscustomobject][ordered]@{ codigo = $codigo; archivos = [pscustomobject]$archivos; huellas = @($lineas); estado = $estado; errores = @($fallos) }
    Escribir-Json $resultado (Join-Path $trabajo.Carpeta 'resultado.json')
    return $resultado
}

function Diferencias($actual, $esperado, [string]$campo = '$') {
    if ($null -eq $actual -or $null -eq $esperado) {
        if ($null -ne $actual -or $null -ne $esperado) { "${campo}: $esperado -> $actual" }
    } elseif ($actual -is [pscustomobject] -and $esperado -is [pscustomobject]) {
        $nombres = @(@($actual.PSObject.Properties.Name) + @($esperado.PSObject.Properties.Name) | Sort-Object -Unique)
        foreach ($nombre in $nombres) {
            $a = $actual.PSObject.Properties[$nombre]; $e = $esperado.PSObject.Properties[$nombre]
            if ($null -eq $a -or $null -eq $e) { "${campo}.${nombre}: campo añadido o ausente" }
            else { Diferencias $a.Value $e.Value "${campo}.${nombre}" }
        }
    } elseif ($actual -is [array] -and $esperado -is [array]) {
        if ($actual.Count -ne $esperado.Count) { "${campo}.cantidad: $($esperado.Count) -> $($actual.Count)" }
        for ($i = 0; $i -lt [Math]::Min($actual.Count, $esperado.Count); $i++) { Diferencias $actual[$i] $esperado[$i] "${campo}[$i]" }
    } elseif (($actual -is [string]) -ne ($esperado -is [string]) -or $actual -cne $esperado) {
        "${campo}: $esperado -> $actual"
    }
}

try {
    if (-not (Test-Path -LiteralPath $Exe -PathType Leaf)) { throw "Falta el exe: $Exe. Publica con build\app.ps1 -Publicar -SoloPublicar." }
    Exigir-Fondo $Exe
    $textoExe = [Text.Encoding]::Unicode.GetString([IO.File]::ReadAllBytes($Exe))
    if (-not $textoExe.Contains('--guion')) { throw 'Este exe no reconoce --guion; publícalo de nuevo antes de correr escenarios.' }
    $textoExe = $null
    if (-not (Test-Path -LiteralPath $Ffprobe -PathType Leaf)) { throw "Falta ffprobe: $Ffprobe" }
    $guiones = @(Get-ChildItem -LiteralPath (Join-Path $Raiz 'tests\escenarios') -Filter '*.jsonl' -File | Where-Object { $_.BaseName -like $Guion -or $_.Name -like $Guion } | Sort-Object Name)
    if ($guiones.Count -eq 0) { throw "No hay guiones para el filtro: $Guion" }
    $Medios = $env:RODAJE_GUION_MEDIOS
    if (-not $Medios) {
        $Medios = Exigir-Dentro (Join-Path $Base 'medios')
        $clip = $null
        for ($dir = $Raiz; $dir -and -not $clip; $dir = Split-Path -Parent $dir) {
            $cache = Join-Path $dir 'TestResults\media-cache'
            if (Test-Path -LiteralPath $cache) { $clip = Get-ChildItem -LiteralPath $cache -Filter 'h264-1080p-23976-aac-*.mp4' -File | Sort-Object Name | Select-Object -First 1 }
        }
        if (-not $clip) { throw 'Falta el clip de autoprueba en TestResults\media-cache. Indica RODAJE_GUION_MEDIOS con clip-prueba.mp4.' }
        New-Item -ItemType Directory -Path $Medios -Force | Out-Null
        Copy-Item -LiteralPath $clip.FullName -Destination (Join-Path $Medios 'clip-prueba.mp4') -Force
    }
    $Medios = [IO.Path]::GetFullPath($Medios)
    foreach ($guionArchivo in $guiones) {
        if ($guionArchivo.BaseName -in 'medios', 'referencia') { throw "Nombre reservado: $($guionArchivo.BaseName)" }
        $Pendientes.Enqueue([pscustomobject]@{ Nombre = $guionArchivo.BaseName; Archivo = $guionArchivo.FullName; Carpeta = ''; Proceso = $null; Reloj = $null; Primera = $null })
    }
    while ($Pendientes.Count -gt 0 -or $Activos.Count -gt 0) {
        while ($Pendientes.Count -gt 0 -and $Activos.Count -lt $Paralelo) {
            $trabajo = $Pendientes.Dequeue()
            try { $null = $Activos.Add((Iniciar-Guion $trabajo)) }
            catch { $Resumen[$trabajo.Nombre] = "FALLO: $_" }
        }
        foreach ($trabajo in @($Activos.ToArray())) {
            $agotado = $trabajo.Reloj.Elapsed.TotalMinutes -ge 10
            if (-not $trabajo.Proceso.HasExited -and -not $agotado) { continue }
            try {
                if ($agotado) { Detener-Arbol $trabajo.Proceso }
                $codigo = if ($agotado) { -2 } else { $trabajo.Proceso.ExitCode }
                Write-Host "$($trabajo.Nombre): recogiendo resultado (salida $codigo)"
                $resultado = Resultado $trabajo $codigo
                $referenciaArchivo = Join-Path $Referencia ($trabajo.Nombre + '.json')
                $nuevo = $Comparar -and -not (Test-Path -LiteralPath $referenciaArchivo)
                if ($nuevo -and $null -eq $trabajo.Primera) {
                    $trabajo.Primera = $resultado
                    $Pendientes.Enqueue($trabajo)
                    continue
                }
                $diferencias = @()
                if ($Comparar) {
                    $esperado = if ($nuevo) { $trabajo.Primera } else { Get-Content -LiteralPath $referenciaArchivo -Raw -Encoding UTF8 | ConvertFrom-Json }
                    $diferencias = @(Diferencias $resultado $esperado)
                }
                $bien = $codigo -eq 0 -and $resultado.errores.Count -eq 0 -and $diferencias.Count -eq 0
                if ($nuevo -and ($trabajo.Primera.codigo -ne 0 -or $trabajo.Primera.errores.Count -gt 0)) { $bien = $false }
                if ($GuardarReferencia -and $bien) {
                    $destino = Exigir-Dentro $ReferenciaPorDefecto
                    New-Item -ItemType Directory -Path $destino -Force | Out-Null
                    Copy-Item -LiteralPath (Join-Path $trabajo.Carpeta 'resultado.json') -Destination (Join-Path $destino ($trabajo.Nombre + '.json')) -Force
                }
                $detalle = if ($nuevo) { 'nuevo; dos corridas comparadas' } elseif ($Comparar) { 'referencia comparada' } else { 'ejecutado' }
                $estado = if ($bien) { 'OK' } else { 'FALLO' }
                $Resumen[$trabajo.Nombre] = "$estado (salida $codigo; $detalle)"
                foreach ($diferencia in $diferencias) { Write-Host "$($trabajo.Nombre): $diferencia" }
                foreach ($errorResultado in $resultado.errores) { Write-Host "$($trabajo.Nombre): $errorResultado" }
            } catch { $Resumen[$trabajo.Nombre] = "FALLO: $_" }
            finally { $trabajo.Proceso.Dispose(); $Activos.Remove($trabajo) }
        }
        if ($Activos.Count -gt 0) { Start-Sleep -Milliseconds 100 }
    }
    foreach ($nombre in @($Resumen.Keys | Sort-Object)) { Write-Host "${nombre}: $($Resumen[$nombre])" }
    if (@($Resumen.Values | Where-Object { $_ -notlike 'OK *' }).Count -gt 0) { exit 1 }
    exit 0
} catch {
    Write-Host "FALLO: $_"
    exit 1
} finally {
    foreach ($trabajo in @($Activos.ToArray())) {
        try { Detener-Arbol $trabajo.Proceso } catch { Write-Warning "$($trabajo.Nombre): $_" } finally { $trabajo.Proceso.Dispose() }
    }
}
