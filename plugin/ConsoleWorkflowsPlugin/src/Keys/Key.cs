namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // One key's behavior and look, independent of where it is placed. The same instance backs both the
    // standalone action (dragged in Options+) and the key on a Console folder page, so state such as
    // "running" or a result flash shows the same everywhere.
    internal abstract class Key
    {
        private (BitmapColor Color, String Line, DateTimeOffset Until)? _flash;

        protected Key(String id, String title)
        {
            this.Id = id;
            this.Title = title;
        }

        public String Id { get; }
        public String Title { get; }

        // Raised when the key needs redrawing. Hosts map it to ActionImageChanged / CommandImageChanged.
        public event Action Changed;

        // Keys that reset or start a scenario: a short press never runs them, only an SDK LongPress does.
        public virtual Boolean HoldToConfirm => false;

        public abstract BitmapImage Draw(StatusHub hub, PluginImageSize size);

        public virtual void Press(StatusHub hub)
        {
        }

        public virtual void LongPress(StatusHub hub)
        {
        }

        // Short press on a hold-to-confirm key: explain, audit, do nothing else.
        public void HoldHint()
        {
            AuditLog.Write($"key:{this.Id}", "ignored", detail: "short press on a long-press key");
            this.Flash(KeyArt.Amber, "hold ⏱", 3);
        }

        protected void Redraw() => this.Changed?.Invoke();

        protected async void Flash(BitmapColor color, String line, Int32 seconds)
        {
            this._flash = (color, line, DateTimeOffset.Now.AddSeconds(seconds));
            this.Redraw();
            await Task.Delay(TimeSpan.FromSeconds(seconds));
            this.Redraw();
        }

        protected Boolean TryDrawFlash(PluginImageSize size, out BitmapImage image)
        {
            if (this._flash is { } f && f.Until > DateTimeOffset.Now)
            {
                image = KeyArt.Render(size, f.Color, this.Title, f.Line);
                return true;
            }
            image = null;
            return false;
        }
    }
}
