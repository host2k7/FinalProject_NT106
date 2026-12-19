# Test end-to-end tính năng gửi file. Cần server đang chạy.
# Chạy: powershell -ExecutionPolicy Bypass -File docs\e2e-file-test.ps1 [-ServerHost 127.0.0.1] [-UploadsDir <thư mục uploads của server>]
param([string]$ServerHost = '127.0.0.1', [int]$Port = 9999, [string]$UploadsDir = '')

$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fails = 0

function Check($ok, $msg) {
    if ($ok) { Write-Host "PASS  $msg" -ForegroundColor Green }
    else { Write-Host "FAIL  $msg" -ForegroundColor Red; $script:fails++ }
}
function Enc($o) { [Convert]::ToBase64String($utf8.GetBytes(($o | ConvertTo-Json -Compress))) }
function Read-RawLine($s) {
    $ms = New-Object System.IO.MemoryStream
    try { while (($b = $s.ReadByte()) -ne -1 -and $b -ne 10) { $ms.WriteByte([byte]$b) } }
    catch { return 'TIMEOUT' }
    $utf8.GetString($ms.ToArray()).TrimEnd("`r")
}
function Open-Conn { $c = New-Object System.Net.Sockets.TcpClient($ServerHost, $Port); $c.GetStream().ReadTimeout = 10000; $c }
function Write-Line($s, $text) { $b = $utf8.GetBytes("$text`n"); $s.Write($b, 0, $b.Length) }
function Req($cmd, $o) {
    $c = Open-Conn; $s = $c.GetStream()
    Write-Line $s "$cmd|$(Enc $o)"; $r = Read-RawLine $s; $c.Close(); $r
}
# Gán rồi trả biến để PowerShell 5.1 trả từng phần tử của mảng JSON (không phải cả mảng như một object).
function Decode($resp) { $o = $utf8.GetString([Convert]::FromBase64String($resp.Substring(5))) | ConvertFrom-Json; $o }
function Upload($u, $conv, $name, [byte[]]$data, [long]$declared = -1, [int]$sendOnly = -1) {
    if ($declared -lt 0) { $declared = $data.Length }
    $c = Open-Conn; $s = $c.GetStream()
    Write-Line $s "FILE_UP|$(Enc ([ordered]@{Email=$u.Email; Password=$u.Password; ConversationId=$conv; FileName=$name; Size=$declared}))"
    $r = Read-RawLine $s
    if ($r -ne 'READY') { $c.Close(); return $r }
    $n = if ($sendOnly -ge 0) { $sendOnly } else { $data.Length }
    $s.Write($data, 0, $n)
    if ($sendOnly -ge 0) { $c.Close(); return 'TRUNCATED' }
    $r = Read-RawLine $s; $c.Close(); $r
}
function Download($u, $fileId) {
    $c = Open-Conn; $s = $c.GetStream()
    Write-Line $s "FILE_GET|$(Enc ([ordered]@{Email=$u.Email; Password=$u.Password; FileId=$fileId}))"
    $r = Read-RawLine $s
    if (-not $r.StartsWith('OK|')) { $c.Close(); return @{ Line = $r } }
    $size = [long]$r.Substring(3); $buf = New-Object byte[] $size; $got = 0
    while ($got -lt $size) { $n = $s.Read($buf, $got, $size - $got); if ($n -eq 0) { break }; $got += $n }
    $c.Close(); @{ Line = $r; Data = $buf; Got = $got }
}

$id = Get-Random -Maximum 999999
$users = 'a','b','c' | ForEach-Object {
    [ordered]@{ FullName = "Test $_"; Email = "$_$id@test.local"; Password = 'Pass123!'; Username = "$_$id"; Nametag = "$id$_" }
}
$A, $B, $C = $users
# D: bạn của A nhưng chưa nhắn tin; username xếp chữ cái trước B để kiểm tra thứ tự theo tin mới nhất.
$D = [ordered]@{ FullName = 'Test d'; Email = "d$id@test.local"; Password = 'Pass123!'; Username = "aa$id"; Nametag = "$($id)d" }

foreach ($u in @($A, $B, $C, $D)) { Check ((Req 'REGISTER' $u) -eq 'OK|REGISTERED') "đăng ký $($u.Email)" }
foreach ($f in @($B, $D)) {
    Check ((Req 'FRIEND_SEND' ([ordered]@{Email=$A.Email; Password=$A.Password; Username=$f.Username; Nametag=$f.Nametag})) -eq 'OK|REQUEST_SENT') "A gửi lời mời cho $($f.Username)"
    Check ((Req 'FRIEND_ACCEPT' ([ordered]@{Email=$f.Email; Password=$f.Password; RequesterEmail=$A.Email})) -eq 'OK|ACCEPTED') "$($f.Username) đồng ý"
}
$convResp = Req 'GETCONV' ([ordered]@{Email=$A.Email; Password=$A.Password; OtherEmail=$B.Email})
Check ($convResp -like 'CONV|*') "A lấy conversation ($convResp)"
$conv = [int]$convResp.Substring(5)

function Open-Chat($u) {
    $c = Open-Conn; $s = $c.GetStream()
    Write-Line $s "AUTH|$(Enc ([ordered]@{Email=$u.Email; Password=$u.Password}))"
    Check ((Read-RawLine $s) -eq 'OK|AUTH') "$($u.Username) AUTH"
    @{ Client = $c; Stream = $s }
}
function Contacts($u) { @(Decode (Req 'CONTACTS' ([ordered]@{Email=$u.Email; Password=$u.Password}))) }
$timeRx = '\d{4}-\d\d-\d\dT[\d:.]+Z'

# A vào phòng để gửi tin; B chỉ AUTH, KHÔNG JOIN (đang ở cuộc trò chuyện khác) nhưng vẫn phải nhận tin để cập nhật danh sách.
$ach = Open-Chat $A
Write-Line $ach.Stream "JOIN|$conv"
Check ((Read-RawLine $ach.Stream) -eq 'OK|JOIN') 'A JOIN'
$bch = Open-Chat $B

Write-Line $ach.Stream 'MSG|xin chao a|b'
$push = Read-RawLine $bch.Stream
Check ($push -match "^MSG\|$conv\|$([regex]::Escape($A.Email))\|$timeRx\|xin chao a\|b$") "B (chưa JOIN) nhận MSG dạng mới, giữ nguyên '|' ($push)"

$data = New-Object byte[] 204800; (New-Object Random 7).NextBytes($data)
$up = Upload $A $conv '..\..\evil.txt' $data
Check ($up -like 'OK|FILE|*') "A upload 200 KB ($up)"
$fileId = if ($up -like 'OK|FILE|*') { $up.Substring(8) } else { 'none' }

$push = Read-RawLine $bch.Stream
Check ($push -match "^FILE\|$conv\|$([regex]::Escape($A.Email))\|$timeRx\|$fileId\|204800\|evil\.txt$") "B nhận FILE dạng mới, tên đã bỏ đường dẫn ($push)"

$bc1 = Contacts $B | Where-Object { $_.Email -eq $A.Email }
Check ($bc1.ConversationId -eq $conv -and $bc1.LastText -eq 'evil.txt' -and $bc1.LastIsFile -eq $true -and $bc1.LastSenderEmail -eq $A.Email -and $bc1.LastAt -and $bc1.UnreadCount -eq 2) "CONTACTS của B: tin cuối là file, 2 chưa đọc ($($bc1 | ConvertTo-Json -Compress))"
$bch.Client.Close()

# Chưa đọc phải còn qua kết nối mới (lưu DB), JOIN thì về 0.
$bch = Open-Chat $B
Check ((Contacts $B | Where-Object { $_.Email -eq $A.Email }).UnreadCount -eq 2) 'chưa đọc vẫn còn sau khi B kết nối lại'
Write-Line $bch.Stream "JOIN|$conv"
Check ((Read-RawLine $bch.Stream) -eq 'OK|JOIN') 'B JOIN'
Check ((Contacts $B | Where-Object { $_.Email -eq $A.Email }).UnreadCount -eq 0) 'JOIN xong thì chưa đọc = 0'
Write-Line $ach.Stream 'MSG|dang mo phong'
[void](Read-RawLine $bch.Stream)
Start-Sleep -Milliseconds 300
Check ((Contacts $B | Where-Object { $_.Email -eq $A.Email }).UnreadCount -eq 0) 'tin đến khi đang mở phòng tính là đã đọc'
$bch.Client.Close()

$ac = Contacts $A
Check ($ac.Count -eq 2 -and $ac[0].Email -eq $B.Email -and $ac[1].Email -eq $D.Email -and $null -eq $ac[1].ConversationId -and $ac[1].UnreadCount -eq 0) 'CONTACTS của A: cuộc trò chuyện có tin lên trước, bạn chưa nhắn xuống cuối'

$dl = Download $B $fileId
Check ($dl.Line -eq 'OK|204800' -and $dl.Got -eq 204800 -and [Convert]::ToBase64String($dl.Data) -eq [Convert]::ToBase64String($data)) 'B tải về đúng từng byte'
Check ((Download $C $fileId).Line -eq 'ERR|DENIED') 'C (người ngoài) bị từ chối tải'
Check ((Download $B 'khongtontai').Line -eq 'ERR|NOT_FOUND') 'fileId không tồn tại'
Check ((Upload $C $conv 'x.txt' $data) -eq 'ERR|DENIED') 'C không upload được vào phòng của A-B'
Check ((Upload $A $conv 'empty.txt' (New-Object byte[] 0)) -eq 'ERR|INVALID_SIZE') 'file rỗng bị từ chối'
Check ((Upload $A $conv 'big.bin' (New-Object byte[] 1) (50MB + 1)) -eq 'ERR|INVALID_SIZE') 'file > 50 MB bị từ chối trước khi gửi byte'
Check ((Upload $A $conv "x.txt`nMSG|$($B.Email)|tin gia" $data) -eq 'ERR|INVALID_INPUT') 'tên file chứa xuống dòng bị từ chối (chống chèn dòng MSG giả)'
Check ((Upload ([ordered]@{Email=$A.Email; Password='sai'}) $conv 'x.txt' $data) -eq 'ERR|INVALID_CREDENTIALS') 'sai mật khẩu'
[void](Upload $A $conv 'dangdo.bin' $data 1000 10)
Start-Sleep -Milliseconds 500

$hist = Decode (Req 'HISTORY' ([ordered]@{Email=$B.Email; Password=$B.Password; ConversationId=$conv}))
$files = @($hist | Where-Object { $_.FileId })
Check ($files.Count -eq 1 -and $files[0].FileId -eq $fileId -and $files[0].MessageText -eq 'evil.txt' -and $files[0].FileSize -eq 204800) "lịch sử có đúng 1 file (upload dở không được lưu)"
Check (@($hist | Where-Object { -not $_.SentAt }).Count -eq 0) 'mọi tin trong lịch sử có SentAt'

# Lịch sử chỉ trả 100 tin gần nhất, cũ -> mới.
1..105 | ForEach-Object { Write-Line $ach.Stream "MSG|m$_" }
Start-Sleep -Seconds 3
$hist = @(Decode (Req 'HISTORY' ([ordered]@{Email=$B.Email; Password=$B.Password; ConversationId=$conv})))
Check ($hist.Count -eq 100 -and $hist[99].MessageText -eq 'm105' -and $hist[0].MessageText -eq 'm6') "HISTORY trả 100 tin gần nhất theo thứ tự ($($hist.Count), cuối: $($hist[-1].MessageText))"
$ach.Client.Close()

if ($UploadsDir) {
    Check (Test-Path (Join-Path $UploadsDir $fileId)) 'file nằm trong uploads/<fileId>'
    Check (@(Get-ChildItem $UploadsDir -Filter '*.part').Count -eq 0) 'không còn file .part dở'
}

Write-Host ""
if ($script:fails -eq 0) { Write-Host 'TẤT CẢ PASS' -ForegroundColor Green; exit 0 }
Write-Host "$($script:fails) FAIL" -ForegroundColor Red; exit 1
