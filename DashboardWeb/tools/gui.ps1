param(
    [Parameter(Mandatory = $true)][string]$Action,
    [int]$X = 0,
    [int]$Y = 0,
    [string]$Out = "",
    [string]$Keys = ""
)

Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class DspGui {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, int data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    public const uint LEFTDOWN = 0x0002, LEFTUP = 0x0004;
}
"@

[DspGui]::SetProcessDPIAware() | Out-Null
Add-Type -AssemblyName System.Windows.Forms
$proc = Get-Process DSPGAME -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $proc) { Write-Error "DSPGAME not running"; exit 1 }
$hwnd = $proc.MainWindowHandle
if ($hwnd -eq [IntPtr]::Zero) { Write-Error "no main window"; exit 1 }

function Focus-Window {
    [DspGui]::ShowWindow($hwnd, 9) | Out-Null
    $tid = [DspGui]::GetWindowThreadProcessId($hwnd, [ref]$null)
    $cur = [DspGui]::GetCurrentThreadId()
    [DspGui]::AttachThreadInput($cur, $tid, $true) | Out-Null
    [DspGui]::SetForegroundWindow($hwnd) | Out-Null
    [DspGui]::AttachThreadInput($cur, $tid, $false) | Out-Null
    Start-Sleep -Milliseconds 350
}

switch ($Action) {
    "fullshot" {
        if (-not $Out) { Write-Error "fullshot needs -Out"; exit 1 }
        $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
        $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($b.X, $b.Y, 0, 0, (New-Object System.Drawing.Size $b.Width, $b.Height))
        $g.Dispose()
        $bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        "saved $Out $($b.Width)x$($b.Height) at $($b.X),$($b.Y)"
    }
    "rect" {
        $r = New-Object DspGui+RECT
        [DspGui]::GetWindowRect($hwnd, [ref]$r) | Out-Null
        "{0} {1} {2} {3}" -f $r.Left, $r.Top, ($r.Right - $r.Left), ($r.Bottom - $r.Top)
    }
    "focus" { Focus-Window; "focused" }
    "shot" {
        if (-not $Out) { Write-Error "shot needs -Out"; exit 1 }
        $r = New-Object DspGui+RECT
        [DspGui]::GetWindowRect($hwnd, [ref]$r) | Out-Null
        $w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
        $bmp = New-Object System.Drawing.Bitmap $w, $h
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size $w, $h))
        $g.Dispose()
        $bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        "saved $Out ${w}x${h}"
    }
    "click" {
        Focus-Window
        $r = New-Object DspGui+RECT
        [DspGui]::GetWindowRect($hwnd, [ref]$r) | Out-Null
        $ax = $r.Left + $X; $ay = $r.Top + $Y
        [DspGui]::SetCursorPos($ax, $ay) | Out-Null
        Start-Sleep -Milliseconds 120
        [DspGui]::mouse_event([DspGui]::LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 80
        [DspGui]::mouse_event([DspGui]::LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 250
        "clicked $X,$Y (screen $ax,$ay)"
    }
    "key" {
        Focus-Window
        Add-Type -AssemblyName System.Windows.Forms
        [System.Windows.Forms.SendKeys]::SendWait($Keys)
        Start-Sleep -Milliseconds 300
        "sent $Keys"
    }
    default { Write-Error "unknown action $Action"; exit 1 }
}
