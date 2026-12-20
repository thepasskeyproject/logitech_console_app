namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // Base for keys that redraw when the shared status changes.
    public abstract class HubCommand : PluginDynamicCommand
    {
        private Boolean _subscribed;

        protected HubCommand(String displayName, String description, String groupName)
            : base(displayName, description, groupName, DeviceType.All)
        {
        }

        internal StatusHub Hub
        {
            get
            {
                var hub = (this.Plugin as ConsoleWorkflowsPlugin)?.Hub;
                if (hub != null && !this._subscribed)
                {
                    this._subscribed = true;
                    hub.ProbesChanged += () => this.ActionImageChanged();
                    hub.Sessions.Changed += () => this.ActionImageChanged();
                }
                return hub;
            }
        }

        protected static BitmapImage NotReady(PluginImageSize size, String title) =>
            KeyArt.Render(size, KeyArt.Grey, title, "starting");
    }
}
