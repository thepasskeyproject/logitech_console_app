namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.Timers;

    // The whole Console in one folder: drag this single key onto the default Options+ profile.
    //
    // Pages: Home, Sessions, Push, Write, Demo (layouts in Keys/KeyRegistry.cs). On Home the SDK's
    // own back arrow (key 1) leaves the folder; on every other page key 9 is Home. While the folder is open it follows the app in front: Word/Outlook/OneNote
    // -> Write, PowerPoint -> Demo, Windows Terminal/VS Code -> Home. It switches only when that app
    // changes, so a page you picked by hand stays until you move to another app.
    // Dial: Write = preset picker, Demo = scrub slides. Long-press keys work here exactly as standalone.
    public class ConsoleFolder : PluginDynamicFolder
    {
        private const Int32 ListSlots = KeyRegistry.SlotsPerPage - 1;   // the last slot is Home

        private static readonly (String Page, String[] Apps)[] Follow =
        {
            ("write", new[] { "WINWORD", "OUTLOOK", "olk", "ONENOTE" }),
            ("demo", new[] { "POWERPNT" }),
            ("home", new[] { "WindowsTerminal", "Code", "devenv" }),
        };

        private readonly Timer _follow = new(1000) { AutoReset = true };
        private String _page = "home";
        private Int32 _offset;                                  // paging for the sessions / push lists
        private String _lastApp;
        private Boolean _wired;

        public ConsoleFolder()
        {
            this.DisplayName = "Console";
            this.GroupName = "Home";
            this._follow.Elapsed += (_, _) => this.FollowForeground();
        }

        private StatusHub Hub => (this.Plugin as ConsoleWorkflowsPlugin)?.Hub;

        private KeyRegistry Keys => (this.Plugin as ConsoleWorkflowsPlugin)?.Keys;

        public override PluginDynamicFolderNavigation GetNavigationArea(DeviceType _) => PluginDynamicFolderNavigation.None;

        // ---- lifecycle ---------------------------------------------------------------------------

        public override Boolean Activate()
        {
            var hub = this.Hub;
            if (hub != null && !this._wired)
            {
                this._wired = true;
                foreach (var k in this.Keys.All)
                {
                    var token = "key:" + k.Id;
                    k.Changed += () => this.CommandImageChanged(token);
                }
            }
            if (hub != null)
            {
                hub.ProbesChanged += this.OnStatus;
                hub.Sessions.Changed += this.OnStatus;
                hub.Repos.Changed += this.OnStatus;
                hub.Write.Changed += this.OnPreset;
                _ = hub.Repos.RefreshAsync(fetch: false);
            }
            this._lastApp = null;
            this.FollowForeground();
            this._follow.Start();
            AuditLog.Write("console:open", "ok", detail: this._page);
            return base.Activate();
        }

        public override Boolean Deactivate()
        {
            this._follow.Stop();
            var hub = this.Hub;
            if (hub != null)
            {
                hub.ProbesChanged -= this.OnStatus;
                hub.Sessions.Changed -= this.OnStatus;
                hub.Repos.Changed -= this.OnStatus;
                hub.Write.Changed -= this.OnPreset;
            }
            return base.Deactivate();
        }

        private void OnStatus()
        {
            if (this._page is "sessions" or "push")
            {
                this.ButtonActionNamesChanged();                // the list itself may have changed
            }
            foreach (var t in this.Tokens())
            {
                this.CommandImageChanged(t);
            }
        }

        private void OnPreset() => this.AdjustmentValueChanged("preset");

        // Token kind for the audit log: navigation and key ids as-is, but not session or repo ids.
        private static String Kind(String token) =>
            token == null ? "null" : token.StartsWith("session:", StringComparison.Ordinal) ? "session" : token.StartsWith("repo:", StringComparison.Ordinal) ? "repo" : token;

        private void Show(String page)
        {
            if (page == this._page) return;
            AuditLog.Write("console:page", "ok", detail: $"{this._page} -> {page}");
            this._page = page;
            this._offset = 0;
            this.ButtonActionNamesChanged();
            this.EncoderActionNamesChanged();
        }

        private void FollowForeground()
        {
            var app = InputSender.ForegroundProcess();
            if (app == null || app == this._lastApp) return;
            this._lastApp = app;
            var target = Follow.FirstOrDefault(f => f.Apps.Any(a => a.Equals(app, StringComparison.OrdinalIgnoreCase))).Page;
            if (target != null) this.Show(target);
        }

        // ---- layout ------------------------------------------------------------------------------

        private IReadOnlyList<String> Tokens()
        {
            if (KeyRegistry.Pages.TryGetValue(this._page, out var fixedPage))
            {
                // "blank" may repeat on a page; command names must be unique, so number them.
                return fixedPage.Select((t, i) => t == "blank" ? $"blank:{i}" : t).ToList();
            }

            var hub = this.Hub;
            var items = this._page == "sessions"
                ? (hub?.Sessions.Sessions ?? Array.Empty<ClaudeSession>()).Select(s => "session:" + s.Id).ToList()
                : (hub?.Repos.Repos ?? Array.Empty<RepoInfo>()).Select(r => "repo:" + r.Id).ToList();

            var slots = new List<String>();
            if (items.Count <= ListSlots)
            {
                slots.AddRange(items);
            }
            else
            {
                if (this._offset >= items.Count) this._offset = 0;
                slots.AddRange(items.Skip(this._offset).Take(ListSlots - 1));
                slots.Add("more");
            }
            while (slots.Count < ListSlots) slots.Add("blank:" + slots.Count);
            slots.Add("nav:home");
            return slots;
        }

        public override IEnumerable<String> GetButtonPressActionNames(DeviceType deviceType) =>
            this.Tokens().Select(t => this.CreateCommandName(t));

        public override IEnumerable<String> GetEncoderRotateActionNames(DeviceType deviceType) => this._page switch
        {
            "write" or "templates" => new[] { this.CreateAdjustmentName("preset") },
            "demo" => new[] { this.CreateAdjustmentName("scrub") },
            _ => Array.Empty<String>(),
        };

        // ---- input -------------------------------------------------------------------------------

        public override void RunCommand(String token)
        {
            var hub = this.Hub;
            if (hub == null || token == null) return;

            if (token == "nav:exit")
            {
                this.Close();
                return;
            }
            if (token.StartsWith("nav:", StringComparison.Ordinal))
            {
                this.Show(token[4..]);
                return;
            }
            if (token == "more")
            {
                this._offset += ListSlots - 1;
                this.ButtonActionNamesChanged();
                return;
            }
            if (token.StartsWith("key:", StringComparison.Ordinal) && this.Keys.Get(token[4..]) is { } key)
            {
                if (key.HoldToConfirm) key.HoldHint();
                else key.Press(hub);
                return;
            }
            if (token.StartsWith("session:", StringComparison.Ordinal))
            {
                var s = hub.Sessions.Sessions.FirstOrDefault(x => x.Id == token[8..]);
                var ok = WindowFocus.FocusTerminal();
                AuditLog.Write("sessions:focus", ok ? "ok" : "no-terminal", detail: s == null ? "ended" : $"{s.Worktree} {s.State}");
                return;
            }
            if (token.StartsWith("repo:", StringComparison.Ordinal))
            {
                this.CommandImageChanged(token);
                _ = hub.Repos.PushAsync(token[5..]);
            }
        }

        // Long press is the only path that runs a hold-to-confirm key.
        public override Boolean ProcessButtonEvent2(String token, DeviceButtonEvent2 buttonEvent)
        {
            if (buttonEvent.EventType == DeviceButtonEventType.LongPress)
            {
                AuditLog.Write("console:long-press", "ok", detail: $"page={this._page} key={Kind(token)}");
            }
            if (token != null && token.StartsWith("key:", StringComparison.Ordinal)
                && this.Keys?.Get(token[4..]) is { HoldToConfirm: true } key
                && buttonEvent.EventType == DeviceButtonEventType.LongPress
                && this.Hub is { } hub)
            {
                key.LongPress(hub);
                return true;
            }
            return base.ProcessButtonEvent2(token, buttonEvent);
        }

        public override void ApplyAdjustment(String adjustment, Int32 diff)
        {
            var hub = this.Hub;
            if (hub == null) return;
            if (adjustment == "preset")
            {
                hub.Write.StepPreset(diff > 0 ? 1 : -1);
            }
            else if (adjustment == "scrub")
            {
                for (var i = 0; i < Math.Clamp(Math.Abs(diff), 0, 5); i++)
                {
                    if (!InputSender.StepPresentation(diff > 0)) break;
                }
            }
        }

        public override String GetAdjustmentValue(String adjustment) =>
            adjustment == "preset" ? this.Hub?.Write.Preset.Name ?? "" : "";

        // ---- drawing -----------------------------------------------------------------------------

        public override BitmapImage GetButtonImage(PluginImageSize size)
        {
            var hub = this.Hub;
            if (hub == null) return KeyArt.Render(size, KeyArt.Grey, "Console", "starting");
            var needing = hub.Sessions.Sessions.Count(s => s.NeedsYou);
            return needing > 0
                ? KeyArt.Render(size, KeyArt.Amber, "Console", needing == 1 ? "Claude needs you" : $"{needing} need you")
                : KeyArt.Render(size, KeyArt.Dark, "Console", "open");
        }

        public override BitmapImage GetCommandImage(String token, PluginImageSize size)
        {
            var hub = this.Hub;
            if (hub == null || token == null) return KeyArt.Render(size, KeyArt.Grey, "…");

            if (token.StartsWith("key:", StringComparison.Ordinal))
                return this.Keys.Get(token[4..])?.Draw(hub, size) ?? KeyArt.Render(size, KeyArt.Grey, "?");
            if (token.StartsWith("blank", StringComparison.Ordinal))
                return KeyArt.Render(size, KeyArt.Dark, "");
            if (token == "more")
                return KeyArt.Render(size, KeyArt.Dark, "More ▸", this._page);
            if (token.StartsWith("session:", StringComparison.Ordinal))
                return ClaudeSessionsFolder.DrawSession(hub, token[8..], size);
            if (token.StartsWith("repo:", StringComparison.Ordinal))
                return PushFolder.DrawRepo(hub, token[5..], size);

            return token switch
            {
                "nav:exit" => KeyArt.Render(size, KeyArt.Dark, "Exit"),
                "nav:home" => KeyArt.Render(size, KeyArt.Dark, "⌂ Home"),
                "nav:sessions" => ClaudeSessionsFolder.DrawSummary(hub, size),
                "nav:push" => PushFolder.DrawSummary(hub, size),
                "nav:write" => KeyArt.Render(size, KeyArt.Dark, this._page == "templates" ? "◀ Write" : "Write ▸", hub.Write.Preset.Short),
                "nav:templates" => KeyArt.Render(size, KeyArt.Dark, "Templates ▸", "SOW · prop · req"),
                "nav:demo" => KeyArt.Render(size, KeyArt.Dark, "Demo ▸"),
                _ => KeyArt.Render(size, KeyArt.Grey, "?"),
            };
        }
    }
}
