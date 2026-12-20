#!/usr/bin/env bash
# Install (or remove) the console-status hook for Claude Code in WSL.
#
#   bash hooks/install.sh --dry-run     show what would change, change nothing
#   bash hooks/install.sh               install
#   bash hooks/install.sh --uninstall   remove our hook entries (keeps everything else)
#
# Safe by construction:
#   * Backs up ~/.claude/settings.json to settings.json.bak.<epoch> before any write.
#   * Only ADDS entries whose command mentions console-status.py; never edits or removes others.
#   * Idempotent: running it twice changes nothing the second time.
#   * Validates the merged JSON before replacing the file (atomic rename).
set -euo pipefail

MODE="${1:-install}"
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
HOOK_DST="$HOME/.claude/hooks/console-status.py"
CONF="$HOME/.claude/hooks/console-status.conf"
SETTINGS="${CLAUDE_SETTINGS_FILE:-$HOME/.claude/settings.json}"   # override only for testing

win_profile="$(cd /mnt/c && cmd.exe /c 'echo %USERPROFILE%' 2>/dev/null | tr -d '\r')"
STATUS_DIR="$(wslpath -u "$win_profile")/ConsoleActions/status/sessions"

echo "hook:       $HOOK_DST"
echo "status dir: $STATUS_DIR"
echo "settings:   $SETTINGS"

if [ "$MODE" = "install" ]; then
  mkdir -p "$(dirname "$HOOK_DST")" "$STATUS_DIR"
  install -m 0755 "$HERE/console-status.py" "$HOOK_DST"
  printf 'STATUS_DIR=%s\n' "$STATUS_DIR" > "$CONF"
fi

python3 - "$SETTINGS" "$MODE" <<'PY'
import json, os, shutil, sys, time

path, mode = sys.argv[1], sys.argv[2]
MARK = "console-status.py"
CMD = "python3 $HOME/.claude/hooks/console-status.py 2>/dev/null || true"
EVENTS = ["SessionStart", "UserPromptSubmit", "Notification", "PostToolUse", "Stop", "SessionEnd"]

with open(path, encoding="utf-8") as f:
    settings = json.load(f)
before = json.dumps(settings, sort_keys=True)
hooks = settings.setdefault("hooks", {})

def ours(group):
    return any(MARK in h.get("command", "") for h in group.get("hooks", []))

changed = []
for ev in EVENTS:
    groups = hooks.get(ev, [])
    if mode == "--uninstall":
        kept = [g for g in groups if not ours(g)]
        if len(kept) != len(groups):
            changed.append(ev)
        groups = kept
    elif not any(ours(g) for g in groups):
        changed.append(ev)
        entry = {"hooks": [{"type": "command", "command": CMD, "timeout": 5}]}
        if ev == "PostToolUse":
            entry = {"matcher": "*", **entry}
        groups.append(entry)
    if groups:
        hooks[ev] = groups
    else:
        hooks.pop(ev, None)

if not hooks:
    settings.pop("hooks", None)
if json.dumps(settings, sort_keys=True) == before:
    print("settings.json: no change needed")
    sys.exit(0)

verb = "remove from" if mode == "--uninstall" else "add to"
print(f"will {verb}: {', '.join(changed)}")
if mode == "--dry-run":
    print("dry run: settings.json not modified")
    sys.exit(0)

backup = f"{path}.bak.{int(time.time())}"
shutil.copy2(path, backup)
tmp = f"{path}.tmp.{os.getpid()}"
with open(tmp, "w", encoding="utf-8") as f:
    json.dump(settings, f, indent=2, ensure_ascii=False)
    f.write("\n")
with open(tmp, encoding="utf-8") as f:
    json.load(f)  # refuse to install anything that doesn't parse
os.replace(tmp, path)
print(f"settings.json updated (backup: {backup})")
PY
