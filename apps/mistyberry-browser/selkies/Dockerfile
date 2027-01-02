FROM debian:trixie-slim
# The operator supplies a verified Google Chrome Stable amd64 package.
COPY google-chrome.deb /tmp/google-chrome.deb
COPY selkies.whl /tmp/selkies.whl
RUN apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
      /tmp/google-chrome.deb xvfb x11-xserver-utils pulseaudio pulseaudio-utils ca-certificates \
      fontconfig fonts-noto-cjk fonts-noto-core fonts-noto-mono fonts-noto-color-emoji fonts-dejavu-core fonts-liberation locales tzdata \
      libicu76 libssl3t64 libxtst6 libxfixes3 libxdamage1 libxrandr2 unzip \
    && printf '%s\n' 'zh_CN.UTF-8 UTF-8' 'zh_TW.UTF-8 UTF-8' 'en_US.UTF-8 UTF-8' 'en_GB.UTF-8 UTF-8' >/etc/locale.gen \
    && locale-gen && fc-cache -f \
    && echo '58dbd798a36d83e8ffeb5902ef590e82ec3c1bdba43768294439b0654a3e4182  /tmp/selkies.whl' | sha256sum -c - \
    && unzip -p /tmp/selkies.whl selkies-2.3.2.data/scripts/selkies >/usr/local/bin/selkies \
    && chmod 755 /usr/local/bin/selkies && selkies --version \
    && mkdir /sandbox && rm -rf /var/lib/apt/lists/* /tmp/google-chrome.deb /tmp/selkies.whl
COPY chromium-managed-policy.json /etc/opt/chrome/policies/managed/mistyberry.json
COPY connect.xml /opt/mistyberry-connect/
COPY native.json /etc/opt/chrome/native-messaging-hosts/org.mistyberry.connect.json
COPY --chmod=755 native.pl /usr/local/bin/mistyberry-connect
RUN --mount=type=bind,source=connect.b64,target=/tmp/connect.b64 \
    base64 -d /tmp/connect.b64 >/opt/mistyberry-connect/connect.crx \
    && echo '{"ExtensionInstallBlocklist":["*"]}' >/etc/opt/chrome/policies/managed/mistyberry-extras.json
# Keep DevTools denied by default. CDP must attach to the initial blank tab and web pages.
RUN printf '%s\n' '{"DeveloperToolsAvailabilityAllowlist":["about://*","http://*","https://*"]}' > /etc/opt/chrome/policies/managed/mistyberry-cdp.json
ENV LANG=zh_CN.UTF-8 TZ=Asia/Shanghai
RUN --mount=type=bind,source=netbridge.b64,target=/tmp/netbridge.b64 \
    base64 -d /tmp/netbridge.b64 >/usr/local/bin/mistyberry-browser-netbridge \
    && chmod 755 /usr/local/bin/mistyberry-browser-netbridge
COPY --chmod=755 entrypoint.sh /usr/local/bin/
USER 65534:65534
ENTRYPOINT ["/usr/local/bin/entrypoint.sh"]
