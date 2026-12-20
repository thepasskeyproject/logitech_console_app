namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // Home key 1: can this laptop reach company GitLab right now (i.e. is the VPN up)?
    public class GitLabStatusCommand : HubCommand
    {
        public GitLabStatusCommand()
            : base("GitLab / VPN", "Green when company GitLab is reachable; red when not (VPN down)", "Home")
        {
        }

        protected override void RunCommand(String actionParameter)
        {
            AuditLog.Write("home:gitlab-recheck", "ok");
            _ = this.Hub?.ProbeAsync();
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var hub = this.Hub;
            if (hub == null) return NotReady(imageSize, "GitLab");
            var s = hub.GitLab;
            var sub = s.Health switch
            {
                Health.Good => "✓",
                Health.Bad => "VPN?",
                _ => s.Text,
            };
            return KeyArt.Render(imageSize, KeyArt.For(s.Health), "GitLab", sub);
        }
    }

    // Home key 2: is local Ollama up, and which model is in VRAM?
    // Read-only on purpose: loading a model here could evict the one another local-model
    // Claude session or service is using (they can't share the GPU).
    public class LocalLlmStatusCommand : HubCommand
    {
        public LocalLlmStatusCommand()
            : base("Local LLM", "Shows the model loaded in local Ollama, or 'down'", "Home")
        {
        }

        protected override void RunCommand(String actionParameter)
        {
            AuditLog.Write("home:llm-recheck", "ok");
            _ = this.Hub?.ProbeAsync();
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var hub = this.Hub;
            if (hub == null) return NotReady(imageSize, "LLM");
            var s = hub.Ollama;
            var bg = s.Health == Health.Good && s.Text == "idle" ? KeyArt.Dark : KeyArt.For(s.Health);
            return KeyArt.Render(imageSize, bg, "LLM", KeyArt.Fit(s.Text, 14));
        }
    }

    // Opens %USERPROFILE%\ConsoleActions\logs in Explorer. A fixed, compiled-in call: no script, no input.
    public class OpenLogsCommand : HubCommand
    {
        public OpenLogsCommand()
            : base("Open logs", "Opens the Console Workflows audit and run logs folder", "Build")
        {
        }

        protected override void RunCommand(String actionParameter)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                    ArgumentList = { Paths.Logs },
                    UseShellExecute = false,
                });
                AuditLog.Write("build:open-logs", "ok");
            }
            catch (Exception ex)
            {
                AuditLog.Write("build:open-logs", "error", detail: ex.GetType().Name);
            }
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize) =>
            KeyArt.Render(imageSize, KeyArt.Dark, "Logs");
    }
}
