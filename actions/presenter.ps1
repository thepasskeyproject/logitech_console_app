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
'@

# Windows' own "Notifications" switch (Settings > System > Notifications).
$notif = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\PushNotifications'
try {
    Set-ItemProperty -Path $notif -Name ToastEnabled -Type DWord -Value ([int]($Mode -eq 'off'))
    [CW.AppBar]::SetAutoHide($Mode -eq 'on')
    if ($Display -ne 'none') {
        Start-Process -FilePath "$env:WINDIR\System32\DisplaySwitch.exe" -ArgumentList "/$Display" -Wait
    }
} catch {
    Write-Output "REASON: $($_.Exception.GetType().Name)"
    exit 3
}
Write-Output "presenter $Mode (display: $Display)"
exit 0
