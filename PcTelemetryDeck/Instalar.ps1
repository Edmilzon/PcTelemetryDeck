# Instala PC Telemetry Deck en el perfil del usuario y crea los accesos directos
# (menu inicio + escritorio). Opcionalmente intenta anclarlo a la barra de tareas.
#
# Uso normal:   powershell -ExecutionPolicy Bypass -File Instalar.ps1
# Sin anclar:   powershell -ExecutionPolicy Bypass -File Instalar.ps1 -NoPin

param(
    [string]$Exe,
    [switch]$NoPin
)

$ErrorActionPreference = 'Stop'

function Find-Exe {
    param([string]$Hint)

    if ($Hint -and (Test-Path $Hint)) { return (Resolve-Path $Hint).Path }

    $candidates = @(
        (Join-Path $PSScriptRoot 'dist\PcTelemetryDeck.exe'),
        (Join-Path $PSScriptRoot 'bin\Release\net8.0-windows\win-x64\PcTelemetryDeck.exe')
    )

    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) { return (Resolve-Path $candidate).Path }
    }
    return $null
}

$exePath = Find-Exe -Hint $Exe
if (-not $exePath) {
    Write-Host ''
    Write-Host 'No encuentro PcTelemetryDeck.exe.' -ForegroundColor Red
    Write-Host 'Compila primero:' -ForegroundColor Yellow
    Write-Host '  dotnet publish -c Release'
    Write-Host ''
    exit 1
}

$sourceDir = Split-Path -Parent $exePath
$targetDir = Join-Path $env:LOCALAPPDATA 'Programs\PcTelemetryDeck'
$targetExe = Join-Path $targetDir 'PcTelemetryDeck.exe'

New-Item -ItemType Directory -Force -Path $targetDir | Out-Null

Write-Host "Origen : $exePath"
Write-Host "Destino: $targetDir"

# El exe no se puede sobrescribir si esta en marcha.
Get-Process -Name 'PcTelemetryDeck' -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Host 'Cerrando instancia en ejecucion...' -ForegroundColor Yellow
    $_.CloseMainWindow() | Out-Null
    Start-Sleep -Milliseconds 600
    if (-not $_.HasExited) { $_.Kill() }
}

Copy-Item -Path $exePath -Destination $targetExe -Force

# wwwroot es opcional (el HUD va incrustado en el exe), pero si existe se copia
# para poder editar el diseno sin recompilar.
$sourceWww = Join-Path $sourceDir 'wwwroot'
if (Test-Path $sourceWww) {
    $targetWww = Join-Path $targetDir 'wwwroot'
    if (Test-Path $targetWww) { Remove-Item $targetWww -Recurse -Force }
    Copy-Item -Path $sourceWww -Destination $targetWww -Recurse -Force
    Write-Host 'wwwroot copiado (editable).'
}

function New-Shortcut {
    param([string]$Path, [string]$Target, [string]$WorkDir)

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($Path)
    $shortcut.TargetPath = $Target
    $shortcut.WorkingDirectory = $WorkDir
    $shortcut.IconLocation = "$Target,0"
    $shortcut.Description = 'PC Telemetry Deck'
    $shortcut.WindowStyle = 1
    $shortcut.Save()
    return $Path
}

$startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'PC Telemetry Deck.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'PC Telemetry Deck.lnk'

New-Shortcut -Path $startMenu -Target $targetExe -WorkDir $targetDir | Out-Null
New-Shortcut -Path $desktop -Target $targetExe -WorkDir $targetDir | Out-Null

Write-Host 'Accesos directos creados:'
Write-Host "  $startMenu"
Write-Host "  $desktop"

# Windows 11 bloquea el anclaje automatico; se intenta y si falla se explica.
if (-not $NoPin) {
    $pinned = $false
    $pinFolder = Join-Path $env:APPDATA 'Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar'
    try {
        $shellApp = New-Object -ComObject Shell.Application
        $folder = $shellApp.Namespace((Split-Path -Parent $startMenu))
        $item = $folder.ParseName((Split-Path -Leaf $startMenu))
        $item.InvokeVerb('taskbarpin')
        for ($i = 0; $i -lt 6; $i++) {
            Start-Sleep -Milliseconds 400
            if (Test-Path (Join-Path $pinFolder 'PC Telemetry Deck.lnk')) { $pinned = $true; break }
        }
    } catch {
        $pinned = $false
    }

    if ($pinned) {
        Write-Host ''
        Write-Host 'Anclado a la barra de tareas.' -ForegroundColor Green
    } else {
        Write-Host ''
        Write-Host 'Windows no permite anclar automaticamente (normal en Windows 11).' -ForegroundColor Yellow
        Write-Host 'Hazlo a mano con los pasos de abajo (10 segundos).' -ForegroundColor DarkGray
    }
}

Write-Host ''
Write-Host '=====================================================' -ForegroundColor Cyan
Write-Host ' COMO ANCLARLO A LA BARRA DE TAREAS' -ForegroundColor Cyan
Write-Host '=====================================================' -ForegroundColor Cyan
Write-Host '  1. Pulsa Inicio y escribe: PC Telemetry Deck'
Write-Host '  2. Clic derecho sobre el resultado'
Write-Host '     - Windows 11: "Mostrar mas opciones" > "Anclar a la barra de tareas"'
Write-Host '     - Windows 10: "Anclar a la barra de tareas"'
Write-Host ''
Write-Host '  Tambien puedes arrastrar el acceso del escritorio a la barra.'
Write-Host ''
Write-Host 'Al abrirlo pedira permisos de administrador (necesarios para leer' -ForegroundColor DarkGray
Write-Host 'temperaturas y abrir el puerto). Acepta y vera la direccion para' -ForegroundColor DarkGray
Write-Host 'abrir el panel desde el movil.' -ForegroundColor DarkGray
Write-Host ''
