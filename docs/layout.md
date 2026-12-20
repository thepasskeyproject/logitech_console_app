# Console layout

## Setup: one key

The whole Console is one plugin folder, **Console**. In Options+, drag **Console** (group Home)
onto one key of the default profile. That is the only drag. The plugin draws every page, key and
dial behind it. To move or add a key, edit the page layouts in
`plugin/ConsoleWorkflowsPlugin/src/Keys/KeyRegistry.cs` and reload the plugin.

Pages: **Home**, **Sessions**, **Push**, **Write** (with **Templates**) and **Demo**. On every page,
key 1 is the SDK's own back arrow, so each page has 8 keys (2–9). The arrow closes the whole folder
from any page and doesn't go back one level. To move within the folder, use ⌂ Home (key 9 on every page
except Home) or ◀ Write on Templates. While the folder is open it follows the app in front:

| App in front | Page |
|---|---|
| Word, Outlook, OneNote | Write |
| PowerPoint | Demo |
| Windows Terminal, VS Code | Home |

It switches only when the front app changes, so a page you pick by hand stays put until you
switch to another app.

| Page | Keys 2–9 | Dial |
|---|---|---|
| Home | GitLab, LLM, Claude needs you, Sessions ▸, Push ▸, Write ▸, Demo ▸, Logs | – |
| Write | Rewrite, Summarize, Bullets, Word count, Date, Templates ▸, –, ⌂ Home | preset |
| Templates | SOW, Proposal, Job req, –, –, –, ◀ Write, ⌂ Home | preset |
| Demo | Presenter, Demo stack, Reset (hold), SSH lab (hold), Stop + clean, Dashboard, Next ▶, ⌂ Home | scrub (also steps back) |
| Sessions, Push | one key per session or repo (7), ⌂ Home. With more than 7, key 8 becomes `More ▸` | – |

Every key is also available as a single standalone action: **Home keys**, **Write keys**,
**Demo keys**, the Push and Sessions folders, and the two dial adjustments. Use these if you want
a key outside the folder. They share state with the folder.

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

## Demo: Phase 3, built

| Key | Action | Press |
|---|---|---|
| 1 | Presenter on / off (`presenter-on`, `presenter-off`): notifications off, taskbar auto-hide, optional display layout | single |
| 2 | Launch demo stack (`demo-stack`) | single |
| 3 | **Reset demo** (`demo-reset`) | **long press** |
| 4 | **SSH lab scenario** (`scenario-ssh`), lab allowlist only | **long press** |
| 5 | Stop scenario and clean up (`demo-stop`) | single |
| 6 | Open the live dashboard (`demoDashboardUrl`) | single |
| 7–8 | Next / previous step: Right / Left arrow into PowerPoint or a browser only | single |
| 9 | Back to Home | |

Dial: **Demo scrub**, one arrow key per detent and at most 5 per turn event.

Long-press keys show red `hold`. A short press does nothing except show amber `hold ⏱` and write an
audit entry. Only the SDK's `LongPress` event starts the action. If the device never sends that event,
the key can't fire at all, so it fails closed. Check this on the hardware before relying on it.

Keys 2–5 run manifest actions with those fixed ids. Until you add the script, the key shows grey
`not set up`. Start from `actions/templates/lab-action.sh`, put your existing lab command where it is
marked, add the manifest entry, then run `tools/pin-hashes.ps1` and `actions/deploy.ps1`.

The lab allowlist lives in `config\lab.local.json` (see `config/lab.example.json`). The rule is
compiled in:

- every target must be a private IPv4 literal (10/8, 172.16/12 or 192.168/16)
- no hostnames, ranges or public addresses
- at most 16 targets
- one bad entry disables every lab action

The scenario key passes `scenarioTarget`'s address as a `lab-target` parameter. The runner checks it
three times:

1. it is a listed host
2. it is in a private range, whatever the caller says
3. the script itself checks it again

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
