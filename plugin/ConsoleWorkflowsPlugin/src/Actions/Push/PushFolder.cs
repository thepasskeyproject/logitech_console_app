namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // Push screen: one key per GitLab repo (from repos.local.json and optional discovery).
    // Home key 5 is this folder's button, showing how many repos have work to push.
    //
    // Key colors (same meaning as everywhere else):
    //   Green  in sync            Amber  uncommitted changes      Blue  commits ready to push
    //   Red    behind / diverged / conflict / rejected / secret? (Dark: branch has no upstream)
    //   Grey   GitLab unreachable (VPN down): nothing runs
    // One press = one push (repos.sh push <id>). Presses while any push runs are ignored.
    public class PushFolder : PluginDynamicFolder
    {
        public PushFolder()
        {
            this.DisplayName = "Push";
            this.GroupName = "Home";
        }

        private StatusHub Hub => (this.Plugin as ConsoleWorkflowsPlugin)?.Hub;

        public override PluginDynamicFolderNavigation GetNavigationArea(DeviceType _) => PluginDynamicFolderNavigation.ButtonArea;

        public override Boolean Activate()
        {
            if (this.Hub != null)
            {
                this.Hub.Repos.Changed += this.OnChanged;
                this.Hub.ProbesChanged += this.OnChanged;
                _ = this.Hub.Repos.RefreshAsync(fetch: false);
            }
            return base.Activate();
        }

        public override Boolean Deactivate()
        {
            if (this.Hub != null)
            {
                this.Hub.Repos.Changed -= this.OnChanged;
                this.Hub.ProbesChanged -= this.OnChanged;
            }
            return base.Deactivate();
        }

        private void OnChanged()
        {
            this.ButtonActionNamesChanged();
            foreach (var r in this.Hub?.Repos.Repos ?? Array.Empty<RepoInfo>())
            {
                this.CommandImageChanged(r.Id);
            }
        }

        public override IEnumerable<String> GetButtonPressActionNames(DeviceType deviceType) =>
            (this.Hub?.Repos.Repos ?? Array.Empty<RepoInfo>()).Select(r => this.CreateCommandName(r.Id));

        public override BitmapImage GetButtonImage(PluginImageSize imageSize) =>
            this.Hub == null ? KeyArt.Render(imageSize, KeyArt.Grey, "Push", "starting") : DrawSummary(this.Hub, imageSize);

        public override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize) =>
            this.Hub == null ? KeyArt.Render(imageSize, KeyArt.Grey, "…") : DrawRepo(this.Hub, actionParameter, imageSize);

        // Shared with the Console folder's Push page.
        internal static BitmapImage DrawSummary(StatusHub hub, PluginImageSize imageSize)
        {
            if (hub == null) return KeyArt.Render(imageSize, KeyArt.Grey, "Push", "starting");
            if (hub.GitLab.Health != Health.Good) return KeyArt.Render(imageSize, KeyArt.Grey, "Push", "VPN");
            var repos = hub.Repos.Repos;
            if (repos.Count == 0) return KeyArt.Render(imageSize, KeyArt.Grey, "Push", hub.Repos.Error ?? "no repos");
            var work = repos.Count(r => r.HasWork);
            var broken = repos.Count(r => IsRed(r.State));
            var bg = broken > 0 ? KeyArt.Red : work > 0 ? KeyArt.Blue : KeyArt.Green;
            return KeyArt.Render(imageSize, bg, "Push", work > 0 ? $"{work} to push" : broken > 0 ? $"{broken} blocked" : "all synced");
        }

        internal static BitmapImage DrawRepo(StatusHub hub, String actionParameter, PluginImageSize imageSize)
        {
            var r = hub?.Repos.Repos.FirstOrDefault(x => x.Id == actionParameter);
            if (r == null) return KeyArt.Render(imageSize, KeyArt.Grey, "gone");

            var label = KeyArt.Fit(r.Label);
            var branch = KeyArt.Fit(r.Branch);

            if (hub.GitLab.Health != Health.Good)
                return KeyArt.Render(imageSize, KeyArt.Grey, label, $"{branch}\nVPN");
            if (hub.Repos.Pushing == r.Id)
                return KeyArt.Render(imageSize, KeyArt.Dark, label, $"{branch}\n…");
            if (hub.Repos.LastPush.TryGetValue(r.Id, out var last))
            {
                if (!last.Ok) return KeyArt.Render(imageSize, KeyArt.Red, label, $"{branch}\n✗ {KeyArt.Fit(last.Reason, 10)}");
                if (DateTimeOffset.Now - last.When < TimeSpan.FromSeconds(6)) return KeyArt.Render(imageSize, KeyArt.Green, label, $"{branch}\n✓");
            }

            var (bg, line) = r.State switch
            {
                "clean" => (KeyArt.Green, "synced"),
                "ahead" => (KeyArt.Blue, $"↑{r.Ahead}"),
                "dirty" => (KeyArt.Amber, r.Ahead > 0 ? $"{r.Dirty} chg ↑{r.Ahead}" : $"{r.Dirty} changed"),
                "behind" => (KeyArt.Red, $"↓{r.Behind}"),
                "diverged" => (KeyArt.Red, $"↑{r.Ahead}↓{r.Behind}"),
                // A local feature branch without an upstream is normal; pushing it is refused, not an error.
                "no-upstream" => (KeyArt.Dark, "no upstream"),
                _ => (KeyArt.Red, KeyArt.Fit(r.State, 11)),
            };
            return KeyArt.Render(imageSize, bg, label, $"{branch}\n{line}");
        }

        public override void RunCommand(String actionParameter)
        {
            var hub = this.Hub;
            if (hub == null || String.IsNullOrEmpty(actionParameter)) return;
            // Clear a shown failure immediately so the next result is unambiguous.
            this.CommandImageChanged(actionParameter);
            _ = hub.Repos.PushAsync(actionParameter);
        }

        private static Boolean IsRed(String state) => state is not ("clean" or "ahead" or "dirty" or "no-upstream");
    }

    // Dialpad button: fetch and refresh every repo now.
    public class PushRefreshCommand : HubCommand
    {
        public PushRefreshCommand()
            : base("Push: refresh all", "Fetches every Push-screen repo and redraws its key", "Push")
        {
        }

        protected override void RunCommand(String actionParameter)
        {
            var hub = this.Hub;
            if (hub == null) return;
            AuditLog.Write("push:refresh-all", hub.GitLab.Health == Health.Good ? "ok" : "local-only");
            _ = hub.Repos.RefreshAsync(fetch: hub.GitLab.Health == Health.Good);
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize) =>
            KeyArt.Render(imageSize, KeyArt.Dark, "Refresh", "repos");
    }

    // Dialpad button: open the most recent push's full output (ConsoleActions\logs\runs\…).
    public class PushOpenLastLogCommand : HubCommand
    {
        public PushOpenLastLogCommand()
            : base("Push: open last log", "Opens the full output of the most recent push", "Push")
        {
        }

        protected override void RunCommand(String actionParameter)
        {
            var name = this.Hub?.Repos.LastRunLog;
            // Only a bare file name this plugin wrote, inside the run-log folder.
            if (name == null || name != System.IO.Path.GetFileName(name) || !name.EndsWith(".log", StringComparison.Ordinal))
            {
                AuditLog.Write("push:open-last-log", "none");
                return;
            }
            var path = System.IO.Path.Combine(Paths.RunLogs, name);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe"),
                ArgumentList = { path },
                UseShellExecute = false,
            });
            AuditLog.Write("push:open-last-log", "ok", detail: name);
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize) =>
            KeyArt.Render(imageSize, KeyArt.Dark, "Last", "push log");
    }
}
