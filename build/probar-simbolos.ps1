#Requires -Version 7.2
# Comprueba el lanzador y el editor publicados sin ejecutar los binarios ni imprimir rutas privadas.
# pwsh build/probar-simbolos.ps1
# Para un módulo nativo pasa su exe. Para Traducir pasa sus dos DLL, pues el exe es el host de .NET.
# pwsh build/probar-simbolos.ps1 Rodaje.Module.Translate.dll Rodaje.Modules.Protocol.dll
[CmdletBinding()]
param([Parameter(Position=0, ValueFromRemainingArguments)][string[]]$Archivo)

$ErrorActionPreference = 'Stop'
if (-not $Archivo) {
    $dist = Join-Path (Split-Path -Parent $PSScriptRoot) 'dist\Rodaje'
    $Archivo = @((Join-Path $dist 'Rodaje.exe'), (Join-Path $dist 'app\Rodaje.exe'))
}
foreach ($ruta in $Archivo) {
    $file = Get-Item -LiteralPath $ruta -Force
    $flujo = $file.OpenRead()
    try {
        $pe = [System.Reflection.PortableExecutable.PEReader]::new($flujo)
        try {
            $entradas = @($pe.ReadDebugDirectory() | Where-Object Type -eq 'CodeView')
            if (-not $entradas) { throw "$($file.Name) carece de la referencia a sus símbolos." }
            foreach ($entrada in $entradas) {
                $pdb = $pe.ReadCodeViewDebugDirectoryData($entrada).Path.Replace('\', '/')
                $nombre = $file.BaseName + '.pdb'
                $virtual = $pe.HasMetadata -and $pdb.StartsWith('/_/', [StringComparison]::Ordinal) -and
                    [IO.Path]::GetFileName($pdb) -eq $nombre
                if ($pdb -ne $nombre -and -not $virtual) {
                    throw "$($file.Name) contiene una referencia de símbolos inesperada. Comprueba el mapa de rutas de Release."
                }
            }
            Write-Host "$($file.Name) conserva el nombre del PDB sin la ruta del equipo."
        }
        finally { $pe.Dispose() }
    }
    finally { $flujo.Dispose() }
}
