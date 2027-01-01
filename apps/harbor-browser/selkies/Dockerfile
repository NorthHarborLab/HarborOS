FROM debian:trixie-slim
# The operator supplies a verified Google Chrome Stable amd64 package.
COPY google-chrome.deb /tmp/google-chrome.deb
COPY selkies.whl /tmp/selkies.whl
RUN apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
      /tmp/google-chrome.deb xvfb x11-xserver-utils pulseaudio pulseaudio-utils fonts-noto-cjk ca-certificates \
      libicu76 libssl3t64 libxtst6 libxfixes3 libxdamage1 libxrandr2 unzip \
    && echo '58dbd798a36d83e8ffeb5902ef590e82ec3c1bdba43768294439b0654a3e4182  /tmp/selkies.whl' | sha256sum -c - \
    && unzip -p /tmp/selkies.whl selkies-2.3.2.data/scripts/selkies >/usr/local/bin/selkies \
    && chmod 755 /usr/local/bin/selkies && selkies --version \
    && mkdir /sandbox && rm -rf /var/lib/apt/lists/* /tmp/google-chrome.deb /tmp/selkies.whl
COPY chromium-managed-policy.json /etc/opt/chrome/policies/managed/harbor.json
# Keep DevTools denied by default. CDP must attach to the initial blank tab and web pages.
RUN printf '%s\n' '{"DeveloperToolsAvailabilityAllowlist":["about://*","http://*","https://*"]}' > /etc/opt/chrome/policies/managed/harbor-cdp.json
COPY --chmod=755 harbor-browser-netbridge entrypoint.sh /usr/local/bin/
USER 65534:65534
ENTRYPOINT ["/usr/local/bin/entrypoint.sh"]
