#!/bin/bash
# Prepare the signed, text-only USTAR context for the Docker stream SDK.
set -euo pipefail
output=$(realpath -m "$1")
cd "$(dirname "$0")"
context=$(mktemp -d)
trap 'rm -rf -- "$context"' EXIT
cp entrypoint.sh ../server/SandboxAssets/chromium-managed-policy.json "$context/"
base64 ../netbridge/bin/Release/net11.0/linux-x64/publish/harbor-browser-netbridge >"$context/netbridge.b64"
{
  cat <<'ONLINE'
FROM debian:trixie-slim@sha256:faa19aad47c2bab02ff384beff2e98af8a452d6a089015a639b502e123d48979
ADD --checksum=sha256:41145cd1d7b45a1e6138cb5dd57af3ceadd500693c011638c9befc8be8cede84 https://dl.google.com/linux/chrome/deb/pool/main/g/google-chrome-stable/google-chrome-stable_159.0.8154.112-1_amd64.deb /tmp/google-chrome.deb
ADD --checksum=sha256:58dbd798a36d83e8ffeb5902ef590e82ec3c1bdba43768294439b0654a3e4182 https://files.pythonhosted.org/packages/54/f7/b833046cc18fa9a42d015d8b3e1b9093b576aebb74a8e385715ade49d338/selkies-2.3.2-py3-none-manylinux_2_17_x86_64.whl /tmp/selkies.whl
ONLINE
  # Share the same dependencies and managed policies as the local build.
  sed -n '/^RUN apt-get /,/^COPY --chmod=755 /{ /^COPY --chmod=755 /!p; }' Dockerfile
  cat <<'ONLINE'
RUN --mount=type=bind,source=netbridge.b64,target=/tmp/netbridge.b64 base64 -d /tmp/netbridge.b64 >/usr/local/bin/harbor-browser-netbridge && chmod 755 /usr/local/bin/harbor-browser-netbridge
COPY --chmod=755 entrypoint.sh /usr/local/bin/
USER 65534:65534
ENTRYPOINT ["/usr/local/bin/entrypoint.sh"]
ONLINE
} >"$context/Dockerfile"
tar --format=ustar --mtime=@0 --owner=0 --group=0 --numeric-owner --mode=0644 -cf "$output" -C "$context" Dockerfile entrypoint.sh chromium-managed-policy.json netbridge.b64
