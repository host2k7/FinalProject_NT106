# Test end-to-end chia sẻ màn hình trong nhóm. Cần server đang chạy và đã chạy docs\seed-demo.ps1.
# Chạy: powershell -ExecutionPolicy Bypass -File docs\e2e-screen-test.ps1 [-ServerHost 127.0.0.1]
param([string]$ServerHost = '127.0.0.1', [int]$Port = 9999)

$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fails = 0
$pw = 'Demo123!'
$alice = 'alice@demo.local'; $bob = 'bob@demo.local'; $carol = 'carol@demo.local'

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
function Write-Line($s, $text) { $b = $utf8.GetBytes("$text`n"); $s.Write($b, 0, $b.Length) }
function Open-Conn { $c = New-Object System.Net.Sockets.TcpClient($ServerHost, $Port); $c.GetStream().ReadTimeout = 5000; $c }
function Req($cmd, $o) { $c = Open-Conn; $s = $c.GetStream(); Write-Line $s "$cmd|$(Enc $o)"; $r = Read-RawLine $s; $c.Close(); $r }

# Kết nối chat để nhận dòng SCREEN_ON / SCREEN_OFF.
function Open-Chat($email) {
    $c = Open-Conn; $s = $c.GetStream()
    Write-Line $s "AUTH|$(Enc ([ordered]@{ Email = $email; Password = $pw }))"
    [void](Read-RawLine $s); @{ C = $c; S = $s }
}
function Wait-Line($chat, $prefix) {
    for ($i = 0; $i -lt 30; $i++) { $l = Read-RawLine $chat.S; if ($l -like "$prefix*") { return $l }; if ($l -eq 'TIMEOUT') { return $null } }
    $null
}
# Kết nối SCREEN: trả về kết nối + dòng phản hồi đầu tiên.
function Open-Screen($email, $password, $conv, $role) {
    $c = Open-Conn; $s = $c.GetStream()
    Write-Line $s "SCREEN|$(Enc ([ordered]@{ Email = $email; Password = $password; ConversationId = $conv; Role = $role }))"
    @{ C = $c; S = $s; R = (Read-RawLine $s) }
}
function Send-Frame($s, [byte[]]$data) { $s.Write([BitConverter]::GetBytes([int]$data.Length), 0, 4); $s.Write($data, 0, $data.Length); $s.Flush() }
function Read-Exactly($s, $n) {
    $buf = New-Object byte[] $n; $off = 0
    while ($off -lt $n) { $r = $s.Read($buf, $off, $n - $off); if ($r -le 0) { return $null }; $off += $r }
    , $buf
}
function Read-Frame($s) {
    try { $h = Read-Exactly $s 4; if ($null -eq $h) { return 'EOF' }; , (Read-Exactly $s ([BitConverter]::ToInt32($h, 0))) }
    catch { 'TIMEOUT' }
}
function Same([byte[]]$a, [byte[]]$b) { $a.Length -eq $b.Length -and (Compare-Object $a $b -SyncWindow 0).Count -eq 0 }

$r = Req 'GROUP_CREATE' ([ordered]@{ Email = $alice; Password = $pw; Title = "Nhom test man hinh $(Get-Random)"; MemberEmails = @($bob, $carol) })
Check ($r -like 'CONV|*') "alice tạo nhóm với bob + carol ($r)"
$group = [int]$r.Split('|')[1]
$direct = [int](Req 'GETCONV' ([ordered]@{ Email = $alice; Password = $pw; OtherEmail = $bob })).Substring(5)

$bobChat = Open-Chat $bob

$v = Open-Screen $bob $pw $group 'view'; Check ($v.R -eq 'ERR|NO_SHARE') "bob xem khi chưa ai chia sẻ: $($v.R)"; $v.C.Close()
$v = Open-Screen $alice 'sai-mat-khau' $group 'share'; Check ($v.R -eq 'ERR|DENIED') "sai mật khẩu bị từ chối: $($v.R)"; $v.C.Close()
$v = Open-Screen $carol $pw $direct 'view'; Check ($v.R -eq 'ERR|DENIED') "carol không xem được chat riêng alice-bob: $($v.R)"; $v.C.Close()

$share = Open-Screen $alice $pw $group 'share'
Check ($share.R -eq 'OK') "alice bắt đầu chia sẻ: $($share.R)"
$on = Wait-Line $bobChat 'SCREEN_ON'
Check ($on -eq "SCREEN_ON|$group|$alice") "bob được báo: $on"

$busy = Open-Screen $carol $pw $group 'share'
Check ($busy.R -eq "ERR|BUSY|$alice") "carol không chia sẻ chồng được: $($busy.R)"; $busy.C.Close()

$bobView = Open-Screen $bob $pw $group 'view'; $carolView = Open-Screen $carol $pw $group 'view'
Check ($bobView.R -eq "OK|$alice" -and $carolView.R -eq "OK|$alice") "bob + carol vào xem: $($bobView.R), $($carolView.R)"
Start-Sleep -Milliseconds 200

$frames = @(, [byte[]](1..50)) + @(, [byte[]](51..250)) + @(, [byte[]]((1..300000) | ForEach-Object { $_ % 251 }))
foreach ($f in $frames) { Send-Frame $share.S $f; Start-Sleep -Milliseconds 300 }
foreach ($viewer in @(@('bob', $bobView), @('carol', $carolView))) {
    $got = @(); for ($i = 0; $i -lt 3; $i++) { $x = Read-Frame $viewer[1].S; if ($x -is [byte[]]) { $got += , $x } else { break } }
    Check ($got.Count -ge 1 -and (Same $got[-1] $frames[-1])) "$($viewer[0]) nhận khung cuối (300 KB) nguyên vẹn, $($got.Count) khung"
}

$share.C.Close()
$end = Read-Frame $bobView.S
Check ($end -eq 'EOF') "alice dừng: kết nối xem của bob tự đóng ($end)"
$off = Wait-Line $bobChat 'SCREEN_OFF'
Check ($off -eq "SCREEN_OFF|$group|$alice") "bob được báo dừng: $off"
$hist = Wait-Line $bobChat "MSG|$group|$alice|"
Check ($hist -like "*|Đã chia sẻ màn hình (*).") "bob nhận tin lịch sử chia sẻ: $hist"
$h = Req 'HISTORY' ([ordered]@{ Email = $carol; Password = $pw; ConversationId = $group })
$msgs = $utf8.GetString([Convert]::FromBase64String($h.Substring(5))) | ConvertFrom-Json
Check (@($msgs | Where-Object { $_.MessageText -like 'Đã chia sẻ màn hình (*' }).Count -eq 1) "lịch sử nhóm có đúng 1 dòng 'Đã chia sẻ màn hình'"
$bobView.C.Close(); $carolView.C.Close()

$again = Open-Screen $bob $pw $group 'share'
Check ($again.R -eq 'OK') "sau khi alice dừng, bob chia sẻ được: $($again.R)"
$again.C.Close(); $bobChat.C.Close()

if ($script:fails -eq 0) { Write-Host 'TẤT CẢ PASS' -ForegroundColor Green } else { Write-Host "$($script:fails) FAIL" -ForegroundColor Red; exit 1 }
