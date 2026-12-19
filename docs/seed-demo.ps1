# Tạo dữ liệu demo: alice + bob (đã là bạn) + carol (bạn của alice, chưa nhắn), có tin nhắn, ảnh, PDF.
# Cần server đang chạy. Chạy lại nhiều lần được (tài khoản đã có thì bỏ qua bước đăng ký/kết bạn).
# Chạy: powershell -ExecutionPolicy Bypass -File docs\seed-demo.ps1 [-ServerHost 127.0.0.1]
# Mật khẩu cả 3 tài khoản: Demo123!
param([string]$ServerHost = '127.0.0.1', [int]$Port = 9999)

$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
function Enc($o) { [Convert]::ToBase64String($utf8.GetBytes(($o | ConvertTo-Json -Compress))) }
function Read-RawLine($s) {
    $ms = New-Object System.IO.MemoryStream
    while (($b = $s.ReadByte()) -ne -1 -and $b -ne 10) { $ms.WriteByte([byte]$b) }
    $utf8.GetString($ms.ToArray()).TrimEnd("`r")
}
function Write-Line($s, $text) { $b = $utf8.GetBytes("$text`n"); $s.Write($b, 0, $b.Length) }
function Req($cmd, $o) {
    $c = New-Object System.Net.Sockets.TcpClient($ServerHost, $Port); $s = $c.GetStream()
    Write-Line $s "$cmd|$(Enc $o)"; $r = Read-RawLine $s; $c.Close(); $r
}
function Upload($u, $conv, $name, [byte[]]$data) {
    $c = New-Object System.Net.Sockets.TcpClient($ServerHost, $Port); $s = $c.GetStream()
    Write-Line $s "FILE_UP|$(Enc ([ordered]@{Email=$u.Email; Password=$u.Password; ConversationId=$conv; FileName=$name; Size=$data.Length}))"
    if ((Read-RawLine $s) -eq 'READY') { $s.Write($data, 0, $data.Length); [void](Read-RawLine $s) }
    $c.Close()
}

$alice = [ordered]@{ FullName = 'Alice Nguyen'; Email = 'alice@demo.local'; Password = 'Demo123!'; Username = 'alice'; Nametag = '0001' }
$bob   = [ordered]@{ FullName = 'Bob Tran';     Email = 'bob@demo.local';   Password = 'Demo123!'; Username = 'bob';   Nametag = '0002' }
$carol = [ordered]@{ FullName = 'Carol Le';     Email = 'carol@demo.local'; Password = 'Demo123!'; Username = 'carol'; Nametag = '0003' }
foreach ($u in $alice, $bob, $carol) { Write-Host "REGISTER $($u.Username): $(Req 'REGISTER' $u)" }
foreach ($f in $bob, $carol) {
    [void](Req 'FRIEND_SEND' ([ordered]@{Email=$alice.Email; Password=$alice.Password; Username=$f.Username; Nametag=$f.Nametag}))
    [void](Req 'FRIEND_ACCEPT' ([ordered]@{Email=$f.Email; Password=$f.Password; RequesterEmail=$alice.Email}))
}
$conv = [int](Req 'GETCONV' ([ordered]@{Email=$alice.Email; Password=$alice.Password; OtherEmail=$bob.Email})).Substring(5)

function Chat($u, [string[]]$lines) {
    $c = New-Object System.Net.Sockets.TcpClient($ServerHost, $Port); $s = $c.GetStream()
    Write-Line $s "AUTH|$(Enc ([ordered]@{Email=$u.Email; Password=$u.Password}))"; [void](Read-RawLine $s)
    Write-Line $s "JOIN|$conv"; [void](Read-RawLine $s)
    foreach ($l in $lines) { Write-Line $s "MSG|$l"; Start-Sleep -Milliseconds 150 }
    Start-Sleep -Milliseconds 300; $c.Close()
}

Chat $alice @('Chào Bob! Mai nhóm mình họp đồ án NT106 lúc mấy giờ?', 'Mình gửi luôn tài liệu ôn tập nhé')
# Ảnh demo vẽ bằng System.Drawing.
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap 640, 400
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.Clear([System.Drawing.Color]::FromArgb(88, 101, 242))
$g.FillEllipse([System.Drawing.Brushes]::White, 220, 100, 200, 200)
$g.DrawString('NT106 demo', (New-Object System.Drawing.Font('Segoe UI', 28)), [System.Drawing.Brushes]::White, 20, 20)
$g.Dispose(); $ms = New-Object System.IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
Upload $alice $conv 'so-do-kien-truc.png' $ms.ToArray()
# PDF tối thiểu hợp lệ một trang.
$pdf = @"
%PDF-1.4
1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj
2 0 obj << /Type /Pages /Kids [3 0 R] /Count 1 >> endobj
3 0 obj << /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >> endobj
4 0 obj << /Length 66 >> stream
BT /F1 24 Tf 72 760 Td (Kien thuc on tap NT106 - Lap trinh mang) Tj ET
endstream endobj
5 0 obj << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> endobj
trailer << /Root 1 0 R >>
%%EOF
"@
Upload $alice $conv 'Kien thuc on tap NT106.pdf' ([Text.Encoding]::ASCII.GetBytes($pdf))
Chat $bob @('Ok cảm ơn nhé!', '9h sáng ở phòng B4.06 nha', 'Nhớ mang laptop để demo')
Write-Host "Xong. Đăng nhập alice@demo.local / bob@demo.local, mật khẩu Demo123!"
