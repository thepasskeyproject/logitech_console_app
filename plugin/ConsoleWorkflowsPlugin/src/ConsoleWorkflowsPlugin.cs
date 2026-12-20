namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // Universal plugin: its keys work whatever app is in front. Options+ "Adapt to App" profiles
    // decide which page shows when (see docs/layout.md); the plugin supplies the live keys.
    public class ConsoleWorkflowsPlugin : Plugin
    {
        public override Boolean UsesApplicationApiOnly => true;

        public override Boolean HasNoApplication => true;

        internal StatusHub Hub { get; private set; }

        // Shared key logic: the same instances back standalone actions and the Console folder.
        internal KeyRegistry Keys { get; } = new();

        public ConsoleWorkflowsPlugin()
        {
            PluginLog.Init(this.Log);
            PluginResources.Init(this.Assembly);
        }

        public override void Load()
        {
            try
            {
                Paths.EnsureCreated();
                this.Hub = new StatusHub();
                AuditLog.Write("plugin:load", "ok", detail: this.Hub.Config.Error);
                this.UpdatePluginStatus();
                this.Hub.ProbesChanged += this.UpdatePluginStatus;
            }
            catch (Exception ex)
            {
                PluginLog.Error($"Plugin load failed: {ex.GetType().Name}");
                this.OnPluginStatusChanged(Loupedeck.PluginStatus.Error, $"Console Workflows failed to start ({ex.GetType().Name}); see {Paths.Root}");
            }
        }

        public override void Unload()
        {
            AuditLog.Write("plugin:unload", "ok");
            this.Hub?.Dispose();
            this.Hub = null;
        }

        // Surface setup problems in Options+ instead of failing silently.
        private void UpdatePluginStatus()
        {
            var cfgError = this.Hub?.Config.Error;
            ScriptRunner.LoadManifest(out var manifestError);
            var problems = new[] { cfgError, manifestError }.Where(p => p != null).ToArray();
            if (problems.Length == 0)
            {
                this.OnPluginStatusChanged(Loupedeck.PluginStatus.Normal, null);
            }
            else
            {
                this.OnPluginStatusChanged(Loupedeck.PluginStatus.Warning, $"Setup incomplete: {String.Join(", ", problems)} (see {Paths.Root})");
            }
        }
    }
}
