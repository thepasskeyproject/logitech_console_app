namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.IO;
    using System.Net;
    using System.Text.Json;
    using System.Text.RegularExpressions;

    // Which hosts Demo/lab actions may target.
    //
    // The rule is compiled in: a target must be an IPv4 literal in a private lab range (10/8,
    // 172.16/12, 192.168/16). No hostnames (DNS could point them anywhere), no CIDR ranges, no public
    // addresses, at most 16 entries. The specific lab hosts are work-specific, so they live in
    // config\lab.local.json (never in the repo):
    //   { "targets": [ { "id": "lab-ssh", "host": "10.20.0.5" } ], "scenarioTarget": "lab-ssh" }
    // Anything that breaks the rule disables every lab action instead of being skipped silently.
    internal sealed class LabAllowlist
    {
        public const Int32 MaxTargets = 16;
        private static readonly Regex Id = new(@"^[a-z0-9][a-z0-9-]{0,39}$");

        public static String FilePath => Path.Combine(Paths.Config, "lab.local.json");

        public IReadOnlyDictionary<String, String> Targets { get; private init; } = new Dictionary<String, String>();
        public String ScenarioTargetId { get; private init; }
        public String Error { get; private init; }

        public String ScenarioHost => this.ScenarioTargetId != null && this.Targets.TryGetValue(this.ScenarioTargetId, out var h) ? h : null;

        public Boolean Contains(String host) => this.Error == null && host != null && this.Targets.Values.Contains(host);

        public static Boolean IsLabAddress(String host)
        {
            if (host == null || !IPAddress.TryParse(host, out var ip) || ip.ToString() != host)
            {
                return false;
            }
            var b = ip.GetAddressBytes();
            if (b.Length != 4)
            {
                return false;                           // IPv4 only
            }
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168);
        }

        public static LabAllowlist Load()
        {
            if (!File.Exists(FilePath))
            {
                return new LabAllowlist { Error = "no lab list" };
            }
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
                var targets = new Dictionary<String, String>();
                foreach (var t in doc.RootElement.GetProperty("targets").EnumerateArray())
                {
                    var id = t.GetProperty("id").GetString();
                    var host = t.GetProperty("host").GetString();
                    if (id == null || !Id.IsMatch(id) || targets.ContainsKey(id))
                    {
                        return new LabAllowlist { Error = "bad lab target id" };
                    }
                    if (!IsLabAddress(host))
                    {
                        return new LabAllowlist { Error = "lab target not a private IPv4" };
                    }
                    targets[id] = host;
                }
                if (targets.Count == 0 || targets.Count > MaxTargets)
                {
                    return new LabAllowlist { Error = $"lab list needs 1-{MaxTargets} targets" };
                }
                var scenario = doc.RootElement.TryGetProperty("scenarioTarget", out var st) ? st.GetString() : null;
                if (scenario != null && !targets.ContainsKey(scenario))
                {
                    return new LabAllowlist { Error = "scenarioTarget not in targets" };
                }
                return new LabAllowlist { Targets = targets, ScenarioTargetId = scenario };
            }
            catch (Exception ex)
            {
                return new LabAllowlist { Error = $"lab list unreadable ({ex.GetType().Name})" };
            }
        }
    }
}
