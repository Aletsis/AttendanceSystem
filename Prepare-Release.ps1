# Script para preparar los archivos de instalación
param(
    [string]$Configuration = "Release",
    [string]$OutputDir = ".\Release",
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"

$versionArgs = @()
if (-not [string]::IsNullOrWhiteSpace($Version)) {
    if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') {
        Write-Host "ERROR: Versión inválida '$Version'. Debe cumplir SemVer (ej. 2.3.4 o 2.4.0-rc.1)." -ForegroundColor Red
        exit 1
    }
    $versionArgs += "/p:Version=$Version"
    $versionArgs += "/p:InformationalVersion=$Version"
    Write-Host "Usando versión explícita para compilación: $Version" -ForegroundColor Cyan
}

Write-Host "1. Limpiando directorios de salida..." -ForegroundColor Cyan
if (Test-Path $OutputDir) { Remove-Item $OutputDir -Recurse -Force }
New-Item -ItemType Directory -Path "$OutputDir\Web" | Out-Null
New-Item -ItemType Directory -Path "$OutputDir\Service" | Out-Null
New-Item -ItemType Directory -Path "$OutputDir\Desktop" | Out-Null
New-Item -ItemType Directory -Path "$OutputDir\Database" | Out-Null

Write-Host "2. Publicando Aplicación Web (Blazor Server)..." -ForegroundColor Cyan
dotnet publish "src/Presentation/AttendanceSystem.Blazor.Server" -c $Configuration -r win-x64 --self-contained true -o "$OutputDir\Web" @versionArgs
if ($LASTEXITCODE -ne 0) { Write-Host "ERROR: falló la publicación de la Web." -ForegroundColor Red; exit 1 }

Write-Host "2.1 Publicando Programa de Escritorio (WPF)..." -ForegroundColor Cyan
# Autocontenido como la web. Su appsettings.json lo genera el instalador (setup_script.iss no lo copia).
dotnet publish "src/Presentation/AttendanceSystem.WPF" -c $Configuration -r win-x64 --self-contained true -o "$OutputDir\Desktop" @versionArgs
if ($LASTEXITCODE -ne 0) { Write-Host "ERROR: falló la publicación del programa de escritorio." -ForegroundColor Red; exit 1 }

Write-Host "3. Publicando Servicio Windows (ZKTeco)..." -ForegroundColor Cyan
# IMPORTANTE: El servicio ZKTeco DEBE ser x86 porque el SDK de ZK suele ser de 32 bits.
# Usamos PublishSingleFile=false para evitar que los DLLs nativos queden atrapados en un bundle 
# que se extrae a temp, lo cual dificulta que el registro COM los encuentre.
dotnet publish "src/Presentation/AttendanceSystem.ZKTeco.Service" -c $Configuration -r win-x86 --self-contained true -o "$OutputDir\Service" /p:PublishSingleFile=false @versionArgs
if ($LASTEXITCODE -ne 0) { Write-Host "ERROR: falló la publicación del Servicio." -ForegroundColor Red; exit 1 }

Write-Host "4. Copiando SDK ZKTeco a la raíz del servicio..." -ForegroundColor Cyan
# Copiar todos los DLLs del SDK a la carpeta raíz del servicio para asegurar visibilidad
Copy-Item ".\src\Infrastructure\AttendanceSystem.ZKTeco\lib\*.dll" -Destination "$OutputDir\Service\" -Force

Write-Host "5. Limpiando subcarpeta 'lib' redundante..." -ForegroundColor Cyan
# dotnet publish a veces crea una subcarpeta lib. Movemos todo lo que haya ahí a la raíz y la borramos.
if (Test-Path "$OutputDir\Service\lib") {
    Get-ChildItem "$OutputDir\Service\lib\*" | Move-Item -Destination "$OutputDir\Service\" -Force
    Remove-Item "$OutputDir\Service\lib" -Recurse -Force
}

Write-Host "6. Copiando scripts de base de datos e IIS..." -ForegroundColor Cyan
Copy-Item ".\Deploy\init_db.sql" -Destination "$OutputDir\Database\" -Force
Copy-Item ".\Deploy\enable_iis.ps1" -Destination "$OutputDir\Database\" -Force
Copy-Item ".\Deploy\configure_iis.bat" -Destination "$OutputDir\Web\" -Force

Write-Host "7. Verificando ausencia de archivos de configuración sensibles..." -ForegroundColor Cyan
$ForbiddenFiles = @(
    "Web\appsettings.json", "Web\appsettings.Production.json", "Web\appsettings.Development.json",
    "Desktop\appsettings.json", "Desktop\appsettings.Production.json", "Desktop\appsettings.Development.json",
    "Service\appsettings.json", "Service\appsettings.Production.json", "Service\appsettings.Development.json"
)
foreach ($forbidden in $ForbiddenFiles) {
    $fullPath = Join-Path $OutputDir $forbidden
    if (Test-Path $fullPath) {
        Write-Warning "Eliminando archivo de configuración local del paquete de release: $forbidden"
        Remove-Item $fullPath -Force
    }
}

Write-Host "8. Verificando archivos críticos..." -ForegroundColor Cyan
$CriticalFiles = @(
    "Service\zkemkeeper.dll", "Service\Interop.zkemkeeper.dll", "Service\commpro.dll", "Service\AttendanceSystem.ZKTeco.Service.exe",
    "Web\AttendanceSystem.Blazor.Server.dll", "Web\aspnetcorev2_inprocess.dll", "Web\web.config", "Web\configure_iis.bat",
    "Desktop\AttendanceSystem.WPF.exe",
    "Database\init_db.sql", "Database\enable_iis.ps1"
)
$Missing = @()

foreach ($file in $CriticalFiles) {
    if (-not (Test-Path "$OutputDir\$file")) {
        $Missing += $file
    }
}

if ($Missing.Count -gt 0) {
    Write-Host "ERROR: Faltan archivos críticos en el Release:" -ForegroundColor Red
    $Missing | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    exit 1
}

Write-Host "------------------------------------------" -ForegroundColor Green
Write-Host "COMPILACION COMPLETADA EXITOSAMENTE" -ForegroundColor Green
Write-Host "Los archivos estan listos en la carpeta $OutputDir" -ForegroundColor Green
Write-Host "------------------------------------------"
