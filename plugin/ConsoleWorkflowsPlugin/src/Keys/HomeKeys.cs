namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // Can this laptop reach company GitLab right now (is the VPN up)? Press = re-check now.
    internal sealed class GitLabKey : Key
    {
        public GitLabKey() : base("home.gitlab", "GitLab") { }

        public override void Press(StatusHub hub)
        {
            AuditLog.Write("home:gitlab-recheck", "ok");
            _ = hub.ProbeAsync();
        }

        public override BitmapImage Draw(StatusHub hub, PluginImageSize size)
        {
            var s = hub.GitLab;
            var sub = s.Health switch { Health.Good => "✓", Health.Bad => "VPN?", _ => s.Text };
            return KeyArt.Render(size, KeyArt.For(s.Health), "GitLab", sub);
        }
    }

    // Is local Ollama up, and which model is in VRAM? Read-only: never loads a model.
    internal sealed class LlmKey : Key
    {
        public LlmKey() : base("home.llm", "LLM") { }

        public override void Press(StatusHub hub)
        {
            AuditLog.Write("home:llm-recheck", "ok");
            _ = hub.ProbeAsync();
        }

        public override BitmapImage Draw(StatusHub hub, PluginImageSize size)
        {
            var s = hub.Ollama;
            var bg = s.Health == Health.Good && s.Text == "idle" ? KeyArt.Dark : KeyArt.For(s.Health);
            return KeyArt.Render(size, bg, "LLM", KeyArt.Fit(s.Text, 14));
        }
    }

    // Lights when a Claude Code session in WSL waits on you. Press only focuses Windows Terminal.
    internal sealed class ClaudeKey : Key
    {
        public ClaudeKey() : base("home.claude", "Claude") { }

        public override void Press(StatusHub hub)
        {
            var top = hub.Sessions.Sessions.FirstOrDefault();
            var ok = WindowFocus.FocusTerminal();
            AuditLog.Write("home:focus-claude", ok ? "ok" : "no-terminal", detail: top == null ? null : $"{top.Worktree} {top.State}");
        }

        public override BitmapImage Draw(StatusHub hub, PluginImageSize size)
        {
            var sessions = hub.Sessions.Sessions;
            if (sessions.Count == 0) return KeyArt.Render(size, KeyArt.Grey, "Claude", "no sessions");
            var needing = sessions.Where(s => s.NeedsYou).ToList();
            if (needing.Count > 0)
            {
                var title = needing.Count == 1 ? "needs you" : $"{needing.Count} need you";
                return KeyArt.Render(size, KeyArt.Amber, title, KeyArt.Fit(hub.Config.ShortLabel(needing[0].Worktree)));
            }
            var done = sessions.Where(s => s.State == "done").ToList();
            if (done.Count > 0)
            {
                var title = done.Count == 1 ? "your turn" : $"{done.Count} your turn";
                return KeyArt.Render(size, KeyArt.Blue, title, KeyArt.Fit(hub.Config.ShortLabel(done[0].Worktree)));
            }
            return KeyArt.Render(size, KeyArt.Dark, "Claude", $"{sessions.Count} working");
        }
    }

    // Opens ConsoleActions\logs in Explorer. Fixed, compiled-in call.
    internal sealed class LogsKey : Key
    {
        public LogsKey() : base("home.logs", "Logs") { }

        public override void Press(StatusHub hub)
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

        public override BitmapImage Draw(StatusHub hub, PluginImageSize size) => KeyArt.Render(size, KeyArt.Dark, "Logs");
    }
}
