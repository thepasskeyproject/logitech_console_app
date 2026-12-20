namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.IO;
    using System.Text.RegularExpressions;

    internal sealed record WriteOutcome(Boolean Ok, String Line, Boolean NeedsConfirm = false);

    // Write tools: selection -> local Ollama -> clipboard (for you to review and paste).
    //   * Text goes only to Ollama on loopback; nothing is logged but lengths, preset and model.
    //   * The result is never pasted or executed, and never enters clipboard history or cloud sync.
    //   * One job at a time. If loading the model could evict another model from the GPU, the first
    //     press only arms the key ("load? GPU") and a second press within 5 s confirms.
    internal sealed class WriteService
    {
        public const Int32 MaxChars = 20000;
        private static readonly TimeSpan ArmWindow = TimeSpan.FromSeconds(5);
        private static readonly String PresetFile = Path.Combine(Paths.Root, "status", "write-preset.txt");

        private readonly StatusHub _hub;
        private readonly SemaphoreSlim _busy = new(1, 1);
        private readonly Dictionary<String, DateTimeOffset> _armed = new();
        private Int32 _preset;

        public event Action Changed;

        public String Running { get; private set; }

        public WriteService(StatusHub hub)
        {
            this._hub = hub;
            try
            {
                var saved = File.Exists(PresetFile) ? File.ReadAllText(PresetFile).Trim() : null;
                var idx = Array.FindIndex(Presets.Rewrite, p => p.Name == saved);
                this._preset = idx >= 0 ? idx : 0;
            }
            catch (Exception)
            {
                this._preset = 0;
            }
        }

        public Presets.Preset Preset => Presets.Rewrite[this._preset];

        public void StepPreset(Int32 diff)
        {
            var n = Presets.Rewrite.Length;
            this._preset = (((this._preset + diff) % n) + n) % n;
            this.SavePreset();
            this.Changed?.Invoke();
        }

        public void ResetPreset()
        {
            this._preset = 0;
            this.SavePreset();
            this.Changed?.Invoke();
        }

        private void SavePreset()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PresetFile));
                File.WriteAllText(PresetFile, this.Preset.Name);
            }
            catch (Exception)
            {
                // Preset still works for this session.
            }
        }

        public Boolean IsArmed(String tool) => this._armed.TryGetValue(tool, out var until) && until > DateTimeOffset.Now;

        // tool: rewrite | summarize | bullets
        public async Task<WriteOutcome> RunAsync(String tool)
        {
            var preset = tool switch
            {
                "rewrite" => this.Preset,
                "summarize" => Presets.Summarize,
                "bullets" => Presets.Bullets,
                _ => null,
            };
            if (preset == null) return new WriteOutcome(false, "unknown");

            if (!await this._busy.WaitAsync(0))
            {
                AuditLog.Write($"write:{tool}", "ignored", detail: "another write tool is running");
                return new WriteOutcome(false, "busy");
            }

            var cfg = this._hub.Config;
            var model = cfg.WriteModel;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                // GPU check before touching the selection.
                IReadOnlyList<OllamaClient.LoadedModel> loaded;
                try
                {
                    loaded = await OllamaClient.LoadedAsync(cfg.OllamaUrl);
                }
                catch (Exception)
                {
                    AuditLog.Write($"write:{tool}", "failed", detail: "ollama unreachable");
                    return new WriteOutcome(false, "LLM down");
                }
                if (ModelPolicy.NeedsLoadConfirm(model, loaded) && !this.IsArmed(tool))
                {
                    this._armed[tool] = DateTimeOffset.Now + ArmWindow;
                    AuditLog.Write($"write:{tool}", "armed", detail: $"model={model} not loaded; another model is in VRAM");
                    return new WriteOutcome(false, "load? GPU", NeedsConfirm: true);
                }
                this._armed.Remove(tool);

                var (text, source) = await GetSelectionAsync();
                if (String.IsNullOrWhiteSpace(text))
                {
                    AuditLog.Write($"write:{tool}", "refused", detail: "no text selected or copied");
                    return new WriteOutcome(false, "no text");
                }
                if (text.Length > MaxChars)
                {
                    AuditLog.Write($"write:{tool}", "refused", detail: $"too long ({text.Length} chars)");
                    return new WriteOutcome(false, "too long");
                }

                this.Running = tool;
                this.Changed?.Invoke();

                var result = await OllamaClient.ChatAsync(cfg.OllamaUrl, model, Presets.SystemPrompt(preset), text);
                if (String.IsNullOrWhiteSpace(result))
                {
                    AuditLog.Write($"write:{tool}", "failed", null, sw.ElapsedMilliseconds, $"empty reply model={model}");
                    return new WriteOutcome(false, "empty");
                }
                if (!ClipboardText.SetText(result))
                {
                    AuditLog.Write($"write:{tool}", "failed", null, sw.ElapsedMilliseconds, "clipboard busy");
                    return new WriteOutcome(false, "clipboard");
                }

                // Lengths only: never the text itself.
                AuditLog.Write($"write:{tool}", "ok", null, sw.ElapsedMilliseconds,
                    $"preset={preset.Name} model={model} src={source} in={text.Length}ch out={result.Length}ch");
                return new WriteOutcome(true, $"✓ {WordCount(result)} words");
            }
            catch (Exception ex)
            {
                AuditLog.Write($"write:{tool}", "error", null, sw.ElapsedMilliseconds, ex.GetType().Name);
                return new WriteOutcome(false, ex is TaskCanceledException ? "timeout" : "LLM error");
            }
            finally
            {
                this.Running = null;
                this._busy.Release();
                this.Changed?.Invoke();
            }
        }

        // In a writing app: copy the selection. Anywhere else: use what you already copied.
        public static async Task<(String Text, String Source)> GetSelectionAsync()
        {
            if (InputSender.ForegroundIsWritingApp())
            {
                return (await InputSender.CopySelectionAsync(), "selection");
            }
            return (ClipboardText.GetText(), "clipboard");
        }

        public static Int32 WordCount(String text) =>
            String.IsNullOrWhiteSpace(text) ? 0 : Regex.Matches(text, @"\S+").Count;
    }
}
