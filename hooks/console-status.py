#!/usr/bin/env python3
"""Claude Code hook: publish this session's state for the MX Creative Console.

Writes one small JSON file per session into the Windows-side status folder
(default /mnt/c/Users/<you>/ConsoleActions/status/sessions/), which the
Console Workflows plugin watches. Windows file watchers can't see changes
inside the WSL filesystem, so the file must live under /mnt/c.

Safety:
  * Always exits 0 and prints nothing: it can never block, approve, deny or
    steer a session, and a failure here is invisible to Claude Code.
  * Records only repo / worktree / branch names, a state word and the short
    notification text (e.g. "Claude needs your permission to use Bash").
    Never prompts, tool input, file contents or transcript paths.
  * Writes atomically (temp file + rename) so the plugin never reads half a file.

Events -> state:
  SessionStart      ready   (also prunes files of sessions that no longer exist)
  UserPromptSubmit  working
  Notification      needs-permission | needs-input
  PostToolUse       working (only if it was waiting: a prompt was answered)
  Stop              done    (finished its turn; your move)
  SessionEnd        file removed
"""
import json
import os
import re
import subprocess
import sys
import time

CONF = os.environ.get("CONSOLE_STATUS_CONF") or os.path.expanduser("~/.claude/hooks/console-status.conf")
SAFE_ID = re.compile(r"^[A-Za-z0-9-]{8,64}$")


def status_dir():
    try:
        with open(CONF, encoding="utf-8") as f:
            for line in f:
                key, _, value = line.strip().partition("=")
                if key == "STATUS_DIR" and value.startswith("/mnt/"):
                    return value
    except OSError:
        pass
    return None


def git(cwd, *args):
    try:
        out = subprocess.run(["git", "-C", cwd, *args], capture_output=True, text=True, timeout=2)
        return out.stdout.strip() if out.returncode == 0 else ""
    except (OSError, subprocess.SubprocessError):
        return ""


def repo_info(cwd):
    """(repo, worktree, branch). A worktree like ~/app-feature-x maps back to repo app."""
    top = git(cwd, "rev-parse", "--show-toplevel")
    if not top:
        name = os.path.basename(os.path.normpath(cwd)) or "?"
        return name, name, ""
    common = git(cwd, "rev-parse", "--path-format=absolute", "--git-common-dir")
    repo = os.path.basename(os.path.dirname(common)) if common.endswith("/.git") else os.path.basename(top)
    branch = git(cwd, "branch", "--show-current") or "detached"
    return repo, os.path.basename(top), branch


def claude_pid():
    """PID of the claude process that ran this hook, so dead sessions can be pruned."""
    pid = os.getppid()
    for _ in range(8):
        try:
            with open(f"/proc/{pid}/comm", encoding="utf-8") as f:
                if f.read().strip() == "claude":
                    return pid
            with open(f"/proc/{pid}/stat", encoding="utf-8") as f:
                pid = int(f.read().rsplit(")", 1)[1].split()[1])
        except (OSError, ValueError, IndexError):
            return None
        if pid <= 1:
            return None
    return None


def read(path):
    try:
        with open(path, encoding="utf-8") as f:
            return json.load(f)
    except (OSError, ValueError):
        return None


def write(path, data):
    tmp = f"{path}.{os.getpid()}.tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(data, f)
    os.replace(tmp, path)


def prune(directory):
    """Drop files left behind by sessions that crashed without a SessionEnd."""
    for name in os.listdir(directory):
        if not name.endswith(".json"):
            continue
        data = read(os.path.join(directory, name)) or {}
        pid = data.get("pid")
        if isinstance(pid, int) and not os.path.exists(f"/proc/{pid}"):
            try:
                os.remove(os.path.join(directory, name))
            except OSError:
                pass


def main():
    directory = status_dir()
    if not directory or not os.path.isdir(directory):
        return
    event = json.load(sys.stdin)
    name = event.get("hook_event_name", "")
    session = str(event.get("session_id", ""))
    if not SAFE_ID.match(session):
        return
    path = os.path.join(directory, session + ".json")
    current = read(path) or {}

    if name == "SessionEnd":
        try:
            os.remove(path)
        except OSError:
            pass
        return

    if name == "PostToolUse":
        # Cheap path, runs after every tool call: only act when a prompt was just answered.
        if not str(current.get("state", "")).startswith("needs-"):
            return
        current.update(state="working", detail="", ts=int(time.time()))
        write(path, current)
        return

    if name == "Notification":
        message = str(event.get("message", ""))[:80]
        kind = str(event.get("notification_type", ""))
        state = "needs-permission" if kind == "permission_prompt" or "permission" in message.lower() else "needs-input"
        detail = message
    elif name == "Stop":
        state, detail = "done", ""
    elif name == "UserPromptSubmit":
        state, detail = "working", ""
    elif name == "SessionStart":
        state, detail = "ready", ""
        prune(directory)
    else:
        return

    cwd = event.get("cwd") or os.getcwd()
    repo, worktree, branch = repo_info(cwd)
    write(path, {
        "v": 1,
        "state": state,
        "detail": detail,
        "repo": repo,
        "worktree": worktree,
        "branch": branch,
        "pid": current.get("pid") or claude_pid(),
        "ts": int(time.time()),
    })


if __name__ == "__main__":
    try:
        main()
    except Exception:  # noqa: BLE001 - a status hook must never disturb the session
        pass
    sys.exit(0)
