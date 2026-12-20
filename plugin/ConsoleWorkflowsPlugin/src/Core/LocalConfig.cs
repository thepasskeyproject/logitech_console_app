namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.IO;
    using System.Text.Json;
    using System.Text.RegularExpressions;

    // Work-specific settings, read from %USERPROFILE%\ConsoleActions\config\console.local.json.
    // The file holds no secrets and no commands: only a hostname, a loopback URL and display hints.
    // Anything invalid falls back to "not configured" rather than to a guess.
    internal sealed class LocalConfig
    {
        private static readonly Regex HostName = new(@"^(?=.{1,253}$)[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*$");
        private static readonly Regex DistroName = new(@"^[A-Za-z0-9._-]{1,64}$");

        public String GitLabHost { get; private set; }          // null = not configured
        public Int32 GitLabPort { get; private set; } = 22;
        public Uri OllamaUrl { get; private set; } = new("http://127.0.0.1:11435");
        public String WslDistro { get; private set; } = "Ubuntu";
        public String[] LabelStripPrefixes { get; private set; } = Array.Empty<String>();
        public String WriteModel { get; private set; } = ModelPolicy.DefaultModel;   // US-made allowlist only
        public Uri DemoDashboardUrl { get; private set; }      // loopback or a private lab IPv4; null = not set up
        public String Error { get; private set; }

        public static LocalConfig Load()
        {
            var cfg = new LocalConfig();
            if (!File.Exists(Paths.LocalConfig))
            {
                cfg.Error = "no console.local.json";
                return cfg;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Paths.LocalConfig));
                var root = doc.RootElement;

                if (root.TryGetProperty("gitlabHost", out var host) && host.GetString() is { } h && HostName.IsMatch(h))
                {
                    cfg.GitLabHost = h;
                }
                if (root.TryGetProperty("gitlabPort", out var port) && port.TryGetInt32(out var p) && p is > 0 and < 65536)
                {
                    cfg.GitLabPort = p;
                }
                // The security model allows localhost Ollama only, so a non-loopback URL is ignored.
                if (root.TryGetProperty("ollamaUrl", out var url)
                    && Uri.TryCreate(url.GetString(), UriKind.Absolute, out var u)
                    && u.IsLoopback && (u.Scheme == "http" || u.Scheme == "https"))
                {
                    cfg.OllamaUrl = u;
                }
                if (root.TryGetProperty("demoDashboardUrl", out var dash))
                {
                    if (Uri.TryCreate(dash.GetString(), UriKind.Absolute, out var du)
                        && (du.Scheme == "http" || du.Scheme == "https")
                        && (du.IsLoopback || LabAllowlist.IsLabAddress(du.Host)))
                    {
                        cfg.DemoDashboardUrl = du;
                    }
                    else
                    {
                        cfg.Error = "demoDashboardUrl must be http(s) on loopback or a lab IPv4";
                    }
                }
                if (root.TryGetProperty("wslDistro", out var distro) && distro.GetString() is { } d && DistroName.IsMatch(d))
                {
                    cfg.WslDistro = d;
                }
                if (root.TryGetProperty("writeModel", out var wm) && wm.GetString() is { } m)
                {
                    if (ModelPolicy.IsAllowed(m))
                    {
                        cfg.WriteModel = m;
                    }
                    else
                    {
                        cfg.Error = "writeModel not on the US-made allowlist";
                    }
                }
                if (root.TryGetProperty("labelStripPrefixes", out var strip) && strip.ValueKind == JsonValueKind.Array)
                {
                    cfg.LabelStripPrefixes = strip.EnumerateArray()
                        .Select(e => e.GetString())
                        .Where(s => !String.IsNullOrEmpty(s) && s.Length <= 40)
                        .ToArray();
                }
            }
            catch (Exception ex)
            {
                cfg.Error = "console.local.json unreadable";
                PluginLog.Warning($"Could not read console.local.json: {ex.GetType().Name}");
            }
            return cfg;
        }

        public String ShortLabel(String name)
        {
            if (String.IsNullOrEmpty(name))
            {
                return "?";
            }
            foreach (var prefix in this.LabelStripPrefixes)
            {
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.Length > prefix.Length)
                {
                    return name.Substring(prefix.Length);
                }
            }
            return name;
        }
    }
}
