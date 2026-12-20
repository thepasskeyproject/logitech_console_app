namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.Runtime.InteropServices;

    // Plain-text clipboard access through Win32 (the plugin has no UI framework).
    // Text this plugin writes is marked so Windows keeps it out of clipboard history (Win+V) and out
    // of cloud clipboard sync: LLM output and selections never leave the machine through the clipboard.
    internal static class ClipboardText
    {
        private const UInt32 CF_UNICODETEXT = 13;
        private const UInt32 GMEM_MOVEABLE = 0x0002;
        private static readonly IntPtr HWND_MESSAGE = new(-3);

        [DllImport("user32.dll", SetLastError = true)] private static extern Boolean OpenClipboard(IntPtr hWndNewOwner);
        [DllImport("user32.dll", SetLastError = true)] private static extern Boolean CloseClipboard();
        [DllImport("user32.dll", SetLastError = true)] private static extern Boolean EmptyClipboard();
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetClipboardData(UInt32 uFormat);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(UInt32 uFormat, IntPtr hMem);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern UInt32 RegisterClipboardFormat(String lpszFormat);
        [DllImport("user32.dll")] public static extern UInt32 GetClipboardSequenceNumber();
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowEx(UInt32 exStyle, String className, String windowName, UInt32 style, Int32 x, Int32 y, Int32 w, Int32 h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(UInt32 uFlags, UIntPtr dwBytes);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr hMem);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern Boolean GlobalUnlock(IntPtr hMem);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalFree(IntPtr hMem);

        [DllImport("user32.dll", SetLastError = true)] private static extern Boolean DestroyWindow(IntPtr hWnd);

        private static readonly Object Gate = new();

        private static Boolean Open(IntPtr owner)
        {
            for (var i = 0; i < 20; i++)
            {
                if (OpenClipboard(owner)) return true;
                Thread.Sleep(25);                       // another app has it open; retry briefly
            }
            return false;
        }

        public static String GetText()
        {
            lock (Gate)
            {
                if (!Open(IntPtr.Zero)) return null;
                try
                {
                    var h = GetClipboardData(CF_UNICODETEXT);
                    if (h == IntPtr.Zero) return null;
                    var p = GlobalLock(h);
                    try { return p == IntPtr.Zero ? null : Marshal.PtrToStringUni(p); }
                    finally { GlobalUnlock(h); }
                }
                finally { CloseClipboard(); }
            }
        }

        public static Boolean SetText(String text)
        {
            lock (Gate)
            {
                // EmptyClipboard needs a real owner window or SetClipboardData fails. A message-only window
                // works; create and destroy it on this thread (windows die with their thread). The data is
                // set directly (not delay-rendered), so it stays on the clipboard after the window is gone.
                var owner = CreateWindowEx(0, "STATIC", "ConsoleWorkflowsClipboard", 0, 0, 0, 0, 0, HWND_MESSAGE, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (owner == IntPtr.Zero) return false;
                if (!Open(owner)) { DestroyWindow(owner); return false; }
                try
                {
                    EmptyClipboard();
                    if (!SetData(CF_UNICODETEXT, System.Text.Encoding.Unicode.GetBytes(text + "\0"))) return false;
                    // Windows honours these: DWORD 0 = not in clipboard history, not uploaded to cloud clipboard.
                    var zero = BitConverter.GetBytes(0);
                    SetData(RegisterClipboardFormat("CanIncludeInClipboardHistory"), zero);
                    SetData(RegisterClipboardFormat("CanUploadToCloudClipboard"), zero);
                    return true;
                }
                finally
                {
                    CloseClipboard();
                    DestroyWindow(owner);
                }
            }
        }

        private static Boolean SetData(UInt32 format, Byte[] bytes)
        {
            var h = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes.Length);
            if (h == IntPtr.Zero) return false;
            var p = GlobalLock(h);
            Marshal.Copy(bytes, 0, p, bytes.Length);
            GlobalUnlock(h);
            if (SetClipboardData(format, h) == IntPtr.Zero)
            {
                GlobalFree(h);                          // ownership only passes on success
                return false;
            }
            return true;
        }
    }
}
