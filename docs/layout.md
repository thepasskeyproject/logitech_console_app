# Console layout

Screens follow what you're doing. Options+ "Adapt to App" profiles switch pages by foreground app
(Windows Terminal, VS Code, Word, Outlook, Teams). Within a profile, use the Keypad page buttons,
and let plugin screens (dynamic folders) open from a key. Home is always one press away.

Colors mean the same thing on every screen:

| Color | Meaning |
|---|---|
| Green | good / in sync / done OK |
| Amber | needs you (permission prompt, question) / uncommitted changes |
| Blue | your turn (Claude finished) / commits ready to push |
| Red | broken or blocked (VPN down, failed run, conflict, secret found) |
| Grey | unavailable or not configured |
| Dark | neutral / working |

## Home (all profiles)

| Key | Action | Status |
|---|---|---|
| 1 | GitLab / VPN | ✅ Phase 1 |
| 2 | Local LLM (model in VRAM on :11435; read-only) | ✅ Phase 1 |
| 3 | Claude needs you: press focuses Windows Terminal | ✅ Phase 1 |
| 4 | Claude Sessions screen (one key per session) | ✅ Phase 1 |
| 5 | Push screen | Phase 1b |
| 6–9 | Build / Demo / Write / Meet profiles | Options+ (Phase 0) |

Dialpad: dial = volume, roller = scroll, buttons = undo, redo, focus mode, lock (Phase 0, built-in actions).

## Claude Sessions screen

One key per live Claude Code session in WSL, most urgent first: needs you, then your turn, then the
rest. Each key shows the worktree with the configured prefix stripped (`myproject_app-feature-x`
becomes `app-feature-x`) and the state, plus the branch when the worktree name doesn't already
say it. Sessions beyond one page spill onto further pages. Sessions started with `claude --bare`
skip hooks, so they don't appear.

## Build (Windows Terminal / VS Code)

Key 8 = Open logs (✅). The others (Claude Code in repo, repo status, push, tests, dev stack, handoff
brief, Ollama model picker) are planned for Phase 1b and Phase 2.

The Ollama model picker must not load a model that would evict one another local-model Claude session
or service is using. Large models can't share the GPU, so the picker will warn first.

## Write (Word, Outlook): Phase 2, built

| Key | Action |
|---|---|
| 1 | **Rewrite** with the active preset (the key shows it) |
| 2 | **Summarize** |
| 3 | **Bullets** |
| 4–6 | Open the SOW, Proposal or Job req template |
| 7 | Word count |
| 8 | Insert today's date |
| 9 | Back to Home |

Dialpad dial: **Write preset** (Tighten, Exec summary, Government formal, Plain English,
Compliance check). Pressing the dial resets it to Tighten. Roller: scroll (built-in).

How keys 1–3 work:

1. In Word, Outlook, OneNote, PowerPoint or Notepad, the key copies your selection. Anywhere else it
   uses what you already copied, and it never sends keystrokes to a terminal.
2. The text goes to Ollama on 127.0.0.1 only, using `writeModel` from `console.local.json`. The
   default is `llama3.1:8b`, and only US-made model families are accepted.
3. The result lands on the clipboard, kept out of Win+V history and cloud sync. Paste it yourself
   with Ctrl+V. Nothing is ever pasted automatically.
4. The key shows `… local`, then `✓ N words`, or a reason: `no text`, `too long`, `LLM down` or
   `timeout`.

If loading the model could push another model out of the GPU, the first press shows amber
`load? GPU`. Press again within 5 seconds to go ahead.

Templates: put `sow`, `proposal` or `jobreq` with the extension `.dotx`, `.docx`, `.md` or `.txt` in
`%USERPROFILE%\ConsoleActions\templates\`. A key shows `add file` until its template is there.

## Push screen (Phase 1b, built): consistent with how you work in WSL

One key per GitLab repo: the label, the branch, then `synced` (green), `N changed` (amber), `↑N` (blue),
`↓N` or `↑N↓N` (red) or `no upstream` (dark). With the VPN down, every key is grey and nothing runs.
A press shows `…` and then ✓ or ✗ with a reason (`VPN`, `ssh key`, `secret?`, `conflict`, `behind`,
`rejected`, `no upstream`). Dialpad buttons: **Push: refresh all** (fetch now) and
**Push: open last log**.

Repos come from `ConsoleActions\config\repos.local.json`: explicit `repos` entries plus an optional
`discoverRoot`. Discovery scans one level deep and keeps only repos whose `origin` is the GitLab host.
It skips worktrees and symlinks.

SSH never prompts. A push uses the agent at `~/.ssh/console-agent.sock` if one holds the GitLab key;
otherwise the key shows `ssh key` and nothing runs.

- Default mode is **`push-only`**: it pushes commits you or your merge script already made. Under the
  convention of the main repos, Claude commits locally and you push from your own terminal. The console key
  is your push, and it never edits `main` directly.
- `commit-and-push` is opt-in per repo in `repos.local.json`.
- Feature worktrees (`~/repo-branch`) are not separate keys. The repo key pushes the main checkout's
  current branch.
