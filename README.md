# MX Console Workflows

A Logi Actions SDK plugin (C#, .NET 10) that turns the Logitech MX Creative Console into a
control surface for Claude Code sessions running in WSL, plus allowlisted local scripts.

- `plugin/`: the plugin (`ConsoleWorkflowsPlugin/src`) and its security tests (`.../tests`)
- `actions/`: allowlisted scripts, `manifest.json` (with pinned SHA-256 hashes) and `deploy.ps1`
- `hooks/`: the Claude Code hook that publishes session state, plus its installer
- `config/`: `console.example.json` (copy it to `%USERPROFILE%\ConsoleActions\config\console.local.json`)
- `profiles/`: exported Options+ `.lp5` profiles (Phase 4)
- `docs/layout.md`: what goes on each screen

## How the WSL side and the console line up

Claude Code runs in WSL (Windows Terminal tabs); Logi Plugin Service runs on Windows. They meet in
one folder on the Windows drive, because Windows file watchers can't see inside the WSL filesystem:

```
WSL claude session --hook--> /mnt/c/Users/<you>/ConsoleActions/status/sessions/<session>.json
                                          |
Windows plugin <-- FileSystemWatcher -----+  -> "Claude needs you" key + Claude Sessions screen
```

States: `needs-permission` / `needs-input` (amber), `done` = your turn (blue), `working`, `ready`.
Worktrees (`~/repo-branch`) map back to their repo; the key shows the worktree name.

## Install

Windows (PowerShell):

```powershell
dotnet tool install --global LogiPluginTool          # once
cd plugin\ConsoleWorkflowsPlugin\src; dotnet build   # builds + links + reloads the plugin
cd ..\tests; dotnet run                              # security tests: must print ALL PASSED
cd ..\..\..; .\actions\deploy.ps1                    # copies allowlisted scripts to ConsoleActions
copy config\console.example.json $env:USERPROFILE\ConsoleActions\config\console.local.json  # then edit
```

WSL:

```bash
bash hooks/install.sh --dry-run   # shows what it would add to ~/.claude/settings.json
bash hooks/install.sh             # backs up settings.json, adds the hook entries
bash hooks/install.sh --uninstall # removes only this hook's entries
```

Then in Options+, open the Keypad or Dialpad, find **Console Workflows** under Installed Plugins
and drag keys onto your pages (see `docs/layout.md`).

## Security model

- **Allowlist only.** Keys run only scripts listed in `%USERPROFILE%\ConsoleActions\actions\manifest.json`.
  On every press the plugin re-reads the manifest and checks that:
  - the script name is a bare file name (no paths)
  - the runner is from a closed set (`powershell` or `wsl-bash`)
  - every argument is a static, character-restricted value from the manifest
  - the file's SHA-256 matches the hash pinned in the manifest

  The file stays write-locked from the hash check until the process exits. No shell strings, and no
  command text from config, the clipboard or an LLM.
- **Hash-pinned scripts.** Editing a script changes its hash, and the plugin refuses to run it until
  `tools/pin-hashes.ps1` re-pins it. That change shows up in the git diff of `manifest.json`.
  `.gitattributes` stops git from rewriting script bytes.
- **One run per action.** Presses while an action is running are ignored and audited.
- **Audit log.** Every press, refusal, run and exit code goes to `ConsoleActions\logs\audit-YYYY-MM.jsonl`;
  full script output goes to `logs\runs\`.
- **No input injection.** Focusing a Claude session only brings Windows Terminal forward. The plugin
  never sends keystrokes, so it can't approve or answer a prompt.
- **Local only.** Ollama must be a loopback URL (others are ignored). There are no cloud calls and no
  secrets in the plugin or its config.
- **The hook can't steer Claude.** It always exits 0, prints nothing and writes atomically. It records
  only repo, worktree and branch names, a state word and the short notification text, never prompts,
  tool input or file contents.
- **Work details stay local.** GitLab host, repo names and lab hosts live only in `*.local.json`
  (gitignored).

## Adding an action

1. Put the script in `actions/` (`.ps1` for powershell, `.sh` for wsl-bash).
2. Add an entry to `actions/manifest.json` (`id`, `label`, `script`, `runner`, `args`, `timeoutSeconds`).
3. Run `tools/pin-hashes.ps1`, review `git diff`, then run `actions/deploy.ps1`.
4. Rebuild or reload the plugin. The action appears as "Run: <label>" under Actions in Options+.

A script can set the key's one-word failure reason by printing `REASON: <word>`.
