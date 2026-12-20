namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System.Security.Cryptography;
    using System.Text.Json;

    // Acceptance: "A command that isn't in manifest.json cannot be run from any key or config change."
    internal static class Program
    {
        private static Int32 _failed;

        private static async Task<Int32> Main()
        {
            var root = Path.Combine(Path.GetTempPath(), "cw-tests-" + Guid.NewGuid().ToString("N")[..8]);
            Paths.Root = root;
            Paths.EnsureCreated();
            var marker = Path.Combine(root, "pwned.txt");
            try
            {
                var runner = new ScriptRunner(() => new LocalConfig());

                WriteScript("ok.ps1", "Write-Output hi; exit 0");
                WriteScript("fail.ps1", "Write-Output 'REASON: conflict'; exit 3");
                WriteScript("slow.ps1", "Start-Sleep -Seconds 3; exit 0");
                WriteScript("evil.ps1", $"Set-Content '{marker}' x");
                File.WriteAllText(Path.Combine(root, "outside.ps1"), $"Set-Content '{marker}' x");

                WriteManifest(
                    Entry("ok", "ok.ps1"),
                    Entry("fail", "fail.ps1"),
                    Entry("slow", "slow.ps1"),
                    Entry("tampered", "evil.ps1", sha: new String('a', 64)),
                    Entry("traversal", "..\\outside.ps1"),
                    Entry("badrunner", "ok.ps1", runner: "cmd"),
                    Entry("badarg", "ok.ps1", args: new[] { "a; Set-Content pwned x" }),
                    Entry("mismatch-ext", "ok.ps1", runner: "wsl-bash"));

                var listed = ScriptRunner.LoadManifest(out _).Select(a => a.Id).ToArray();
                Check("only valid entries are listed", listed.SequenceEqual(new[] { "ok", "fail", "slow", "tampered" }), String.Join(",", listed));

                var r = await runner.RunAsync("ok");
                Check("allowlisted script runs", r.Ok && r.ExitCode == 0);

                r = await runner.RunAsync("fail");
                Check("failure reports script reason", !r.Ok && r.ExitCode == 3 && r.Reason == "conflict", r.Reason);

                r = await runner.RunAsync("not-in-manifest");
                Check("unknown id refused", !r.Ok && r.Reason == "not allowed");

                foreach (var id in new[] { "traversal", "badrunner", "badarg", "mismatch-ext" })
                {
                    r = await runner.RunAsync(id);
                    Check($"invalid entry '{id}' refused", !r.Ok && r.Reason == "not allowed");
                }

                r = await runner.RunAsync("tampered");
                Check("hash mismatch refused", !r.Ok && r.Reason == "hash");

                // Edit a script after pinning: must refuse.
                File.AppendAllText(Path.Combine(Paths.Actions, "ok.ps1"), $"\nSet-Content '{marker}' x");
                r = await runner.RunAsync("ok");
                Check("script edited after pinning refused", !r.Ok && r.Reason == "hash");

                // Five fast presses = one run.
                var presses = Enumerable.Range(0, 5).Select(_ => runner.RunAsync("slow")).ToArray();
                var results = await Task.WhenAll(presses);
                Check("5 rapid presses -> 1 run", results.Count(x => x.Ok) == 1 && results.Count(x => x.Reason == "busy") == 4);

                // The script file is locked against writes while it runs.
                var running = runner.RunAsync("slow");
                await Task.Delay(500);
                Boolean writeBlocked;
                try { File.AppendAllText(Path.Combine(Paths.Actions, "slow.ps1"), "#"); writeBlocked = false; }
                catch (IOException) { writeBlocked = true; }
                await running;
                Check("script is write-locked during run", writeBlocked);

                Check("no refused script ever executed", !File.Exists(marker));

                // Config: non-loopback Ollama URL and junk hostnames are ignored.
                Directory.CreateDirectory(Paths.Config);
                File.WriteAllText(Paths.LocalConfig, JsonSerializer.Serialize(new { gitlabHost = "evil.com; rm -rf /", ollamaUrl = "http://10.0.0.5:11434", wslDistro = "Ubuntu && calc" }));
                var cfg = LocalConfig.Load();
                Check("bad host rejected", cfg.GitLabHost == null);
                Check("remote Ollama URL rejected", cfg.OllamaUrl.IsLoopback);
                Check("bad distro rejected", cfg.WslDistro == "Ubuntu");

                var audit = File.ReadAllLines(Directory.GetFiles(Paths.Logs, "audit-*.jsonl").Single());
                Check("every attempt audited", audit.Length >= 14, $"{audit.Length} lines");
                Check("audit has refusals", audit.Count(l => l.Contains("\"refused\"")) >= 6);
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { /* best effort */ }
            }

            Console.WriteLine(_failed == 0 ? "ALL PASSED" : $"{_failed} FAILED");
            return _failed == 0 ? 0 : 1;
        }

        private static void WriteScript(String name, String body) => File.WriteAllText(Path.Combine(Paths.Actions, name), body);

        private static Object Entry(String id, String script, String runner = "powershell", String sha = null, String[] args = null)
        {
            var path = Path.Combine(Paths.Actions, script);
            sha ??= File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant() : new String('0', 64);
            return new { id, script, runner, sha256 = sha, args = args ?? Array.Empty<String>(), timeoutSeconds = 20 };
        }

        private static void WriteManifest(params Object[] actions) =>
            File.WriteAllText(Paths.Manifest, JsonSerializer.Serialize(new { actions }));

        private static void Check(String name, Boolean ok, String detail = null)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail == null || ok ? "" : $"  ({detail})")}");
            if (!ok) _failed++;
        }
    }
}
