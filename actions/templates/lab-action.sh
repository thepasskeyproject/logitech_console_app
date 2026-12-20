#!/usr/bin/env bash
# Template for a Demo/lab key (demo-stack, demo-reset, scenario-ssh, demo-stop).
#
# Copy it to actions/<name>.sh, put YOUR existing, known lab command where marked, add a manifest
# entry, run tools/pin-hashes.ps1 and actions/deploy.ps1. Until then the key shows "not set up".
#
# For a scenario, declare "param": "lab-target" in the manifest. The plugin then passes one IPv4
# address taken from config/lab.local.json, after checking that it is listed and in a private range.
# This script checks again before doing anything, so it is safe even if run by hand.
set -euo pipefail

CONF="${CONSOLE_CONFIG_DIR:-/mnt/c/Users/${WIN_USER:-$(cmd.exe /c 'echo %USERNAME%' 2>/dev/null | tr -d '\r')}/ConsoleActions/config}"
TARGET="${1:-}"

if [ -n "$TARGET" ]; then
  python3 - "$CONF/lab.local.json" "$TARGET" <<'PY' || { echo "REASON: not-lab"; exit 2; }
import ipaddress, json, sys
path, target = sys.argv[1], sys.argv[2]
ip = ipaddress.IPv4Address(target)            # raises on anything that isn't a plain IPv4 literal
private = [ipaddress.ip_network(n) for n in ("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16")]
assert any(ip in n for n in private), "not a private lab address"
hosts = {t["host"] for t in json.load(open(path))["targets"]}
assert target in hosts, "not in lab.local.json"
PY
fi

# ---- your lab command goes here (and nothing that builds a command from input) -------------------
# Examples of the shape, not real commands:
#   docker compose -f "$HOME/<lab-repo>/compose.yaml" up -d          (demo-stack)
#   "$HOME/<lab-repo>/scripts/<existing-scenario>.sh" --target "$TARGET"   (scenario)
echo "REASON: not-set-up"
exit 3
