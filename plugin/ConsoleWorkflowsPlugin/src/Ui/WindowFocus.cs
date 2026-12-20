namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.Diagnostics;
    using System.Runtime.InteropServices;

    // Brings a window to the front. It never sends keystrokes or input of any kind, so focusing the
    // terminal of a waiting Claude Code session cannot answer or approve its prompt.
    internal static class WindowFocus
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern UInt32 GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);
        [DllImport("user32.dll")] private static extern Boolean AttachThreadInput(UInt32 idAttach, UInt32 idAttachTo, Boolean attach);
        [DllImport("user32.dll")] private static extern Boolean SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern Boolean BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern Boolean ShowWindow(IntPtr hWnd, Int32 cmd);
        [DllImport("user32.dll")] private static extern Boolean IsIconic(IntPtr hWnd);
        [DllImport("kernel32.dll")] private static extern UInt32 GetCurrentThreadId();

        private const Int32 SW_RESTORE = 9;

        // Your Claude Code sessions run in WSL tabs of Windows Terminal.
        public static Boolean FocusTerminal() => Focus("WindowsTerminal");

        public static Boolean Focus(String processName)
        {
            var proc = Process.GetProcessesByName(processName).FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
            if (proc == null)
            {
                return false;
            }

            var target = proc.MainWindowHandle;
            if (IsIconic(target))
            {
                ShowWindow(target, SW_RESTORE);
            }

            // Windows only lets the foreground thread hand over focus; borrow its input queue briefly.
            var fgThread = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
            var me = GetCurrentThreadId();
            var attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
            try
            {
                BringWindowToTop(target);
                return SetForegroundWindow(target);
            }
            finally
            {
                if (attached)
                {
                    AttachThreadInput(me, fgThread, false);
                }
            }
        }
    }
}
