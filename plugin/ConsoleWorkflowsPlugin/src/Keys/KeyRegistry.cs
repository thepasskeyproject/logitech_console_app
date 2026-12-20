namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;

    // Every shared key, and the fixed page layouts of the Console folder. Changing a layout here is
    // the whole job of moving a key: reload the plugin and the device shows it (no Options+ step).
    internal sealed class KeyRegistry
    {
        private readonly Dictionary<String, Key> _keys = new();

        public KeyRegistry()
        {
            foreach (var k in new Key[]
            {
                new GitLabKey(), new LlmKey(), new ClaudeKey(), new LogsKey(),
                new WriteLlmKey("rewrite", "Rewrite"), new WriteLlmKey("summarize", "Summarize"), new WriteLlmKey("bullets", "Bullets"),
                new TemplateKey("sow", "SOW"), new TemplateKey("proposal", "Proposal"), new TemplateKey("jobreq", "Job req"),
                new WordCountKey(), new InsertDateKey(),
                new PresenterKey(),
                new ManifestKey("demo-stack", "Demo stack"),
                new ManifestKey("demo-reset", "Reset demo", hold: true),
                new ManifestKey("scenario-ssh", "SSH lab", hold: true, param: "lab-target"),
                new ManifestKey("demo-stop", "Stop + clean"),
                new DashboardKey(), new StepKey(forward: false), new StepKey(forward: true),
            })
            {
                this._keys[k.Id] = k;
            }
        }

        public IEnumerable<Key> All => this._keys.Values;

        public Key Get(String id) => id != null && this._keys.TryGetValue(id, out var k) ? k : null;

        // Page layouts, 9 slots (3x3, left to right, top to bottom). Tokens:
        //   key:<id>   a shared key      nav:<page>  go to a page      nav:exit  close the folder
        //   blank      an empty dark key
        public static readonly IReadOnlyDictionary<String, String[]> Pages = new Dictionary<String, String[]>
        {
            ["home"] = new[] { "key:home.gitlab", "key:home.llm", "key:home.claude", "nav:sessions", "nav:push", "nav:write", "nav:demo", "key:home.logs", "nav:exit" },
            ["write"] = new[] { "key:write.rewrite", "key:write.summarize", "key:write.bullets", "key:write.tpl.sow", "key:write.tpl.proposal", "key:write.tpl.jobreq", "key:write.words", "key:write.date", "nav:home" },
            ["demo"] = new[] { "key:demo.presenter", "key:demo-stack", "key:demo-reset", "key:scenario-ssh", "key:demo-stop", "key:demo.dashboard", "key:demo.prev", "key:demo.next", "nav:home" },
            // "sessions" and "push" are lists (one key per session / repo) built at run time.
        };
    }
}
