$ErrorActionPreference = 'Stop'
$secretPath = Join-Path $PSScriptRoot 'local\pressing-db-password.secure'
if (-not (Test-Path -LiteralPath $secretPath)) { throw 'Secret MariaDB local introuvable.' }
$secure = Get-Content -Raw -LiteralPath $secretPath | ConvertTo-SecureString
$pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try {
    $password = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
    $env:ConnectionStrings__PressingDatabase = "Server=127.0.0.1;Port=3306;Database=pressing_lan;User ID=pressing_app;Password=$password;SslMode=None"
    $apiDll = Join-Path $PSScriptRoot 'bin\Release\net10.0\Pressing.Lan.Api.dll'
    if (-not (Test-Path -LiteralPath $apiDll)) { throw 'Le serveur API compilé est introuvable.' }
    dotnet $apiDll
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
    Remove-Item Env:ConnectionStrings__PressingDatabase -ErrorAction SilentlyContinue
    Remove-Variable password, secure -ErrorAction SilentlyContinue
}
