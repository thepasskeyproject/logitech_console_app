namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // Standalone action (for dragging single keys in Options+) over the shared keys in KeyRegistry.
    // Each parameter is a shared key id. Everything else lives in the Key classes, so a key behaves
    // the same here and inside the Console folder, including long-press confirmation.
    public abstract class SharedKeyCommand : PluginDynamicCommand
    {
        private Boolean _wired;

        protected SharedKeyCommand(String displayName, String groupName, params (String Id, String Label)[] keys)
            : base()
        {
            this.DisplayName = displayName;
            this.GroupName = groupName;
            foreach (var (id, label) in keys)
            {
                this.AddParameter(id, label, groupName);
            }
        }

        private ConsoleWorkflowsPlugin Owner => this.Plugin as ConsoleWorkflowsPlugin;

        private Key Get(String id)
        {
            var owner = this.Owner;
            if (owner == null) return null;
            if (!this._wired)
            {
                this._wired = true;
                foreach (var k in owner.Keys.All)
                {
                    var keyId = k.Id;
                    k.Changed += () => this.ActionImageChanged(keyId);
                }
                if (owner.Hub != null)
                {
                    owner.Hub.ProbesChanged += () => this.ActionImageChanged();
                    owner.Hub.Sessions.Changed += () => this.ActionImageChanged();
                }
            }
            return owner.Keys.Get(id);
        }

        protected override void RunCommand(String actionParameter)
        {
            var key = this.Get(actionParameter);
            var hub = this.Owner?.Hub;
            if (key == null || hub == null) return;
            if (key.HoldToConfirm) key.HoldHint();
            else key.Press(hub);
        }

        protected override Boolean ProcessButtonEvent2(String actionParameter, DeviceButtonEvent2 buttonEvent)
        {
            if (this.Get(actionParameter) is { HoldToConfirm: true } key
                && buttonEvent.EventType == DeviceButtonEventType.LongPress
                && this.Owner?.Hub is { } hub)
            {
                key.LongPress(hub);
                return true;
            }
            return base.ProcessButtonEvent2(actionParameter, buttonEvent);
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var key = this.Get(actionParameter);
            var hub = this.Owner?.Hub;
            return key == null || hub == null ? KeyArt.Render(imageSize, KeyArt.Grey, key?.Title ?? "?", "starting") : key.Draw(hub, imageSize);
        }
    }
}
