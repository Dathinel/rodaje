# Ejecuta la interfaz publicada con una toma repetible sin archivos personales.
# pwsh -NoProfile -File build\probar-interfaz.ps1 [-SinPublicar] [-PlanoFijo]
[CmdletBinding()]
param(
    [switch]$SinPublicar,
    # El inicio se mueve para el seguimiento. En el centro ya está quieto.
    [switch]$PlanoFijo
)

$ErrorActionPreference = 'Stop'
$raiz = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $PSScriptRoot 'comun.psm1') -DisableNameChecking -Force
$entorno = Inicializar-Rodaje $raiz
$ffmpeg = Join-Path $entorno.FfmpegBin 'ffmpeg.exe'
if (-not (Test-Path -LiteralPath $ffmpeg)) { throw 'Falta FFmpeg. Ejecuta build\preparar-entorno.ps1.' }

$marca = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$salida = Join-Path $raiz "TestResults\interfaz-$marca"
$capturas = Join-Path $salida 'capturas'
$clip = Join-Path $salida 'toma.mp4'
New-Item -ItemType Directory -Path $capturas -Force | Out-Null
Write-Host "Resultados en $salida"

# La textura tiene detalle incluso en los cuatro puntos de seguimiento. Las franjas
# de color permiten reconocer la orientación antes y después del giro de la GPU.
$x = if ($PlanoFijo) { '2*min(n,40)' } else { '44+42*sin(n/19)' }
$y = if ($PlanoFijo) { '2*min(n,26)' } else { '28+26*sin(n/14)' }
$fuente = "color=c=0x736F6A:s=1376x784:r=30:d=7,noise=alls=100:all_seed=42:allf=u,gblur=sigma=1.8," +
    "lutyuv=y='clip((val-112)*2.5+120,16,235)',drawbox=x=100:y=80:w=140:h=620:c=0xE8833A:t=fill," +
    "drawbox=x=1140:y=80:w=120:h=290:c=0x418787:t=fill,crop=1280:720:x='$x':y='$y'"
& $ffmpeg -hide_banner -loglevel error -nostdin -f lavfi -i $fuente -f lavfi -i 'sine=frequency=440:sample_rate=48000:duration=7' -c:v mpeg4 -threads 3 -q:v 3 -g 30 -c:a aac -pix_fmt yuv420p $clip
if ($LASTEXITCODE -ne 0) { throw 'No se pudo generar la toma de prueba.' }

$anteriores = @{}
$aislar = @{
    RODAJE_DATOS = Join-Path $salida 'perfil'
    RODAJE_PROXIES = Join-Path $salida 'proxies'
    RODAJE_RENDER = Join-Path $salida 'render'
    RODAJE_AUTOPRUEBA_CAPTURAS = $capturas
}
try {
    foreach ($clave in $aislar.Keys) {
        $anteriores[$clave] = [Environment]::GetEnvironmentVariable($clave)
        [Environment]::SetEnvironmentVariable($clave, $aislar[$clave])
    }
    $argumentos = @{ Autoprueba = $true; SinPublicar = $SinPublicar; Archivos = @($clip) }
    & (Join-Path $PSScriptRoot 'app.ps1') @argumentos
    if ($LASTEXITCODE -ne 0) { throw "Falló la autoprueba. Consulta $salida y dist\Rodaje\app\rodaje-error.txt." }
    foreach ($nombre in 'inicio','buscar-acciones','preferencias-reabrir','transicion-sin-giro','transicion-visor','seguimiento','exportar-terminado') {
        $archivo = Join-Path $capturas "$nombre.png"
        if (-not (Test-Path -LiteralPath $archivo -PathType Leaf) -or (Get-Item -LiteralPath $archivo).Length -eq 0) {
            throw "Falta la captura de $nombre."
        }
    }
    $total = @(Get-ChildItem -LiteralPath $capturas -Filter '*.png' -File).Count
    Write-Host "Autoprueba terminada. $total capturas en $capturas"
}
finally {
    foreach ($clave in $anteriores.Keys) {
        [Environment]::SetEnvironmentVariable($clave, $anteriores[$clave])
    }
}
