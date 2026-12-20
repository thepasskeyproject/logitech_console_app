namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // One visual language for every key: a solid status color, a short title, an optional second line.
    // Colors carry the same meaning on every page (matches the Push page spec):
    //   Green = good / in sync, Amber = needs you / uncommitted, Blue = ready / your turn,
    //   Red = broken or blocked, Grey = unavailable or not configured, Dark = neutral / working.
    internal static class KeyArt
    {
        public static readonly BitmapColor Green = new(0x1E, 0x8E, 0x3E);
        public static readonly BitmapColor Amber = new(0xE3, 0x74, 0x00);
        public static readonly BitmapColor Blue = new(0x1A, 0x73, 0xE8);
        public static readonly BitmapColor Red = new(0xC5, 0x22, 0x1F);
        public static readonly BitmapColor Grey = new(0x5F, 0x63, 0x68);
        public static readonly BitmapColor Dark = new(0x20, 0x21, 0x24);

        public static BitmapColor For(Health h) => h switch
        {
            Health.Good => Green,
            Health.Bad => Red,
            _ => Grey,
        };

        public static BitmapImage Render(PluginImageSize size, BitmapColor background, String title, String subtitle = null)
        {
            using var b = new BitmapBuilder(size);
            b.Clear(background);
            var text = String.IsNullOrEmpty(subtitle) ? title : $"{title}\n{subtitle}";
            b.DrawText(text, BitmapColor.White);
            return b.ToImage();
        }

        // Keys are small: keep each line short enough to stay legible.
        public static String Fit(String s, Int32 max = 12) =>
            String.IsNullOrEmpty(s) || s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}
