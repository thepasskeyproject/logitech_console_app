namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.Globalization;
    using System.IO;

    // Rewrite (active preset) / Summarize / Bullets: selection -> local Ollama -> clipboard for review.
    internal sealed class WriteLlmKey : Key
    {
        private readonly String _tool;
        private Boolean _subscribed;

        public WriteLlmKey(String tool, String title) : base($"write.{tool}", title)
        {
            this._tool = tool;
        }

        private void Subscribe(StatusHub hub)
        {
            if (this._subscribed) return;
            this._subscribed = true;
            hub.Write.Changed += this.Redraw;
        }

        public override async void Press(StatusHub hub)
        {
            this.Subscribe(hub);
            WriteOutcome r;
            try
            {
                r = await hub.Write.RunAsync(this._tool);
            }
            catch (Exception ex)
            {
                PluginLog.Error($"Write tool failed: {ex.GetType().Name}");
                r = new WriteOutcome(false, "error");
            }
            var color = r.Ok ? KeyArt.Green : r.NeedsConfirm ? KeyArt.Amber : KeyArt.Red;
            this.Flash(color, r.Line, r.NeedsConfirm ? 5 : r.Ok ? 8 : 10);
        }

        public override BitmapImage Draw(StatusHub hub, PluginImageSize size)
        {
            this.Subscribe(hub);
            if (hub.Write.Running == this._tool) return KeyArt.Render(size, KeyArt.Dark, this.Title, "… local");
            if (this.TryDrawFlash(size, out var img)) return img;
            return KeyArt.Render(size, KeyArt.Dark, this.Title, this._tool == "rewrite" ? hub.Write.Preset.Short : "local");
        }
    }

    // Opens %USERPROFILE%\ConsoleActions\templates\<id>.(dotx|docx|md|txt): no macro formats, nothing executable.
    internal sealed class TemplateKey : Key
    {
        private static readonly String[] Extensions = { ".dotx", ".docx", ".md", ".txt" };
        private readonly String _name;

        public TemplateKey(String name, String title) : base($"write.tpl.{name}", title)
        {
            this._name = name;
        }

        private static String Dir => Path.Combine(Paths.Root, "templates");

        private String Find() =>
            Directory.Exists(Dir) ? Extensions.Select(ext => Path.Combine(Dir, this._name + ext)).FirstOrDefault(File.Exists) : null;

        public override void Press(StatusHub hub)
        {
            var path = this.Find();
            if (path == null)
            {
                Directory.CreateDirectory(Dir);
                AuditLog.Write($"write:template:{this._name}", "missing");
                this.Redraw();
                return;
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = path, UseShellExecute = true });
            AuditLog.Write($"write:template:{this._name}", "ok", detail: Path.GetFileName(path));
        }

        public override BitmapImage Draw(StatusHub hub, PluginImageSize size) =>
            this.Find() == null
                ? KeyArt.Render(size, KeyArt.Grey, this.Title, "add file")
                : KeyArt.Render(size, KeyArt.Dark, this.Title, "template");
    }

    // Word count of the selection (or the clipboard outside writing apps). No LLM.
    internal sealed class WordCountKey : Key
    {
        public WordCountKey() : base("write.words", "Words") { }

        public override async void Press(StatusHub hub)
        {
            try
            {
                var (text, source) = await WriteService.GetSelectionAsync();
                var n = WriteService.WordCount(text);
                AuditLog.Write("write:word-count", "ok", detail: $"src={source} words={n}");
                this.Flash(KeyArt.Blue, n == 0 ? "no text" : $"{n:N0} words", 10);
            }
            catch (Exception ex)
            {
                AuditLog.Write("write:word-count", "error", detail: ex.GetType().Name);
                this.Flash(KeyArt.Red, "error", 10);
            }
        }

        public override BitmapImage Draw(StatusHub hub, PluginImageSize size) =>
            this.TryDrawFlash(size, out var img) ? img : KeyArt.Render(size, KeyArt.Dark, "Word", "count");
    }

    // Types today's date into a writing app (never a terminal).
    internal sealed class InsertDateKey : Key
    {
        public InsertDateKey() : base("write.date", "Date") { }

        public override void Press(StatusHub hub)
        {
            var text = DateTime.Now.ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));
            var ok = InputSender.Type(text);
            AuditLog.Write("write:insert-date", ok ? "ok" : "refused", detail: ok ? null : "foreground is not a writing app");
            if (!ok) this.Flash(KeyArt.Grey, "Word only", 4);
        }

        public override BitmapImage Draw(StatusHub hub, PluginImageSize size) =>
            this.TryDrawFlash(size, out var img)
                ? img
                : KeyArt.Render(size, KeyArt.Dark, "Date", DateTime.Now.ToString("MMM d", CultureInfo.GetCultureInfo("en-US")));
    }
}
