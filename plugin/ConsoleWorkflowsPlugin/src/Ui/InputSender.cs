namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.Diagnostics;
    using System.Runtime.InteropServices;

    // Synthetic keystrokes, used only by the Write tools and only into a fixed list of writing apps.
    // The list is compiled in (config can't widen it). In particular it never includes terminals:
    // Ctrl+C in Windows Terminal would interrupt a Claude Code session, and typed text could land in
    // a Claude prompt.
    internal static class InputSender
    {
        private static readonly String[] WritingApps = { "WINWORD", "OUTLOOK", "olk", "ONENOTE", "POWERPNT", "notepad" };

        // Demo step keys and the dial: arrow keys only, into a slide deck or browser-based demo.
        private static readonly String[] PresentationApps = { "POWERPNT", "msedge", "chrome", "firefox" };

        public const UInt16 VK_LEFT = 0x25;
        public const UInt16 VK_RIGHT = 0x27;

        public static Boolean ForegroundIsPresentationApp() =>
            ForegroundProcess() is { } name && PresentationApps.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));

        // One arrow key press. Only Left/Right, only into a presentation app.
        public static Boolean StepPresentation(Boolean forward)
        {
            if (!ForegroundIsPresentationApp())
            {
                return false;
            }
            var vk = forward ? VK_RIGHT : VK_LEFT;
            Send(Key(vk, false), Key(vk, true));
            return true;
        }

        public static String ForegroundProcess()
        {
            try
            {
                GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
                return pid == 0 ? null : Process.GetProcessById((Int32)pid).ProcessName;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static Boolean ForegroundIsWritingApp() =>
            ForegroundProcess() is { } name && WritingApps.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));

        // Ctrl+C into the focused writing app, then wait for the clipboard to change.
        // Returns null when the foreground app isn't on the list or nothing was copied.
        public static async Task<String> CopySelectionAsync()
        {
            if (!ForegroundIsWritingApp())
            {
                return null;
            }
            var before = ClipboardText.GetClipboardSequenceNumber();
            Send(Key(VK_CONTROL, false), Key(VK_C, false), Key(VK_C, true), Key(VK_CONTROL, true));
            for (var i = 0; i < 40; i++)
            {
                await Task.Delay(25);
                if (ClipboardText.GetClipboardSequenceNumber() != before)
                {
                    await Task.Delay(30);               // let the app finish writing all formats
                    return ClipboardText.GetText();
                }
            }
            return null;                                // nothing selected
        }

        // Types text as Unicode characters (no clipboard involved). Writing apps only.
        public static Boolean Type(String text)
        {
            if (!ForegroundIsWritingApp() || String.IsNullOrEmpty(text) || text.Length > 200)
            {
                return false;
            }
            var inputs = new List<INPUT>();
            foreach (var ch in text)
            {
                inputs.Add(Unicode(ch, false));
                inputs.Add(Unicode(ch, true));
            }
            Send(inputs.ToArray());
            return true;
        }

        private const UInt16 VK_CONTROL = 0x11;
        private const UInt16 VK_C = 0x43;
        private const UInt32 INPUT_KEYBOARD = 1;
        private const UInt32 KEYEVENTF_KEYUP = 0x0002;
        private const UInt32 KEYEVENTF_UNICODE = 0x0004;

        private static INPUT Key(UInt16 vk, Boolean up) =>
            new() { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? KEYEVENTF_KEYUP : 0 } };

        private static INPUT Unicode(Char ch, Boolean up) =>
            new() { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0) } };

        private static void Send(params INPUT[] inputs) =>
            SendInput((UInt32)inputs.Length, inputs, Marshal.SizeOf<INPUT>());

        [DllImport("user32.dll", SetLastError = true)] private static extern UInt32 SendInput(UInt32 nInputs, INPUT[] pInputs, Int32 cbSize);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern UInt32 GetWindowThreadProcessId(IntPtr hWnd, out UInt32 processId);

        // INPUT is a union; on x64 the keyboard member sits at offset 8 and the struct is 40 bytes
        // (sized by MOUSEINPUT), which the explicit layout below reproduces.
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        private struct INPUT
        {
            [FieldOffset(0)] public UInt32 type;
            [FieldOffset(8)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public UInt16 wVk;
            public UInt16 wScan;
            public UInt32 dwFlags;
            public UInt32 time;
            public IntPtr dwExtraInfo;
        }
    }
}
