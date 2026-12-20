namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.Collections.Concurrent;
    using System.Globalization;
    using System.IO;

    // Write keys 1-3: Rewrite (active preset), Summarize, Bullets. Local Ollama only; the result goes
    // to the clipboard for review (paste it yourself with Ctrl+V). The Rewrite key shows the preset.
    public class WriteLlmCommand : PluginDynamicCommand
    {
        private readonly ConcurrentDictionary<String, (BitmapColor Color, String Line, DateTimeOffset Until)> _flash = new();
        private Boolean _subscribed;

        public WriteLlmCommand()
            : base()
        {
            this.DisplayName = "Write (local LLM)";
            this.GroupName = "Write";
            this.AddParameter("rewrite", "Rewrite selection (preset)", "Write");
            this.AddParameter("summarize", "Summarize selection", "Write");
            this.AddParameter("bullets", "Make bulleted list", "Write");
        }

        private WriteService Svc
        {
            get
            {
                var svc = (this.Plugin as ConsoleWorkflowsPlugin)?.Hub?.Write;
                if (svc != null && !this._subscribed)
                {
                    this._subscribed = true;
                    svc.Changed += () => this.ActionImageChanged();
                }
                return svc;
            }
        }

        protected override async void RunCommand(String actionParameter)
        {
            var svc = this.Svc;
            if (svc == null || actionParameter == null) return;
            WriteOutcome r;
            try
            {
                r = await svc.RunAsync(actionParameter);
            }
            catch (Exception ex)
            {
                PluginLog.Error($"Write tool failed: {ex.GetType().Name}");
                r = new WriteOutcome(false, "error");
            }

            var color = r.Ok ? KeyArt.Green : r.NeedsConfirm ? KeyArt.Amber : KeyArt.Red;
            var hold = r.NeedsConfirm ? TimeSpan.FromSeconds(5) : r.Ok ? TimeSpan.FromSeconds(8) : TimeSpan.FromSeconds(10);
            this._flash[actionParameter] = (color, r.Line, DateTimeOffset.Now + hold);
            this.ActionImageChanged(actionParameter);
            await Task.Delay(hold);
            this.ActionImageChanged(actionParameter);
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var svc = this.Svc;
            var title = actionParameter switch
            {
                "rewrite" => "Rewrite",
                "summarize" => "Summarize",
                "bullets" => "Bullets",
                _ => "?",
            };
            if (svc == null) return KeyArt.Render(imageSize, KeyArt.Grey, title, "starting");
            if (svc.Running == actionParameter) return KeyArt.Render(imageSize, KeyArt.Dark, title, "… local");
            if (this._flash.TryGetValue(actionParameter ?? "", out var f) && f.Until > DateTimeOffset.Now)
            {
                return KeyArt.Render(imageSize, f.Color, title, f.Line);
            }
            var sub = actionParameter == "rewrite" ? svc.Preset.Short : "local";
            return KeyArt.Render(imageSize, KeyArt.Dark, title, sub);
        }
    }

    // Dialpad dial: choose the Rewrite preset. Press resets to Tighten.
    public class WritePresetAdjustment : PluginDynamicAdjustment
    {
        private Boolean _subscribed;

        public WritePresetAdjustment()
            : base("Write preset", "Turn to pick the Rewrite preset; press to reset", "Write", hasReset: true, DeviceType.All)
        {
        }

        private WriteService Svc
        {
            get
            {
                var svc = (this.Plugin as ConsoleWorkflowsPlugin)?.Hub?.Write;
                if (svc != null && !this._subscribed)
                {
                    this._subscribed = true;
                    svc.Changed += () => this.AdjustmentValueChanged();
                }
                return svc;
            }
        }

        protected override void ApplyAdjustment(String actionParameter, Int32 diff)
        {
            this.Svc?.StepPreset(diff > 0 ? 1 : -1);    // one preset per detent, however fast you turn
            this.AdjustmentValueChanged();
        }

        protected override void RunCommand(String actionParameter)
        {
            this.Svc?.ResetPreset();
            this.AdjustmentValueChanged();
        }

        protected override String GetAdjustmentValue(String actionParameter) => this.Svc?.Preset.Name ?? "";
    }

    // Write key 7: word count of the selection (no LLM).
    public class WordCountCommand : PluginDynamicCommand
    {
        private String _line;
        private DateTimeOffset _until;

        public WordCountCommand()
            : base("Word count", "Counts the words in the selection (or the clipboard outside Word/Outlook)", "Write", DeviceType.All)
        {
        }

        protected override async void RunCommand(String actionParameter)
        {
            try
            {
                var (text, source) = await WriteService.GetSelectionAsync();
                var n = WriteService.WordCount(text);
                this._line = n == 0 ? "no text" : $"{n:N0} words";
                AuditLog.Write("write:word-count", "ok", detail: $"src={source} words={n}");
            }
            catch (Exception ex)
            {
                this._line = "error";
                AuditLog.Write("write:word-count", "error", detail: ex.GetType().Name);
            }
            this._until = DateTimeOffset.Now.AddSeconds(10);
            this.ActionImageChanged();
            await Task.Delay(TimeSpan.FromSeconds(10));
            this.ActionImageChanged();
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize) =>
            DateTimeOffset.Now < this._until
                ? KeyArt.Render(imageSize, KeyArt.Blue, "Words", this._line)
                : KeyArt.Render(imageSize, KeyArt.Dark, "Word", "count");
    }

    // Write key 8: type today's date (writing apps only; never into a terminal).
    public class InsertDateCommand : PluginDynamicCommand
    {
        private DateTimeOffset _refusedUntil;

        public InsertDateCommand()
            : base("Insert today's date", "Types today's date, e.g. December 19, 2026 (Word, Outlook, OneNote, PowerPoint, Notepad)", "Write", DeviceType.All)
        {
        }

        protected override void RunCommand(String actionParameter)
        {
            var text = DateTime.Now.ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));
            var ok = InputSender.Type(text);
            AuditLog.Write("write:insert-date", ok ? "ok" : "refused", detail: ok ? null : "foreground is not a writing app");
            if (!ok)
            {
                this._refusedUntil = DateTimeOffset.Now.AddSeconds(4);
                this.ActionImageChanged();
                _ = Task.Delay(TimeSpan.FromSeconds(4)).ContinueWith(_ => this.ActionImageChanged());
            }
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize) =>
            DateTimeOffset.Now < this._refusedUntil
                ? KeyArt.Render(imageSize, KeyArt.Grey, "Date", "Word only")
                : KeyArt.Render(imageSize, KeyArt.Dark, "Date", DateTime.Now.ToString("MMM d", CultureInfo.GetCultureInfo("en-US")));
    }

    // Write keys 4-6: open a template from %USERPROFILE%\ConsoleActions\templates\ named
    // sow.*, proposal.* or jobreq.* (.dotx/.docx/.md/.txt only: no macro formats, nothing executable).
    public class OpenTemplateCommand : PluginDynamicCommand
    {
        private static readonly String[] Extensions = { ".dotx", ".docx", ".md", ".txt" };
        private static readonly (String Id, String Label)[] Templates = { ("sow", "SOW"), ("proposal", "Proposal"), ("jobreq", "Job req") };

        public OpenTemplateCommand()
            : base()
        {
            this.DisplayName = "Open template";
            this.GroupName = "Write";
            foreach (var (id, label) in Templates)
            {
                this.AddParameter(id, $"Open {label} template", "Write");
            }
        }

        private static String TemplatesDir => Path.Combine(Paths.Root, "templates");

        private static String Find(String id)
        {
            if (!Templates.Any(t => t.Id == id) || !Directory.Exists(TemplatesDir)) return null;
            return Extensions.Select(ext => Path.Combine(TemplatesDir, id + ext)).FirstOrDefault(File.Exists);
        }

        protected override void RunCommand(String actionParameter)
        {
            var path = Find(actionParameter);
            if (path == null)
            {
                Directory.CreateDirectory(TemplatesDir);
                AuditLog.Write($"write:template:{actionParameter}", "missing");
                this.ActionImageChanged(actionParameter);
                return;
            }
            // Shell "open" on a document in a fixed folder with a fixed extension list. For .dotx,
            // Word's default verb creates a new document from the template.
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = path, UseShellExecute = true });
            AuditLog.Write($"write:template:{actionParameter}", "ok", detail: Path.GetFileName(path));
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var label = Templates.FirstOrDefault(t => t.Id == actionParameter).Label ?? "?";
            return Find(actionParameter) == null
                ? KeyArt.Render(imageSize, KeyArt.Grey, label, "add file")
                : KeyArt.Render(imageSize, KeyArt.Dark, label, "template");
        }
    }
}
