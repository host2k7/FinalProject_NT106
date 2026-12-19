# Mở client, tự đăng nhập bằng UI Automation, chụp màn hình Start và Main ra PNG.
# Chạy: powershell -ExecutionPolicy Bypass -File docs\ui-screenshot.ps1 -Exe <SampleChatApp.exe> -Email alice@demo.local -Password Demo123! -OutDir <thư mục>
#       [-Contact bob] (bấm vào cuộc trò chuyện này trước khi chụp) [-Keep] (không tắt app sau khi chụp)
#       [-Then <script.ps1>] (chạy script đó khi app đang mở, rồi chụp thêm main-after.png — vd người khác gửi tin)
param([string]$Exe, [string]$Email, [string]$Password, [string]$OutDir, [string]$Contact = '', [switch]$Keep,
      [string]$Then = '', [int]$Width = 1180, [int]$Height = 760)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Win {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
}
'@
$A = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
function Find-Window($procId, $automationId, $timeoutSec = 15) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        $cond = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $procId)
        foreach ($w in $A::RootElement.FindAll($TS::Children, $cond)) {
            if (-not $automationId -or $w.Current.AutomationId -eq $automationId) { return $w }
        }
        Start-Sleep -Milliseconds 300
    }
    throw "Không thấy cửa sổ $automationId"
}
function Find-ById($root, $id) {
    $root.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, $id)))
}
function Snap($win, $path) {
    $h = [IntPtr]$win.Current.NativeWindowHandle
    [Win]::MoveWindow($h, 40, 40, $Width, $Height, $true) | Out-Null
    [Win]::SetForegroundWindow($h) | Out-Null
    Start-Sleep -Milliseconds 900
    $r = $win.Current.BoundingRectangle
    $bmp = New-Object System.Drawing.Bitmap ([int]$r.Width), ([int]$r.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $dc = $g.GetHdc(); [Win]::PrintWindow($h, $dc, 2) | Out-Null; $g.ReleaseHdc($dc); $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    Write-Host "Đã chụp $path"
}
function Close-MessageBoxes($procId) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $procId)
    foreach ($w in $A::RootElement.FindAll($TS::Children, $cond)) {
        if ($w.Current.ClassName -eq '#32770') {
            $ok = $w.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, 'OK')))
            if ($ok) { $ok.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
        }
    }
}

New-Item -ItemType Directory -Force $OutDir | Out-Null
$p = Start-Process $Exe -PassThru
try {
    $start = Find-Window $p.Id 'Start'
    Snap $start (Join-Path $OutDir 'start.png')
    (Find-ById $start 'emailtxtbox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Email)
    $pass = Find-ById $start 'passtxtbox'
    $pass.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Password)
    # Không dùng InvokePattern: hộp "Login Successfully!" là modal, làm lời gọi UIA treo.
    # Enter = AcceptButton (Đăng nhập), Enter lần 2 đóng hộp thông báo.
    [Win]::SetForegroundWindow([IntPtr]$start.Current.NativeWindowHandle) | Out-Null
    $pass.SetFocus()
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Start-Sleep -Seconds 2
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
    $main = Find-Window $p.Id 'Main'
    Start-Sleep -Seconds 2
    if ($Contact) {
        $item = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $Contact)))
        if ($item) { $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Seconds 3 }
        else { Write-Host "Không thấy cuộc trò chuyện '$Contact'" }
    }
    Snap $main (Join-Path $OutDir 'main.png')
    if ($Then) {
        & powershell -ExecutionPolicy Bypass -File $Then | Out-Host
        Start-Sleep -Seconds 2
        Snap $main (Join-Path $OutDir 'main-after.png')
    }
}
finally {
    if (-not $Keep) { Stop-Process -Id $p.Id -ErrorAction SilentlyContinue }
}
