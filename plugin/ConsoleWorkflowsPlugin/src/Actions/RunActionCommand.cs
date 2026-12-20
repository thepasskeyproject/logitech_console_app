namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.Collections.Concurrent;

    // "Run action": one assignable key per manifest entry (drag e.g. "Run: selftest" onto a key).
    // The key holds only the action id; ScriptRunner re-checks the manifest and hash on every press.
    // Key states: label (idle) -> "…" (running) -> ✓ green or ✗ red with a one-word reason.
    public class RunActionCommand : PluginDynamicCommand
    {
        private readonly ConcurrentDictionary<String, (BitmapColor Color, String Line)> _result = new();

        public RunActionCommand()
            : base()
        {
            this.DisplayName = "Run action";
            this.GroupName = "Actions";
            foreach (var a in ScriptRunner.LoadManifest(out _))
            {
                this.AddParameter(a.Id, $"Run: {a.Label ?? a.Id}", "Actions");
            }
        }

        private StatusHub Hub => (this.Plugin as ConsoleWorkflowsPlugin)?.Hub;

        protected override async void RunCommand(String actionParameter)
        {
            var hub = this.Hub;
            if (hub == null || String.IsNullOrEmpty(actionParameter))
            {
                return;
            }
            if (hub.Runner.IsRunning(actionParameter))
            {
                AuditLog.Write($"run:{actionParameter}", "ignored", detail: "already running");
                return;
            }

            this._result.TryRemove(actionParameter, out _);
            ScriptRunner.RunResult r;
            try
            {
                var task = hub.Runner.RunAsync(actionParameter);
                this.ActionImageChanged(actionParameter);   // show the running state
                r = await task;
            }
            catch (Exception ex)
            {
                // async void: an escaped exception would take down the plugin host.
                PluginLog.Error(ex, $"Run action {actionParameter} failed");
                r = new ScriptRunner.RunResult(false, null, "error");
            }
            this._result[actionParameter] = r.Ok ? (KeyArt.Green, "✓") : (KeyArt.Red, "✗ " + KeyArt.Fit(r.Reason, 10));
            this.ActionImageChanged(actionParameter);

            // Success fades back to idle; failures stay until the next press so they aren't missed.
            if (r.Ok)
            {
                await Task.Delay(TimeSpan.FromSeconds(4));
                this._result.TryRemove(actionParameter, out _);
                this.ActionImageChanged(actionParameter);
            }
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var label = KeyArt.Fit(actionParameter);
            var hub = this.Hub;
            if (hub != null && hub.Runner.IsRunning(actionParameter))
            {
                return KeyArt.Render(imageSize, KeyArt.Dark, label, "…");
            }
            if (this._result.TryGetValue(actionParameter ?? "", out var res))
            {
                return KeyArt.Render(imageSize, res.Color, label, res.Line);
            }
            return KeyArt.Render(imageSize, KeyArt.Dark, label);
        }
    }
}
