#!/usr/bin/env bash
# Run as a regular user after /browser open. Only Docker inspection needs sudo.
set -euo pipefail
if (( $# > 1 )); then
  echo "Usage: $0 [container-id]" >&2
  exit 2
fi
image="$(sudo docker image inspect --format '{{.Id}}' harbor-browser-selkies:0.2.0)"
if (( $# == 0 )); then
  id="$(sudo docker ps --no-trunc -q --filter label=harbor.browser.unit --filter "ancestor=$image")"
else
  id="$1"
fi
if [[ ! "$id" =~ ^[0-9a-f]{12,64}$ ]]; then
  echo 'Expected one running session. Use sudo docker ps --filter label=harbor.browser.unit and pass the container ID.' >&2
  exit 1
fi
sudo docker container inspect "$id" | python3 -c '
import json, re, sys
def check(ok, message):
    if not ok:
        sys.exit("FAIL: " + message)
item, = json.load(sys.stdin)
config = item["Config"]
host = item["HostConfig"]
unit = (config.get("Labels") or {}).get("harbor.browser.unit", "")
check(re.fullmatch("[0-9a-f]{24}", unit), "session label")
check(item["State"]["Running"] and item["Image"] == sys.argv[1], "running image")
check(config["User"] == "65534:65534" and not host["Privileged"], "container user")
check(host["NetworkMode"] == "none" and not host["PortBindings"] and not item["NetworkSettings"]["Ports"], "network")
check(host["ReadonlyRootfs"] and host["AutoRemove"], "filesystem or cleanup")
check(not host["CapAdd"] and "ALL" in host["CapDrop"], "capabilities")
options = host["SecurityOpt"]
check("no-new-privileges=true" in options and any(o.startswith("seccomp={") for o in options), "security options")
mounts = item["Mounts"]
check(len(mounts) == 1 and mounts[0]["Type"] == "bind" and mounts[0]["Destination"] == "/sandbox"
      and mounts[0]["Source"] == "/run/harbor-iso/harbor-browser/" + unit, "session mount")
' "$image"
names="$(sudo docker top "$id" -eo pid,comm | awk '{print $2}')"
for name in Xvfb selkies chrome; do
  if ! grep -Fxq "$name" <<<"$names"; then
    echo "FAIL: $name process missing" >&2
    exit 1
  fi
done
echo "PASS: ${id:0:12} runs Xvfb, Selkies and Chrome with session isolation."
