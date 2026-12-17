# Reproduce el cambio de plano y la exportación vertical con los modelos y el corpus locales.
# pwsh build/probar-montaje.ps1 -Modulos D:\ruta\modulos
# La carpeta contiene un subdirectorio por módulo compilado, cada uno con su paquete.json.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Modulos)

$ErrorActionPreference = 'Stop'
$raiz = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $PSScriptRoot 'comun.psm1') -DisableNameChecking -Force
$e = Inicializar-Rodaje $raiz -Fases 1
Usar-DotnetLocal $e
$ffmpeg = Join-Path $e.FfmpegBin 'ffmpeg.exe'
$foto = Join-Path $e.Entorno 'corpus\vision\retrato.png'
$voz = Join-Path $e.Entorno 'corpus\audio-ia\voz-48k.wav'
$origen = (Resolve-Path -LiteralPath $Modulos).Path
foreach ($file in $ffmpeg, $foto, $voz) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Falta $file. Prepara el entorno y el corpus local." }
}
$destino = Join-Path $raiz ('TestResults\montaje-' + [guid]::NewGuid().ToString('N'))
$bin = Join-Path $destino 'modulos'
New-Item -ItemType Directory -Path $bin -Force | Out-Null
$ids = @('modulo-vision', 'modulo-audio-ia', 'modulo-subtitulos', 'modulo-voz')
foreach ($id in $ids) {
    $carpeta = Join-Path $origen $id
    if (-not (Test-Path -LiteralPath (Join-Path $carpeta 'paquete.json'))) { throw "Falta el módulo compilado $id en $origen." }
    # Una unión local conserva la instalación de prueba y evita duplicar los pesos de los modelos.
    New-Item -ItemType Junction -Path (Join-Path $bin $id) -Target $carpeta | Out-Null
}
$dos = Join-Path $destino 'cambio.mkv'
$video = Join-Path $destino 'montaje.mkv'
& $ffmpeg -nostdin -loglevel error -loop 1 -i $foto -f lavfi -i 'color=gray:s=960x540:r=25:d=3' -filter_complex "[0:v]scale=-2:490[a];[1:v][a]overlay=x='if(lt(t,1.5),20,W-w-20)':y=50:shortest=1" -t 3 -c:v ffv1 $dos
if ($LASTEXITCODE) { throw 'No se pudo crear el cambio de plano.' }
& $ffmpeg -nostdin -loglevel error -stream_loop -1 -i $dos -ss 18 -i $voz -t 16 -filter:a "volume=enable='between(t,5,7)':volume=0" -c:a pcm_s16le -c:v copy $video
if ($LASTEXITCODE) { throw 'No se pudo crear el ejemplo narrado.' }
$anterior = $env:RODAJE_DOS_PLANOS
$doblaje = $env:RODAJE_MODULOS_DOBLAJE
try {
    $env:RODAJE_DOS_PLANOS = $destino
    $env:RODAJE_MODULOS_DOBLAJE = $bin
    $proyecto = Join-Path $raiz 'tests\Rodaje.App.Tests\Rodaje.App.Tests.csproj'
    & $e.Dotnet test $proyecto --nologo --filter 'FullyQualifiedName~Montage|FullyQualifiedName~ShotContinuity|FullyQualifiedName~Dubbing|FullyQualifiedName~StoryRanker' --results-directory $destino --logger 'trx;LogFileName=montaje.trx'
    if ($LASTEXITCODE) { throw "Falló la prueba. Consulta $destino." }
    Write-Host "Pruebas y material en $destino"
} finally {
    $env:RODAJE_DOS_PLANOS = $anterior
    $env:RODAJE_MODULOS_DOBLAJE = $doblaje
}
