$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$apiLauncher = Join-Path $PSScriptRoot 'Start-PressingApi.ps1'
$desktopCandidates = @(
    (Join-Path $projectRoot 'Pressing.Lan.Desktop\dist-assistant-solde\Pressing.Lan.Desktop.exe'),
    (Join-Path $projectRoot 'Pressing.Lan.Desktop\dist-admin-email-settings\Pressing.Lan.Desktop.exe'),
    (Join-Path $projectRoot 'Pressing.Lan.Desktop\bin\Release\net10.0-windows\Pressing.Lan.Desktop.exe')
)
$desktopExe = $desktopCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $desktopExe) { throw 'Application desktop introuvable. Publie d’abord Pressing.Lan.Desktop.' }

$alreadyRunning = $false
try { Invoke-RestMethod -Uri 'http://127.0.0.1:5071/api/health' -TimeoutSec 10 | Out-Null; $alreadyRunning = $true } catch {}
if (-not $alreadyRunning) {
    Start-Process -FilePath 'powershell.exe' -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-File',('"'+$apiLauncher+'"')) -WorkingDirectory $projectRoot -WindowStyle Hidden
    $ready = $false
    for ($attempt=0; $attempt -lt 90; $attempt++) {
        Start-Sleep -Seconds 1
        try {
            $health = Invoke-RestMethod -Uri 'http://127.0.0.1:5071/api/health' -TimeoutSec 10
            if ($health.status -eq 'ok' -and $health.database -eq 'connected') { $ready = $true; break }
        } catch {}
    }
    if (-not $ready) { throw 'Le serveur local ne répond pas. Vérifie XAMPP/MariaDB, le compte pressing_app et le fichier local\pressing-db-password.secure.' }
}
Start-Process -FilePath $desktopExe -WorkingDirectory (Split-Path -Parent $desktopExe)
