namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.Collections.Concurrent;

    // Demo keys backed by manifest actions with fixed ids. A key whose id isn't in the manifest shows
    // grey "not set up" and does nothing. Keys that reset state or start a scenario need a LONG press:
    // a short press only shows "hold". If the device never sends long-press events, those keys can't
    // fire at all (fail closed).
    public class DemoCommand : PluginDynamicCommand
    {
        private sealed record Key(String Id, String Title, Boolean NeedsHold, String Param);

        private static readonly Key[] Keys =
        {
            new("demo-stack", "Demo stack", false, null),
            new("demo-reset", "Reset demo", true, null),
            new("scenario-ssh", "SSH lab", true, "lab-target"),
            new("demo-stop", "Stop + clean", false, null),
        };

        private readonly ConcurrentDictionary<String, (BitmapColor Color, String Line, DateTimeOffset Until)> _flash = new();
        private readonly ConcurrentDictionary<String, Boolean> _running = new();

        public DemoCommand()
            : base()
        {
            this.DisplayName = "Demo action";
            this.GroupName = "Demo";
            foreach (var k in Keys)
            {
                this.AddParameter(k.Id, k.NeedsHold ? $"{k.Title} (long press)" : k.Title, "Demo");
            }
        }

        private StatusHub Hub => (this.Plugin as ConsoleWorkflowsPlugin)?.Hub;

        private static Key Find(String id) => Keys.FirstOrDefault(k => k.Id == id);

        private static Boolean InManifest(String id) => ScriptRunner.LoadManifest(out _).Any(a => a.Id == id);

        // Short press. Never runs a hold-to-confirm action.
        protected override void RunCommand(String actionParameter)
        {
            var key = Find(actionParameter);
            if (key == null) return;
            if (key.NeedsHold)
            {
                AuditLog.Write($"demo:{key.Id}", "ignored", detail: "short press on a long-press key");
                this.Flash(key.Id, KeyArt.Amber, "hold ⏱", 3);
                return;
            }
            this.Run(key);
        }

        // Long press (SDK event type LongPress) is the only way a hold-to-confirm action starts.
        protected override Boolean ProcessButtonEvent2(String actionParameter, DeviceButtonEvent2 buttonEvent)
        {
            var key = Find(actionParameter);
            if (key != null && key.NeedsHold && buttonEvent.EventType == DeviceButtonEventType.LongPress)
            {
                AuditLog.Write($"demo:{key.Id}", "confirmed", detail: $"long press {buttonEvent.PressDuration} ms");
                this.Run(key);
                return true;
            }
            return base.ProcessButtonEvent2(actionParameter, buttonEvent);
        }

        private async void Run(Key key)
        {
            var hub = this.Hub;
            if (hub == null || !this._running.TryAdd(key.Id, true)) return;
            try
            {
                String param = null;
                if (key.Param == "lab-target")
                {
                    var lab = LabAllowlist.Load();
                    param = lab.ScenarioHost;
                    if (lab.Error != null || param == null)
                    {
                        AuditLog.Write($"demo:{key.Id}", "refused", detail: lab.Error ?? "no scenarioTarget");
                        this.Flash(key.Id, KeyArt.Grey, "no lab list", 6);
                        return;
                    }
                }
                this.ActionImageChanged(key.Id);
                var r = await hub.Runner.RunAsync(key.Id, param, key.Param == "lab-target" ? LabAllowlist.Load().Contains : null);
                this.Flash(key.Id, r.Ok ? KeyArt.Green : KeyArt.Red, r.Ok ? "✓" : "✗ " + r.Reason, r.Ok ? 6 : 10);
            }
            catch (Exception ex)
            {
                PluginLog.Error($"Demo action failed: {ex.GetType().Name}");
                this.Flash(key.Id, KeyArt.Red, "✗ error", 10);
            }
            finally
            {
                this._running.TryRemove(key.Id, out _);
                this.ActionImageChanged(key.Id);
            }
        }

        private async void Flash(String id, BitmapColor color, String line, Int32 seconds)
        {
            this._flash[id] = (color, line, DateTimeOffset.Now.AddSeconds(seconds));
            this.ActionImageChanged(id);
            await Task.Delay(TimeSpan.FromSeconds(seconds));
            this.ActionImageChanged(id);
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var key = Find(actionParameter);
            if (key == null) return KeyArt.Render(imageSize, KeyArt.Grey, "?", "");
            if (this._running.ContainsKey(key.Id)) return KeyArt.Render(imageSize, KeyArt.Dark, key.Title, "…");
            if (this._flash.TryGetValue(key.Id, out var f) && f.Until > DateTimeOffset.Now)
            {
                return KeyArt.Render(imageSize, f.Color, key.Title, f.Line);
            }
            if (!InManifest(key.Id)) return KeyArt.Render(imageSize, KeyArt.Grey, key.Title, "not set up");
            return KeyArt.Render(imageSize, key.NeedsHold ? KeyArt.Red : KeyArt.Dark, key.Title, key.NeedsHold ? "hold" : "");
        }
    }

    // Demo keys 7-8: next / previous step (Right / Left arrow into PowerPoint or a browser only).
    public class DemoStepCommand : PluginDynamicCommand
    {
        public DemoStepCommand()
            : base()
        {
            this.DisplayName = "Demo step";
            this.GroupName = "Demo";
            this.AddParameter("next", "Next demo step", "Demo");
            this.AddParameter("prev", "Previous demo step", "Demo");
        }

        protected override void RunCommand(String actionParameter)
        {
            if (!InputSender.StepPresentation(actionParameter == "next"))
            {
                AuditLog.Write($"demo:step-{actionParameter}", "refused", detail: "foreground is not a slide deck or browser");
            }
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize) =>
            KeyArt.Render(imageSize, KeyArt.Dark, actionParameter == "next" ? "Next ▶" : "◀ Prev", "step");
    }

    // Dialpad dial: step through slides / the demo timeline (one arrow key per detent).
    public class DemoStepAdjustment : PluginDynamicAdjustment
    {
        public DemoStepAdjustment()
            : base("Demo scrub", "Turn to step through slides or the demo timeline", "Demo", hasReset: false, DeviceType.All)
        {
        }

        protected override void ApplyAdjustment(String actionParameter, Int32 diff)
        {
            var steps = Math.Clamp(Math.Abs(diff), 0, 5);   // a fast spin can't skip more than 5 steps
            for (var i = 0; i < steps; i++)
            {
                if (!InputSender.StepPresentation(diff > 0)) break;
            }
        }

        protected override String GetAdjustmentValue(String actionParameter) => "";
    }

    // Demo key 6: open the live dashboard. URL from config: http(s) on loopback or a lab-allowlist host only.
    public class DemoDashboardCommand : PluginDynamicCommand
    {
        public DemoDashboardCommand()
            : base("Open demo dashboard", "Opens demoDashboardUrl (loopback or lab host only)", "Demo", DeviceType.All)
        {
        }

        private Uri Url => (this.Plugin as ConsoleWorkflowsPlugin)?.Hub?.Config.DemoDashboardUrl;

        protected override void RunCommand(String actionParameter)
        {
            var url = this.Url;
            if (url == null || !(url.IsLoopback || LabAllowlist.Load().Contains(url.Host)))
            {
                AuditLog.Write("demo:dashboard", "refused", detail: url == null ? "no demoDashboardUrl" : "host not loopback or lab");
                return;
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = url.AbsoluteUri, UseShellExecute = true });
            AuditLog.Write("demo:dashboard", "ok", detail: url.Host);
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize) =>
            this.Url == null
                ? KeyArt.Render(imageSize, KeyArt.Grey, "Dashboard", "not set up")
                : KeyArt.Render(imageSize, KeyArt.Dark, "Dashboard", "open");
    }
}
