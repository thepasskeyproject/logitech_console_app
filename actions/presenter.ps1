# Presenter mode for the Demo profile (key 1). Args are fixed in manifest.json, never from config:
#   presenter.ps1 on  [clone|extend|none]   notifications off, taskbar auto-hide, display layout
#   presenter.ps1 off [clone|extend|none]   restore notifications and taskbar
# Touches only per-user settings. Nothing here reaches the network.
param(
    [Parameter(Mandatory)][ValidateSet('on', 'off')][String]$Mode,
    [ValidateSet('clone', 'extend', 'none')][String]$Display = 'none'
)
$ErrorActionPreference = 'Stop'

Add-Type -Namespace CW -Name AppBar -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)]
public struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge; public RECT rc; public IntPtr lParam; }
[StructLayout(LayoutKind.Sequential)]
public struct RECT { public int left, top, right, bottom; }
[DllImport("shell32.dll")] public static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string name);
public static void SetAutoHide(bool on) {
    var d = new APPBARDATA();
    d.cbSize = Marshal.SizeOf(d);
    d.hWnd = FindWindow("Shell_TrayWnd", null);
    d.lParam = (IntPtr)(on ? 1 : 2);   // ABS_AUTOHIDE : ABS_ALWAYSONTOP
    SHAppBarMessage(10, ref d);        // ABM_SETSTATE
}
public static bool GetAutoHide() {
    var d = new APPBARDATA();
    d.cbSize = Marshal.SizeOf(d);
    return ((long)SHAppBarMessage(4, ref d) & 1) != 0;   // ABM_GETSTATE & ABS_AUTOHIDE
}
'@

# Windows' own "Notifications" switch (Settings > System > Notifications).
$notif = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\PushNotifications'

# The marker is the single record that presenter mode is on (the Console key reads it, so a plugin
# reload can't lose track). It also holds your settings from before, so "off" restores them
# instead of forcing notifications on and the taskbar visible.
$statusDir = Join-Path $env:USERPROFILE 'ConsoleActions\status'
$marker = Join-Path $statusDir 'presenter.json'
try {
    if ($Mode -eq 'on') {
        if (-not (Test-Path $marker)) {             # already on: keep the original "before" values
            $before = @{
                toastEnabled = [int](Get-ItemProperty -Path $notif -Name ToastEnabled -ErrorAction SilentlyContinue).ToastEnabled
                autoHide     = [CW.AppBar]::GetAutoHide()
            }
            if ($null -eq (Get-ItemProperty -Path $notif -Name ToastEnabled -ErrorAction SilentlyContinue)) { $before.toastEnabled = 1 }
            New-Item -ItemType Directory -Force -Path $statusDir | Out-Null
            ($before | ConvertTo-Json -Compress) | Set-Content -Path $marker -Encoding ascii
        }
        Set-ItemProperty -Path $notif -Name ToastEnabled -Type DWord -Value 0
        [CW.AppBar]::SetAutoHide($true)
    } else {
        $toast = 1; $hide = $false
        if (Test-Path $marker) {
            $saved = Get-Content $marker -Raw | ConvertFrom-Json
            if ($saved.toastEnabled -in 0, 1) { $toast = [int]$saved.toastEnabled }
            $hide = [bool]$saved.autoHide
        }
        Set-ItemProperty -Path $notif -Name ToastEnabled -Type DWord -Value $toast
        [CW.AppBar]::SetAutoHide($hide)
        Remove-Item $marker -ErrorAction SilentlyContinue
    }
    if ($Display -ne 'none') {
        Start-Process -FilePath "$env:WINDIR\System32\DisplaySwitch.exe" -ArgumentList "/$Display" -Wait
    }
} catch {
    Write-Output "REASON: $($_.Exception.GetType().Name)"
    exit 3
}
Write-Output "presenter $Mode (display: $Display)"
exit 0
