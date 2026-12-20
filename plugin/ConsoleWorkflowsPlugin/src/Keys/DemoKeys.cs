namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // A Demo key backed by a manifest action with a fixed id. Grey "not set up" until the script is
    // installed and pinned. Hold-to-confirm keys run only on an SDK LongPress (fail closed).
    internal sealed class ManifestKey : Key
    {
        private readonly Boolean _hold;
        private readonly String _param;
        private Boolean _running;

        public ManifestKey(String manifestId, String title, Boolean hold = false, String param = null) : base(manifestId, title)
        {
            this._hold = hold;
            this._param = param;
        }

        public override Boolean HoldToConfirm => this._hold;

        public override void Press(StatusHub hub)
        {
            if (this._hold)
            {
                this.HoldHint();
                return;
            }
            this.Run(hub);
        }

        public override void LongPress(StatusHub hub)
        {
            if (!this._hold) return;
            AuditLog.Write($"demo:{this.Id}", "confirmed", detail: "long press");
            this.Run(hub);
        }

        private async void Run(StatusHub hub)
        {
            if (this._running) return;
            this._running = true;
            try
            {
                String param = null;
                Func<String, Boolean> allowed = null;
                if (this._param == "lab-target")
                {
                    var lab = LabAllowlist.Load();
                    param = lab.ScenarioHost;
                    if (lab.Error != null || param == null)
                    {
                        AuditLog.Write($"demo:{this.Id}", "refused", detail: lab.Error ?? "no scenarioTarget");
                        this.Flash(KeyArt.Grey, "no lab list", 6);
                        return;
                    }
                    allowed = lab.Contains;
                }
                this.Redraw();
                var r = await hub.Runner.RunAsync(this.Id, param, allowed);
                this.Flash(r.Ok ? KeyArt.Green : KeyArt.Red, r.Ok ? "✓" : "✗ " + r.Reason, r.Ok ? 6 : 10);
            }
            catch (Exception ex)
            {
                PluginLog.Error($"Demo action failed: {ex.GetType().Name}");
                this.Flash(KeyArt.Red, "✗ error", 10);
            }
            finally
            {
                this._running = false;
                this.Redraw();
            }
        }

        public override BitmapImage Draw(StatusHub hub, PluginImageSize size)
        {
            if (this._running) return KeyArt.Render(size, KeyArt.Dark, this.Title, "…");
            if (this.TryDrawFlash(size, out var img)) return img;
            if (!ScriptRunner.LoadManifest(out _).Any(a => a.Id == this.Id)) return KeyArt.Render(size, KeyArt.Grey, this.Title, "not set up");
            return KeyArt.Render(size, this._hold ? KeyArt.Red : KeyArt.Dark, this.Title, this._hold ? "hold" : "");
        }
    }

    // Presenter mode toggle: runs presenter-on / presenter-off from the manifest.
    // On/off is read from the marker presenter.ps1 keeps (status\presenter.json), not held in memory,
    // so a plugin reload, a Windows restart or running the script by hand can't put the key out of step.
    internal sealed class PresenterKey : Key
    {
        private Boolean _running;

        private static Boolean IsOn => System.IO.File.Exists(System.IO.Path.Combine(Paths.Root, "status", "presenter.json"));

        public PresenterKey() : base("demo.presenter", "Presenter") { }

        public override async void Press(StatusHub hub)
        {
            if (this._running) return;
            this._running = true;
            this.Redraw();
            try
            {
                var r = await hub.Runner.RunAsync(IsOn ? "presenter-off" : "presenter-on");
                if (!r.Ok) this.Flash(KeyArt.Red, "✗ " + r.Reason, 8);
            }
            finally
            {
                this._running = false;
                this.Redraw();
            }
        }

        public override BitmapImage Draw(StatusHub hub, PluginImageSize size)
        {
            if (this._running) return KeyArt.Render(size, KeyArt.Dark, this.Title, "…");
            if (this.TryDrawFlash(size, out var img)) return img;
            return IsOn ? KeyArt.Render(size, KeyArt.Green, this.Title, "on") : KeyArt.Render(size, KeyArt.Dark, this.Title, "off");
        }
    }

    // Next / previous step: one Right / Left arrow into PowerPoint or a browser only.
    internal sealed class StepKey : Key
    {
        private readonly Boolean _forward;

        public StepKey(Boolean forward) : base(forward ? "demo.next" : "demo.prev", forward ? "Next ▶" : "◀ Prev")
        {
            this._forward = forward;
        }

        public override void Press(StatusHub hub)
        {
            if (!InputSender.StepPresentation(this._forward))
            {
                AuditLog.Write($"demo:step-{(this._forward ? "next" : "prev")}", "refused", detail: "foreground is not a slide deck or browser");
                this.Flash(KeyArt.Grey, "slides only", 3);
            }
        }

        public override BitmapImage Draw(StatusHub hub, PluginImageSize size) =>
            this.TryDrawFlash(size, out var img) ? img : KeyArt.Render(size, KeyArt.Dark, this.Title, "step");
    }

    // Opens demoDashboardUrl: http(s) on loopback or a lab-allowlist host only.
    internal sealed class DashboardKey : Key
    {
        public DashboardKey() : base("demo.dashboard", "Dashboard") { }

        public override void Press(StatusHub hub)
        {
            var url = hub.Config.DemoDashboardUrl;
            if (url == null || !(url.IsLoopback || LabAllowlist.Load().Contains(url.Host)))
            {
                AuditLog.Write("demo:dashboard", "refused", detail: url == null ? "no demoDashboardUrl" : "host not loopback or lab");
                this.Flash(KeyArt.Grey, url == null ? "not set up" : "not lab", 4);
                return;
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = url.AbsoluteUri, UseShellExecute = true });
            AuditLog.Write("demo:dashboard", "ok", detail: url.Host);
        }

        public override BitmapImage Draw(StatusHub hub, PluginImageSize size) =>
            this.TryDrawFlash(size, out var img) ? img
            : hub.Config.DemoDashboardUrl == null ? KeyArt.Render(size, KeyArt.Grey, this.Title, "not set up")
            : KeyArt.Render(size, KeyArt.Dark, this.Title, "open");
    }
}
