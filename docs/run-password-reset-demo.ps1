# Chay tren Windows, tu thu muc goc repo.
# Script khoi dong ca server + client local. Khong ghi Gmail App Password vao file.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$server = Join-Path $root 'Server\bin\Debug\net10.0-windows\Server.exe'
$client = Join-Path $root 'SampleChatApp\SampleChatApp\bin\Debug\net10.0-windows\SampleChatApp.exe'

if (!(Test-Path $server) -or !(Test-Path $client)) {
    throw 'Build Server va SampleChatApp truoc (xem docs/HUONG-DAN-QUEN-MAT-KHAU.md).'
}
if (Get-Process -Name Server -ErrorAction SilentlyContinue) {
    throw 'Hay tat Server.exe dang chay truoc khi chay script.'
}

function Read-Secret([string]$prompt) {
    $secure = Read-Host $prompt -AsSecureString
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try {
        return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr)
    } finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr)
        $secure.Dispose()
    }
}

$smtpEmail = (Read-Host 'Gmail dung de gui OTP').Trim()
$appPassword = Read-Secret 'Gmail App Password (16 ky tu)'
if ([string]::IsNullOrWhiteSpace($smtpEmail) -or [string]::IsNullOrWhiteSpace($appPassword)) {
    throw 'Thieu Gmail/App Password.'
}
$db = Read-Secret 'SQL connection string (Enter de dung LocalDB ChatApp)'

# Tao chung chi TLS rieng cho lan demo. PFX o ngoai source repo.
$dir = Join-Path $env:LOCALAPPDATA ('NT106Chat\ResetTLS\' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir -Force | Out-Null
$pfx = Join-Path $dir 'reset.pfx'
$bytes = New-Object byte[] 32
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
$pfxPassword = [Convert]::ToBase64String($bytes)
[Array]::Clear($bytes, 0, $bytes.Length)

$cert = New-SelfSignedCertificate -DnsName 'localhost' -CertStoreLocation 'Cert:\CurrentUser\My' -KeyExportPolicy Exportable -KeyLength 2048 -NotAfter (Get-Date).AddDays(30)
try {
    $pfxSecure = ConvertTo-SecureString $pfxPassword -AsPlainText -Force
    try { Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $pfxSecure | Out-Null }
    finally { $pfxSecure.Dispose() }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $pin = ([BitConverter]::ToString($sha.ComputeHash($cert.RawData))).Replace('-', '') }
    finally { $sha.Dispose() }
} finally {
    Remove-Item ('Cert:\CurrentUser\My\' + $cert.Thumbprint) -ErrorAction SilentlyContinue
}

# Chi thiet lap bien moi truong trong tien trinh va cac app con; khong dung setx cho mat khau.
$env:CHATAPP_HOST = '127.0.0.1'
$env:CHATAPP_SMTP_EMAIL = $smtpEmail
$env:CHATAPP_SMTP_APP_PASSWORD = $appPassword
$env:CHATAPP_RESET_CERT_PATH = $pfx
$env:CHATAPP_RESET_CERT_PASSWORD = $pfxPassword
$env:CHATAPP_RESET_CERT_SHA256 = $pin
if ([string]::IsNullOrWhiteSpace($db)) {
    $env:CHATAPP_SQL_CONNECTION = 'Server=(localdb)\MSSQLLocalDB;Database=ChatApp;Integrated Security=True;TrustServerCertificate=True;'
} else {
    $env:CHATAPP_SQL_CONNECTION = $db
}

try {
    $serverProcess = Start-Process -FilePath $server -WorkingDirectory (Split-Path $server) -PassThru
    # Xoa bien chi danh cho server TRUOC khi chay client.
    Remove-Item Env:CHATAPP_SMTP_EMAIL, Env:CHATAPP_SMTP_APP_PASSWORD, Env:CHATAPP_RESET_CERT_PATH, Env:CHATAPP_RESET_CERT_PASSWORD, Env:CHATAPP_SQL_CONNECTION -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 3
    Start-Process -FilePath $client -WorkingDirectory (Split-Path $client) | Out-Null
    Write-Host 'Da khoi dong hai app. Doi server san sang roi thu Quen mat khau.'
    Write-Host 'Dong server khi demo xong, roi xoa thu muc PFX:'
    Write-Host $dir
} finally {
    Remove-Item Env:CHATAPP_SMTP_EMAIL, Env:CHATAPP_SMTP_APP_PASSWORD, Env:CHATAPP_RESET_CERT_PATH, Env:CHATAPP_RESET_CERT_PASSWORD, Env:CHATAPP_SQL_CONNECTION -ErrorAction SilentlyContinue
    $appPassword = $db = $pfxPassword = $null
}
