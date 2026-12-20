namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // Home key 3: lights when any Claude Code session in WSL is waiting on you.
    //   Amber  "needs you"  - a permission prompt or a question (Notification hook)
    //   Blue   "your turn"  - a session finished its turn (Stop hook)
    //   Dark   "working"    - sessions are busy; nothing to do
    //   Grey   "no sessions"
    // Pressing it only brings Windows Terminal forward. It never types, approves or answers anything.
    public class ClaudeNeedsYouCommand : HubCommand
    {
        public ClaudeNeedsYouCommand()
            : base("Claude needs you", "Lights when a Claude Code session is waiting; press to focus the terminal", "Home")
        {
        }

        protected override void RunCommand(String actionParameter)
        {
            var top = this.Hub?.Sessions.Sessions.FirstOrDefault();
            var ok = WindowFocus.FocusTerminal();
            AuditLog.Write("home:focus-claude", ok ? "ok" : "no-terminal", detail: top == null ? null : $"{top.Worktree} {top.State}");
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var hub = this.Hub;
            if (hub == null) return NotReady(imageSize, "Claude");

            var sessions = hub.Sessions.Sessions;
            if (sessions.Count == 0)
            {
                return KeyArt.Render(imageSize, KeyArt.Grey, "Claude", "no sessions");
            }

            var cfg = hub.Config;
            var needing = sessions.Where(s => s.NeedsYou).ToList();
            if (needing.Count > 0)
            {
                var title = needing.Count == 1 ? "needs you" : $"{needing.Count} need you";
                return KeyArt.Render(imageSize, KeyArt.Amber, title, KeyArt.Fit(cfg.ShortLabel(needing[0].Worktree)));
            }

            var done = sessions.Where(s => s.State == "done").ToList();
            if (done.Count > 0)
            {
                var title = done.Count == 1 ? "your turn" : $"{done.Count} your turn";
                return KeyArt.Render(imageSize, KeyArt.Blue, title, KeyArt.Fit(cfg.ShortLabel(done[0].Worktree)));
            }

            return KeyArt.Render(imageSize, KeyArt.Dark, "Claude", $"{sessions.Count} working");
        }
    }
}
