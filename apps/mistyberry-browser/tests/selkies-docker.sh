#!/usr/bin/env bash
# Run as a regular user after /browser open. Only Docker inspection needs sudo.
set -euo pipefail
if (( $# > 1 )); then
  echo "Usage: $0 [container-id]" >&2
  exit 2
fi
image="$(sudo docker image inspect --format '{{.Id}}' mistyberry-browser-selkies:0.2.5)"
if (( $# == 0 )); then
  id="$(sudo docker ps --no-trunc -q --filter label=mistyberry.browser.unit --filter "ancestor=$image")"
else
  id="$1"
fi
if [[ ! "$id" =~ ^[0-9a-f]{12,64}$ ]]; then
  echo 'Expected one running session. Use sudo docker ps --filter label=mistyberry.browser.unit and pass the container ID.' >&2
  exit 1
fi
mode="$(sudo docker container inspect "$id" | python3 -c '
import json, re, sys
def check(ok, message):
    if not ok:
        sys.exit("FAIL: " + message)
item, = json.load(sys.stdin)
config = item["Config"]
host = item["HostConfig"]
unit = (config.get("Labels") or {}).get("mistyberry.browser.unit", "")
check(re.fullmatch("[0-9a-f]{24}", unit), "session label")
check(item["State"]["Running"] and item["Image"] == sys.argv[1], "running image")
check(config["User"] == "65534:65534" and not host["Privileged"], "container user")
check(host["NetworkMode"] == "none" and not host["PortBindings"] and not item["NetworkSettings"]["Ports"], "network")
check(host["PidsLimit"] == 768 and not host.get("Devices"), "task limit or devices")
check(host["ReadonlyRootfs"] and host["AutoRemove"], "filesystem or cleanup")
check(not host["CapAdd"] and "ALL" in host["CapDrop"], "capabilities")
options = host["SecurityOpt"]
check("no-new-privileges=true" in options and any(o.startswith("seccomp={") for o in options), "security options")
mode = config["Cmd"][-1]
check(mode in ("personal", "collaboration"), "session mode")
mounts = {m["Destination"]: m for m in item["Mounts"]}
session = mounts["/sandbox"]
check(session["Type"] == "bind" and session["Source"] == "/run/mistyberry-iso/mistyberry-browser/" + unit, "session mount")
extra = mounts.get("/etc/opt/chrome/policies/managed/mistyberry-extras.json")
if extra:
    check(not extra["RW"] and extra["Type"] == "bind" and extra["Source"].endswith("/sandbox-ro/chrome-web-store.json"), "read-only store policy")
check(len(mounts) == len(item["Mounts"]) == (3 if mode == "personal" else 2) + int(bool(extra)), "mount count")
portal = mounts["/usr/local/bin/mistyberry-browser-portal"]
check(not portal["RW"] and portal["Type"] == "bind" and portal["Source"].endswith("/sandbox-ro/mistyberry-browser-portal"), "read-only portal")
if mode == "personal":
    helper = mounts["/usr/local/bin/mistyberry-browser-netbridge"]
    check(not helper["RW"] and helper["Type"] == "bind" and helper["Source"].endswith("/sandbox-ro/mistyberry-browser-netbridge"), "read-only window bridge")
print(mode)
' "$image")"
# Docker needs PID to filter the process list. Never print command lines or URLs.
sudo docker top "$id" -eo pid,comm,args | python3 -c '
import sys
main = []
bridge = []
names = set()
for line in sys.stdin:
    parts = line.split()
    if len(parts) < 3 or not parts[0].isdigit():
        continue
    name, args = parts[1], parts[2:]
    names.add(name)
    if args[0].split("/")[-1] == "mistyberry-browser-netbridge":
        bridge.append(args)
    if name == "chrome" and "--user-data-dir=/sandbox/profile" in args and not any(a.startswith("--type=") for a in args):
        main.append(args)
for name in ("pulseaudio", "Xvfb", "selkies", "chrome"):
    if name not in names:
        sys.exit("FAIL: " + name + " process missing")
personal = sys.argv[1] == "personal"
if len(bridge) != 1 or ("--window-sock" in bridge[0]) != personal or ("--cdp-sock" in bridge[0]) == personal:
    sys.exit("FAIL: session bridge does not match session mode")
if len(main) != 1 or "--no-sandbox" in main[0] or "--disable-extensions" in main[0]:
    sys.exit("FAIL: expected one sandboxed Chrome browser")
debug = [arg for arg in main[0] if arg.startswith("--remote-debugging")]
if debug != (["--remote-debugging-pipe"] if sys.argv[1] == "collaboration" else []):
    sys.exit("FAIL: Chrome debugging options do not match session mode")
' "$mode"
sudo docker exec "$id" bash -ec 'for i in {1..120}; do test ! -f /tmp/mistyberry-connect-ready || exit 0; sleep 0.2; done; echo "FAIL: Connect did not start" >&2; exit 1'
echo "PASS: ${id:0:12} runs Xvfb, Selkies and Chrome in $mode mode with session isolation."
