#!/usr/bin/env bash
# Push screen backend, run in WSL by the Console Workflows plugin (allowlisted + hash-pinned).
#
#   repos.sh status [--fetch]   JSON status of every configured repo (read-only; --fetch updates remote refs)
#   repos.sh push <repo-id>     the one-press push flow for one repo
#
# Config (on the Windows side, next to this script's folder):
#   ../config/console.local.json   gitlabHost, labelStripPrefixes
#   ../config/repos.local.json     {"repos":[{"id","label","path","mode"}], "discoverRoot": "/home/you"}
# A repo id only ever selects an entry from that file; paths never come from the command line.
#
# Push flow (stops at the first problem, prints "REASON: <word>" for the key, exits non-zero):
#   1. refuse: detached HEAD, rebase/merge in progress, no upstream, remote not on the GitLab host
#   2. reach the remote (ls-remote)          -> "VPN" / "ssh key"
#   3. fetch
#   4. commit-and-push mode only, if dirty: stage what .gitignore allows, secret-scan the staged
#      diff (unstage + "secret?" on a hit), commit "console push: <id> <yyyy-mm-dd HH:mm>"
#   5. behind: rebase onto upstream (refused if the tree is dirty); conflict -> abort, "conflict"
#   6. secret-scan every outgoing commit     -> "secret?"
#   7. git push <remote> HEAD:<upstream branch>   never --force, never creates an upstream
# SSH: BatchMode, so it never prompts. Uses the agent at ~/.ssh/console-agent.sock if one is
# running with the key loaded; otherwise git's own default (which fails closed -> "ssh key").
exec python3 - "$(dirname "$(readlink -f "$0")")" "$@" <<'PY'
import datetime, fcntl, glob, json, os, re, shutil, subprocess, sys, time
from urllib.parse import urlparse

HERE, ARGS = sys.argv[1], sys.argv[2:]
CONFIG_DIR = os.environ.get("CONSOLE_CONFIG_DIR") or os.path.normpath(os.path.join(HERE, "..", "config"))
TEST_ALLOW_LOCAL = os.environ.get("CONSOLE_TEST_ALLOW_LOCAL") == "1"   # test suite only: local bare remotes
REPO_ID = re.compile(r"^[a-z0-9][a-z0-9_-]{0,39}$")
MODES = ("push-only", "commit-and-push")


def stop(reason, code):
    print(f"REASON: {reason}")
    sys.exit(code)


def load(name):
    try:
        with open(os.path.join(CONFIG_DIR, name), encoding="utf-8-sig") as f:
            return json.load(f)
    except (OSError, ValueError):
        return {}


def run(cmd, cwd=None, env=None, timeout=60, input=None):
    try:
        return subprocess.run(cmd, cwd=cwd, env=env, input=input, capture_output=True, text=True,
                              timeout=timeout, errors="replace")
    except subprocess.TimeoutExpired:
        return subprocess.CompletedProcess(cmd, 124, "", "timeout")


def git(repo, *args, env=None, timeout=60, input=None):
    return run(["git", "-C", repo, *args], env=env, timeout=timeout, input=input)


def out(repo, *args, env=None):
    p = git(repo, *args, env=env)
    return p.stdout.strip() if p.returncode == 0 else ""


def ssh_env():
    env = dict(os.environ)
    sock = os.path.expanduser("~/.ssh/console-agent.sock")
    if os.path.exists(sock):
        env["SSH_AUTH_SOCK"] = sock
    env["GIT_SSH_COMMAND"] = "ssh -o BatchMode=yes -o ConnectTimeout=10"
    env["GIT_TERMINAL_PROMPT"] = "0"
    return env


def remote_host(url):
    if re.match(r"^[A-Za-z][A-Za-z0-9+.-]*://", url):
        return (urlparse(url).hostname or "").lower(), urlparse(url).scheme
    m = re.match(r"^(?:[^@/]+@)?([^:/]+):(?!/)", url)        # scp-like git@host:group/repo.git
    return (m.group(1).lower(), "ssh") if m else ("", "local")


def remote_allowed(url, host):
    h, scheme = remote_host(url)
    if scheme in ("local", "file"):
        return TEST_ALLOW_LOCAL
    return bool(host) and h == host.lower() and scheme in ("ssh", "https")


def web_url(url, host):
    h, scheme = remote_host(url)
    if not h or h != (host or "").lower():
        return None
    path = urlparse(url).path if "://" in url else url.split(":", 1)[1]
    path = re.sub(r"\.git$", "", path.strip("/"))
    return f"https://{h}/{path}" if re.match(r"^[A-Za-z0-9._/-]+$", path) else None


def strip_label(name, prefixes):
    for p in prefixes:
        if name.lower().startswith(p.lower()) and len(name) > len(p):
            return name[len(p):]
    return name


def repos():
    console, cfg = load("console.local.json"), load("repos.local.json")
    host = console.get("gitlabHost") or ""
    prefixes = [p for p in console.get("labelStripPrefixes", []) if isinstance(p, str)]
    found, seen = [], set()

    def add(rid, label, path, mode):
        if not (isinstance(rid, str) and REPO_ID.match(rid)) or rid in {r["id"] for r in found}:
            return
        if not (isinstance(path, str) and os.path.isabs(path) and ".." not in path.split("/")):
            return
        real = os.path.realpath(path)
        if real in seen or not os.path.isdir(os.path.join(real, ".git")):   # .git file = worktree: skipped
            return
        origin = out(real, "remote", "get-url", "origin")
        if not origin or not remote_allowed(origin, host):
            return                                                       # other remotes are never shown
        seen.add(real)
        found.append({"id": rid, "label": (label or rid)[:16], "path": real,
                      "mode": mode if mode in MODES else "push-only", "web": web_url(origin, host)})

    for r in cfg.get("repos", []):
        if isinstance(r, dict):
            add(r.get("id"), r.get("label"), r.get("path"), r.get("mode"))

    root = cfg.get("discoverRoot")
    if isinstance(root, str) and os.path.isabs(root) and os.path.isdir(root):
        for name in sorted(os.listdir(root)):
            if os.path.islink(os.path.join(root, name)):
                continue                       # aliases (e.g. ~/app -> ~/app_main): the real name wins
            rid = re.sub(r"[^a-z0-9_-]", "-", strip_label(name, prefixes).lower())[:40].strip("-_")
            add(rid, strip_label(name, prefixes), os.path.join(root, name), "push-only")
    return found, host


def git_dir_state(repo):
    gd = out(repo, "rev-parse", "--absolute-git-dir")
    for marker, word in (("rebase-merge", "rebasing"), ("rebase-apply", "rebasing"), ("MERGE_HEAD", "merging")):
        if gd and os.path.exists(os.path.join(gd, marker)):
            return word
    return None


def upstream(repo, branch):
    remote = out(repo, "config", f"branch.{branch}.remote")
    merge = out(repo, "config", f"branch.{branch}.merge")
    return (remote, merge) if remote and merge.startswith("refs/heads/") else (None, None)


def counts(repo):
    p = out(repo, "rev-list", "--left-right", "--count", "HEAD...@{u}")
    try:
        ahead, behind = (int(x) for x in p.split())
        return ahead, behind
    except ValueError:
        return 0, 0


def dirty_count(repo):
    p = git(repo, "status", "--porcelain")
    return len([l for l in p.stdout.splitlines() if l.strip()]) if p.returncode == 0 else 0


def status(fetch):
    found, host = repos()
    env = ssh_env()
    result = []
    for r in found:
        repo = r["path"]
        info = {k: r[k] for k in ("id", "label", "mode", "web")}
        if fetch:
            f = git(repo, "fetch", "--quiet", "origin", env=env, timeout=40)
            info["fetchError"] = None if f.returncode == 0 else ("ssh key" if "denied" in f.stderr.lower() else "fetch")
        branch = out(repo, "symbolic-ref", "--short", "-q", "HEAD")
        info["branch"] = branch or "detached"
        info["dirty"] = dirty_count(repo)
        info["ahead"], info["behind"] = counts(repo) if branch and upstream(repo, branch)[0] else (0, 0)
        op = git_dir_state(repo)
        if op:
            state = op
        elif not branch:
            state = "detached"
        elif not upstream(repo, branch)[0]:
            state = "no-upstream"
        elif info["ahead"] and info["behind"]:
            state = "diverged"
        elif info["behind"]:
            state = "behind"
        elif info["dirty"]:
            state = "dirty"
        elif info["ahead"]:
            state = "ahead"
        else:
            state = "clean"
        info["state"] = state
        result.append(info)
    print(json.dumps({"ts": int(time.time()), "repos": result}))


def scanner():
    native = shutil.which("gitleaks")
    if native:
        return [native]
    # The Windows gitleaks (winget) via WSL interop, for the Windows user that owns this script's folder.
    m = re.match(r"^(/mnt/[a-z]/Users/[^/]+)/", HERE + "/")
    if m:
        hits = sorted(glob.glob(m.group(1) + "/AppData/Local/Microsoft/WinGet/Packages/Gitleaks.Gitleaks_*/gitleaks.exe"))
        if hits:
            return [hits[0]]
    return None


def secret_scan(text):
    """True = clean. Fails closed: no scanner or a scanner error stops the push."""
    if not text.strip():
        return True
    cmd = scanner()
    if not cmd:
        stop("no scanner", 9)
    p = run(cmd + ["stdin", "--no-banner", "--redact", "--exit-code", "1"], input=text, timeout=120)
    if p.returncode == 0:
        return True
    if p.returncode == 1:
        print("gitleaks findings (redacted):\n" + p.stdout[-4000:] + p.stderr[-2000:])
        return False
    print(p.stderr[-2000:])
    stop("scan error", 9)


def push(rid):
    if not REPO_ID.match(rid or ""):
        stop("bad id", 2)
    found, host = repos()
    r = next((x for x in found if x["id"] == rid), None)
    if not r:
        stop("unknown", 2)
    repo, env = r["path"], ssh_env()

    # One push at a time, whatever starts it.
    lock = open(os.path.join("/tmp", f"console-push-{os.getuid()}.lock"), "w")
    try:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except OSError:
        stop("busy", 3)

    print(f"repo {rid}: {repo} ({r['mode']})")
    if git_dir_state(repo):
        stop(git_dir_state(repo), 3)
    branch = out(repo, "symbolic-ref", "--short", "-q", "HEAD")
    if not branch:
        stop("detached", 3)
    remote, merge = upstream(repo, branch)
    if not remote:
        stop("no upstream", 4)
    for kind in ([], ["--push"]):
        url = out(repo, "remote", "get-url", *kind, remote)
        if not url or not remote_allowed(url, host):
            stop("remote?", 5)

    reach = git(repo, "ls-remote", "--heads", remote, env=env, timeout=30)
    if reach.returncode != 0:
        err = reach.stderr.lower()
        print(reach.stderr[-1000:])
        stop("ssh key" if ("denied" in err or "publickey" in err) else "VPN", 6 if "denied" in err else 10)

    f = git(repo, "fetch", "--quiet", remote, env=env, timeout=60)
    if f.returncode != 0:
        print(f.stderr[-1000:])
        stop("fetch", 7)

    dirty = dirty_count(repo)
    if r["mode"] == "commit-and-push" and dirty:
        if git(repo, "add", "-A").returncode != 0:
            stop("stage", 11)
        if not secret_scan(git(repo, "diff", "--cached", "--no-color", "--no-ext-diff").stdout):
            git(repo, "reset", "-q")
            stop("secret?", 8)
        msg = f"console push: {rid} {datetime.datetime.now():%Y-%m-%d %H:%M}"
        c = git(repo, "commit", "-q", "-m", msg, timeout=120)          # the repo's own commit hooks still run
        if c.returncode != 0:
            print(c.stdout[-1000:] + c.stderr[-1000:])
            git(repo, "reset", "-q")
            stop("commit", 11)
        dirty = dirty_count(repo)

    ahead, behind = counts(repo)
    if behind:
        if dirty:
            stop("behind", 12)                                         # never rebase over uncommitted work
        rb = git(repo, "rebase", "-q", "@{u}", timeout=120)
        if rb.returncode != 0:
            git(repo, "rebase", "--abort")
            print(rb.stdout[-1000:] + rb.stderr[-1000:])
            stop("conflict", 13)
        ahead, behind = counts(repo)

    if ahead == 0:
        print("nothing to push")
        sys.exit(0)

    if not secret_scan(git(repo, "log", "-p", "--no-color", "--no-ext-diff", "@{u}..HEAD").stdout):
        stop("secret?", 8)

    p = git(repo, "push", "--porcelain", remote, f"HEAD:{merge}", env=env, timeout=120)
    print(p.stdout[-2000:] + p.stderr[-2000:])
    if p.returncode != 0:
        stop("rejected" if "rejected" in (p.stdout + p.stderr).lower() else "push failed", 14)
    print(f"pushed {ahead} commit(s) to {remote}/{merge[len('refs/heads/'):]}")
    sys.exit(0)


if ARGS[:1] == ["status"]:
    status("--fetch" in ARGS[1:])
elif ARGS[:1] == ["push"] and len(ARGS) == 2:
    push(ARGS[1])
else:
    stop("usage", 2)
PY
