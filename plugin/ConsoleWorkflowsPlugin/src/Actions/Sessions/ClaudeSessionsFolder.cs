namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // "Claude Sessions" screen: one key per live Claude Code session in WSL, most urgent first.
    // Each key shows the worktree (e.g. gui-studies-round5), the branch and the state in the
    // same colors as the Home key. More sessions than keys spill onto further pages automatically.
    // Press = bring Windows Terminal forward (no input is ever sent).
    public class ClaudeSessionsFolder : PluginDynamicFolder
    {
        public ClaudeSessionsFolder()
        {
            // The SDK asks for nothing but folder parameters in the constructor.
            this.DisplayName = "Claude Sessions";
            this.GroupName = "Home";
        }

        private StatusHub Hub => (this.Plugin as ConsoleWorkflowsPlugin)?.Hub;

        public override PluginDynamicFolderNavigation GetNavigationArea(DeviceType _) => PluginDynamicFolderNavigation.ButtonArea;

        public override Boolean Activate()
        {
            if (this.Hub != null)
            {
                this.Hub.Sessions.Changed += this.OnSessionsChanged;
            }
            return base.Activate();
        }

        public override Boolean Deactivate()
        {
            if (this.Hub != null)
            {
                this.Hub.Sessions.Changed -= this.OnSessionsChanged;
            }
            return base.Deactivate();
        }

        private void OnSessionsChanged()
        {
            this.ButtonActionNamesChanged();
        }

        public override IEnumerable<String> GetButtonPressActionNames(DeviceType deviceType)
        {
            var sessions = this.Hub?.Sessions.Sessions ?? Array.Empty<ClaudeSession>();
            return sessions.Select(s => this.CreateCommandName(s.Id));
        }

        public override String GetButtonDisplayName(PluginImageSize imageSize) => "Claude\nSessions";

        public override BitmapImage GetButtonImage(PluginImageSize imageSize) => DrawSummary(this.Hub, imageSize);

        public override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize) => DrawSession(this.Hub, actionParameter, imageSize);

        // Shared with the Console folder's Sessions page.
        internal static BitmapImage DrawSummary(StatusHub hub, PluginImageSize imageSize)
        {
            var sessions = hub?.Sessions.Sessions ?? Array.Empty<ClaudeSession>();
            var needing = sessions.Count(s => s.NeedsYou);
            var bg = needing > 0 ? KeyArt.Amber : sessions.Any(s => s.State == "done") ? KeyArt.Blue : KeyArt.Dark;
            return KeyArt.Render(imageSize, bg, "Sessions", sessions.Count == 0 ? "none" : $"{sessions.Count} open");
        }

        internal static BitmapImage DrawSession(StatusHub hub, String actionParameter, PluginImageSize imageSize)
        {
            var s = hub?.Sessions.Sessions.FirstOrDefault(x => x.Id == actionParameter);
            if (s == null)
            {
                return KeyArt.Render(imageSize, KeyArt.Grey, "ended");
            }

            var (bg, state) = s.State switch
            {
                "needs-permission" => (KeyArt.Amber, "permission"),
                "needs-input" => (KeyArt.Amber, "needs you"),
                "done" => (KeyArt.Blue, "your turn"),
                "ready" => (KeyArt.Dark, "ready"),
                _ => (KeyArt.Dark, "working"),
            };

            var name = KeyArt.Fit(hub.Config.ShortLabel(s.Worktree));
            // A worktree's name already says its branch; only show the branch when it adds something.
            var branch = s.Worktree.EndsWith(s.Branch, StringComparison.OrdinalIgnoreCase) ? null : KeyArt.Fit(s.Branch);
            return KeyArt.Render(imageSize, bg, name, branch == null ? state : $"{branch}\n{state}");
        }

        public override void RunCommand(String actionParameter)
        {
            var s = this.Hub?.Sessions.Sessions.FirstOrDefault(x => x.Id == actionParameter);
            var ok = WindowFocus.FocusTerminal();
            AuditLog.Write("sessions:focus", ok ? "ok" : "no-terminal", detail: s == null ? "ended" : $"{s.Worktree} {s.State}");
        }
    }
}
