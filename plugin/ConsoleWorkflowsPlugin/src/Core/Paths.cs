namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.IO;

    // Every file the plugin reads or writes lives under one root:
    //   %USERPROFILE%\ConsoleActions\
    //     actions\           allowlisted scripts + manifest.json (deployed from the repo's /actions)
    //     config\            console.local.json (work-specific values; never in the repo)
    //     logs\              audit-YYYY-MM.jsonl + runs\<timestamp>-<action>.log
    //     status\sessions\   one JSON file per Claude Code session, written by the WSL hook
    internal static class Paths
    {
        // Fixed for the plugin. Only the test harness (same assembly via file links) points it elsewhere;
        // there is deliberately no config file or environment variable that can move it.
        public static String Root { get; internal set; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ConsoleActions");

        public static String Actions => Path.Combine(Root, "actions");
        public static String Manifest => Path.Combine(Actions, "manifest.json");
        public static String Config => Path.Combine(Root, "config");
        public static String LocalConfig => Path.Combine(Config, "console.local.json");
        public static String Logs => Path.Combine(Root, "logs");
        public static String RunLogs => Path.Combine(Logs, "runs");
        public static String Sessions => Path.Combine(Root, "status", "sessions");

        public static void EnsureCreated()
        {
            foreach (var dir in new[] { Actions, Config, Logs, RunLogs, Sessions })
            {
                Directory.CreateDirectory(dir);
            }
        }

        // C:\Users\x\ConsoleActions\actions\a.sh -> /mnt/c/Users/x/ConsoleActions/actions/a.sh
        public static String ToWslPath(String windowsPath)
        {
            var full = Path.GetFullPath(windowsPath);
            if (full.Length < 3 || full[1] != ':' || full[2] != '\\')
            {
                throw new ArgumentException("Only drive-letter paths can be mapped into WSL.", nameof(windowsPath));
            }
            return "/mnt/" + Char.ToLowerInvariant(full[0]) + full.Substring(2).Replace('\\', '/');
        }
    }
}
