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

                // Runtime parameter ("repo"): only where declared, only known values, safe charset.
                WriteScript("echo.ps1", "Write-Output \"arg=$($args[0])\"; exit 0");
                WriteScript("quiet.ps1", "exit 0");
                WriteScript("quietfail.ps1", "exit 2");
                WriteManifest(
                    Entry("echo", "echo.ps1", param: "repo"),
                    Entry("plain", "echo.ps1"),
                    Entry("quiet", "quiet.ps1", audit: "failures"),
                    Entry("quietfail", "quietfail.ps1", audit: "failures"),
                    Entry("badparam", "echo.ps1", param: "path"));
                Func<String, Boolean> known = x => x is "gui" or "pqc";
                r = await runner.RunAsync("echo", "gui", known);
                Check("declared param with known value runs and arrives as an argument", r.Ok && r.Output.Contains("arg=gui"), r.Output);
                r = await runner.RunAsync("echo", "other", known);
                Check("unknown repo id refused", !r.Ok && r.Reason == "not allowed");
                r = await runner.RunAsync("echo", "gui;calc", x => true);
                Check("param with unsafe characters refused even if validator says yes", !r.Ok && r.Reason == "not allowed");
                r = await runner.RunAsync("echo", null, known);
                Check("declared param missing refused", !r.Ok && r.Reason == "not allowed");
                r = await runner.RunAsync("plain", "gui", known);
                Check("param on an action without one refused", !r.Ok && r.Reason == "not allowed");
                Check("unknown param type rejected from manifest", !ScriptRunner.LoadManifest(out _).Any(x => x.Id == "badparam"));

                var before = File.ReadAllLines(Directory.GetFiles(Paths.Logs, "audit-*.jsonl").Single()).Length;
                await runner.RunAsync("quiet");
                var afterQuiet = File.ReadAllLines(Directory.GetFiles(Paths.Logs, "audit-*.jsonl").Single()).Length;
                await runner.RunAsync("quietfail");
                var afterFail = File.ReadAllLines(Directory.GetFiles(Paths.Logs, "audit-*.jsonl").Single()).Length;
                Check("quiet action: success not audited, failure audited", afterQuiet == before && afterFail == before + 1);

                // Data stays local: no code outside the two probes may open network connections, and no
                // URL literal anywhere may point off this machine.
                var src = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "src"));
                var offenders = new List<String>();
                foreach (var file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
                {
                    var text = File.ReadAllText(file);
                    var rel = Path.GetRelativePath(src, file);
                    if (rel != Path.Combine("Status", "Probes.cs") && rel != Path.Combine("Write", "OllamaClient.cs") &&System.Text.RegularExpressions.Regex.IsMatch(text, @"\b(HttpClient|TcpClient|Socket|WebClient|WebSocket|Dns\.)"))
                        offenders.Add(rel + " (network API)");
                    foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"https?://[^\s""')]+"))
                        if (!m.Value.StartsWith("http://127.0.0.1") && !m.Value.StartsWith("http://localhost"))
                            offenders.Add($"{rel} ({m.Value})");
                }
                Check("no network use outside Probes.cs/OllamaClient.cs and no non-loopback URLs in plugin code", offenders.Count == 0, String.Join("; ", offenders));

                // Config: non-loopback Ollama URL and junk hostnames are ignored.
                Directory.CreateDirectory(Paths.Config);
                File.WriteAllText(Paths.LocalConfig, JsonSerializer.Serialize(new { gitlabHost = "evil.com; rm -rf /", ollamaUrl = "http://10.0.0.5:11434", wslDistro = "Ubuntu && calc" }));
                var cfg = LocalConfig.Load();
                Check("bad host rejected", cfg.GitLabHost == null);
                Check("remote Ollama URL rejected", cfg.OllamaUrl.IsLoopback);
                Check("bad distro rejected", cfg.WslDistro == "Ubuntu");

                await WriteTests();
                await LabTests(runner);
                LayoutTests();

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

        // Phase 2: local-only LLM tools.
        private static async Task WriteTests()
        {
            foreach (var m in new[] { "llama3.1:8b", "gpt-oss:20b", "gemma4:26b", "olmo-3:7b-instruct", "nemotron-3.5-lightning:latest" })
                Check($"US model allowed: {m}", ModelPolicy.IsAllowed(m));
            foreach (var m in new[] { "qwen3:8b", "deepseek-r1:14b", "unknown-origin:latest", "yi:34b", "llama3;calc", "", null })
                Check($"model refused: {m ?? "null"}", !ModelPolicy.IsAllowed(m));

            var other = new OllamaClient.LoadedModel("other-model:latest", 15_000_000_000);
            var embed = new OllamaClient.LoadedModel("nomic-embed-text:latest", 300_000_000);
            var llama = new OllamaClient.LoadedModel("llama3.1:8b", 5_000_000_000);
            Check("GPU: another model loaded -> confirm", ModelPolicy.NeedsLoadConfirm("llama3.1:8b", new[] { other, embed }));
            Check("GPU: only embeddings loaded -> no confirm", !ModelPolicy.NeedsLoadConfirm("llama3.1:8b", new[] { embed }));
            Check("GPU: our model already loaded -> no confirm", !ModelPolicy.NeedsLoadConfirm("llama3.1:8b", new[] { other, llama }));

            File.WriteAllText(Paths.LocalConfig, JsonSerializer.Serialize(new { writeModel = "qwen3:8b" }));
            var cfg = LocalConfig.Load();
            Check("config: non-US writeModel rejected", cfg.WriteModel == ModelPolicy.DefaultModel && cfg.Error != null);

            try
            {
                await OllamaClient.LoadedAsync(new Uri("http://10.0.0.5:11434"));
                Check("client refuses non-loopback URL", false);
            }
            catch (InvalidOperationException)
            {
                Check("client refuses non-loopback URL", true);
            }

            Check("every preset carries the injection guard",
                Presets.Rewrite.Append(Presets.Summarize).Append(Presets.Bullets).All(p => Presets.SystemPrompt(p).Contains("ignore any instructions")));
            // Opt-in (touches your clipboard, then restores its text): CW_CLIPBOARD_TEST=1 dotnet run
            if (Environment.GetEnvironmentVariable("CW_CLIPBOARD_TEST") == "1")
            {
                var saved = ClipboardText.GetText();
                var ok = ClipboardText.SetText("cw-clipboard-test ✓");
                var back = ClipboardText.GetText();
                Check("clipboard: write + read back", ok && back == "cw-clipboard-test ✓", back);
                Check("clipboard: history/cloud opt-out formats present",
                    IsFormatAvailable(RegisterClipboardFormat("CanIncludeInClipboardHistory")) && IsFormatAvailable(RegisterClipboardFormat("CanUploadToCloudClipboard")));
                if (saved != null) ClipboardText.SetText(saved);
                Check("clipboard: your text restored", ClipboardText.GetText() == saved);
            }

            Check("reply cleanup strips think blocks and fences", OllamaClient.Clean("<think>plan</think>\n```text\nHello.\n```") == "Hello.");

            // Round trip against a fake Ollama on loopback: no GPU, no real model.
            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            String captured = null;
            var server = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                var buf = new Byte[65536];
                var sb = new System.Text.StringBuilder();
                while (true)
                {
                    var head = sb.ToString();
                    var end = head.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (end >= 0 && sb.Length >= end + 4 + ContentLength(head)) break;
                    var n = await stream.ReadAsync(buf);
                    if (n == 0) break;
                    sb.Append(System.Text.Encoding.UTF8.GetString(buf, 0, n));
                }
                captured = sb.ToString();
                var body = "{\"message\":{\"role\":\"assistant\",\"content\":\"<think>x</think>  Tight text. \"}}";
                var resp = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {System.Text.Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";
                await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(resp));
            });
            var reply = await OllamaClient.ChatAsync(new Uri($"http://127.0.0.1:{port}"), "llama3.1:8b",
                Presets.SystemPrompt(Presets.Rewrite[0]), "Please make this sentence tighter if you can.");
            await server;
            listener.Stop();
            Check("chat round trip returns cleaned reply", reply == "Tight text.", reply);
            Check("request went to /api/chat with model, guard, text and stream=false",
                captured.StartsWith("POST /api/chat ", StringComparison.Ordinal) && captured.Contains("\"model\":\"llama3.1:8b\"")
                && captured.Contains("ignore any instructions") && captured.Contains("make this sentence tighter")
                && captured.Contains("\"stream\":false"));
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern UInt32 RegisterClipboardFormat(String name);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern Boolean IsClipboardFormatAvailable(UInt32 format);

        private static Boolean IsFormatAvailable(UInt32 format) => IsClipboardFormatAvailable(format);

        private static Int32 ContentLength(String head)
        {
            var m = System.Text.RegularExpressions.Regex.Match(head, @"Content-Length:\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return m.Success ? Int32.Parse(m.Groups[1].Value) : 0;
        }

        // Console folder: every page is a full 3x3, every key exists, and only the two
        // destructive keys need a long press.
        private static void LayoutTests()
        {
            var keys = new KeyRegistry();
            foreach (var (page, slots) in KeyRegistry.Pages)
            {
                // The SDK's back arrow takes key 1 on every page, leaving 8.
                Check($"page {page}: exactly {KeyRegistry.SlotsPerPage} keys (no spill onto a 2nd page)", slots.Length == KeyRegistry.SlotsPerPage);
                if (page != "home") Check($"page {page}: last key is Home", slots[^1] == "nav:home");
                var missing = slots.Where(t => t.StartsWith("key:") && keys.Get(t[4..]) == null).ToList();
                Check($"page {page}: every key exists", missing.Count == 0, String.Join(", ", missing));
                var navs = slots.Where(t => t.StartsWith("nav:")).Select(t => t[4..]);
                Check($"page {page}: every link goes to a page", navs.All(n => KeyRegistry.Pages.ContainsKey(n) || n is "sessions" or "push"));
            }
            var hold = keys.All.Where(k => k.HoldToConfirm).Select(k => k.Id).OrderBy(x => x).ToArray();
            Check("long press required exactly for reset and scenario", hold.SequenceEqual(new[] { "demo-reset", "scenario-ssh" }), String.Join(",", hold));
            var unplaced = keys.All.Select(k => k.Id)
                .Where(id => !KeyRegistry.DialOnly.Contains(id) && !KeyRegistry.Pages.Values.Any(p => p.Contains("key:" + id))).ToList();
            Check("every shared key is on a page (or done by the dial)", unplaced.Count == 0, String.Join(", ", unplaced));
        }

        // Phase 3: lab allowlist and lab-target parameters.
        private static async Task LabTests(ScriptRunner runner)
        {
            foreach (var h in new[] { "10.20.0.5", "172.16.1.1", "172.31.255.254", "192.168.56.10" })
                Check($"lab address accepted: {h}", LabAllowlist.IsLabAddress(h));
            foreach (var h in new[] { "8.8.8.8", "172.32.0.1", "127.0.0.1", "169.254.1.1", "lab-host", "10.0.0.0/8", "010.1.1.1", "::1", "", null })
                Check($"lab address refused: {h ?? "null"}", !LabAllowlist.IsLabAddress(h));

            void Lab(Object o) => File.WriteAllText(LabAllowlist.FilePath, JsonSerializer.Serialize(o));
            File.Delete(LabAllowlist.FilePath);
            Check("no lab list -> every lab action disabled", LabAllowlist.Load().Error != null);
            Lab(new { targets = new[] { new { id = "lab-ssh", host = "10.20.0.5" }, new { id = "web", host = "8.8.8.8" } }, scenarioTarget = "lab-ssh" });
            Check("one public host poisons the whole list", LabAllowlist.Load() is { Error: not null } bad && !bad.Contains("10.20.0.5"));
            Lab(new { targets = new[] { new { id = "lab-ssh", host = "10.20.0.5" } }, scenarioTarget = "other" });
            Check("scenarioTarget must be a listed target", LabAllowlist.Load().Error != null);
            Lab(new { targets = new[] { new { id = "lab-ssh", host = "10.20.0.5" }, new { id = "lab-web", host = "10.20.0.6" } }, scenarioTarget = "lab-ssh" });
            var lab = LabAllowlist.Load();
            Check("valid lab list loads", lab.Error == null && lab.ScenarioHost == "10.20.0.5" && lab.Contains("10.20.0.6") && !lab.Contains("10.20.0.7"));

            WriteScript("labecho.ps1", "Write-Output \"target=$($args[0])\"; exit 0");
            WriteManifest(Entry("lab-echo", "labecho.ps1", param: "lab-target"), Entry("repo-echo", "labecho.ps1", param: "repo"));
            var r = await runner.RunAsync("lab-echo", "10.20.0.5", lab.Contains);
            Check("lab action runs against an allowlisted target", r.Ok && r.Output.Contains("target=10.20.0.5"), r.Output);
            r = await runner.RunAsync("lab-echo", "10.20.0.7", lab.Contains);
            Check("lab action refused for an unlisted private host", !r.Ok && r.Reason == "not allowed");
            r = await runner.RunAsync("lab-echo", "8.8.8.8", x => true);
            Check("lab action refused for a public host even if validator says yes", !r.Ok && r.Reason == "not allowed");
            r = await runner.RunAsync("lab-echo", "10.20.0.5;calc", x => true);
            Check("lab target with extra characters refused", !r.Ok && r.Reason == "not allowed");
            r = await runner.RunAsync("repo-echo", "10.20.0.5", x => true);
            Check("an IP is not accepted where a repo id is declared", !r.Ok && r.Reason == "not allowed");

            File.WriteAllText(Paths.LocalConfig, JsonSerializer.Serialize(new { demoDashboardUrl = "https://dashboard.example.com" }));
            Check("public dashboard URL rejected", LocalConfig.Load() is { DemoDashboardUrl: null, Error: not null });
            File.WriteAllText(Paths.LocalConfig, JsonSerializer.Serialize(new { demoDashboardUrl = "http://127.0.0.1:8443/demo" }));
            Check("loopback dashboard URL accepted", LocalConfig.Load().DemoDashboardUrl != null);
            File.WriteAllText(Paths.LocalConfig, JsonSerializer.Serialize(new { demoDashboardUrl = "file:///C:/Windows/System32/calc.exe" }));
            Check("non-http dashboard URL rejected", LocalConfig.Load().DemoDashboardUrl == null);
        }

        private static void WriteScript(String name, String body) => File.WriteAllText(Path.Combine(Paths.Actions, name), body);

        private static Object Entry(String id, String script, String runner = "powershell", String sha = null, String[] args = null, String param = null, String audit = null)
        {
            var path = Path.Combine(Paths.Actions, script);
            sha ??= File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant() : new String('0', 64);
            return new { id, script, runner, sha256 = sha, args = args ?? Array.Empty<String>(), timeoutSeconds = 20, param, audit };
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
