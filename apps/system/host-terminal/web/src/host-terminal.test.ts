import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import {
  encodeAppIntent,
  parseAppIntent,
  setDesktopLocale,
  type DesktopRemoteHostItem,
  type DesktopRemoteHostProbeResult,
  type DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";
import { afterEach, describe, expect, it, vi } from "vitest";
import { operationMessage } from "./operationMessages";
import {
  buildLocalUserTabPresentation,
  buildOpenRemoteFilesIntent,
  buildTagsFromGroupAndExtra,
  buildTerminalTicketInput,
  classifyProbeStatusTone,
  computeSudoRemainingSeconds,
  createEmptyRemoteHostDraft,
  draftFromRemoteHost,
  executeWithSudoAutoElevation,
  extractCwdDisplayName,
  extractHostGroups,
  filterRemoteHosts,
  findRemoteHostById,
  formatCountdownMmSs,
  formatHostEndpoint,
  groupRemoteHosts,
  isRemoteHostDraftEqual,
  normalizeTerminalCwd,
  parseHostTerminalIntent,
  resolveHostGroup,
  resolveRemoteFilesTargetFromTab,
  toCreateRemoteHostInput,
  toUpdateRemoteHostInput,
  validateRemoteHostDraft,
} from "./definitions/hostHelpers";
import {
  canSendTerminalInput,
  clampTerminalFontSize,
  classifyProbeTofuPrompt,
  createInitialTerminalSessionState,
  decodeServerFrame,
  encodeClientFrame,
  extractSshFingerprintFromText,
  isUntrustedHostKeyError,
  reduceTerminalServerFrame,
  shouldSendResizeFrame,
} from "./definitions/terminalProtocol";
import { getTerminalTheme } from "./definitions/terminalTheme";
import { useTerminalTabs } from "./useTerminalTabs";

function sampleHost(overrides: Partial<DesktopRemoteHostItem> = {}): DesktopRemoteHostItem {
  return {
    id: "188000000000000101",
    name: "Prod-DB-01",
    host: "10.99.0.21",
    port: 22,
    username: "ubuntu",
    authType: "private-key",
    secretReference: "secrets/ssh/prod-db-key",
    passphraseSecretReference: null,
    pinnedFingerprint: "SHA256:AbCdEfGhIjKlMnOpQrStUvWxYz0123456789ABCDEFG",
    defaultCwd: "/var/lib/postgresql",
    defaultShell: "/bin/bash",
    tags: ["生产集群", "postgresql"],
    description: "核心生产库主节点",
    lastProbedAt: "2026-12-19T12:00:00Z",
    lastProbeStatus: "healthy",
    lastOsSummary: "Ubuntu 24.04.1 LTS · 6.8.0-49-generic",
    version: 3,
    createdAt: "2026-12-19T10:00:00Z",
    updatedAt: "2026-12-19T12:00:00Z",
    ...overrides,
  };
}

describe("WebSocket JSON frame codec & terminal state machine", () => {
  it("encodes outbound input, clamped resize, and ping JSON frames accurately", () => {
    expect(JSON.parse(encodeClientFrame({ type: "input", data: "ls -la\r" }))).toEqual({
      type: "input",
      data: "ls -la\r",
    });

    expect(JSON.parse(encodeClientFrame({ type: "resize", cols: 4, rows: 999 }))).toEqual({
      type: "resize",
      cols: 10,
      rows: 500,
    });

    expect(JSON.parse(encodeClientFrame({ type: "ping", timestamp: 1734600000123 }))).toEqual({
      type: "ping",
      timestamp: 1734600000123,
    });
  });

  it("decodes valid inbound server frames and safely rejects malformed payloads", () => {
    expect(
      decodeServerFrame(
        JSON.stringify({
          type: "ready",
          cols: 132,
          rows: 40,
          shell: "/bin/bash",
          title: "hope@host",
        }),
      ),
    ).toEqual({
      type: "ready",
      cols: 132,
      rows: 40,
      shell: "/bin/bash",
      title: "hope@host",
    });

    expect(
      decodeServerFrame(JSON.stringify({ type: "output", data: "\u001b[32mok\u001b[0m" })),
    ).toEqual({
      type: "output",
      data: "\u001b[32mok\u001b[0m",
    });

    expect(
      decodeServerFrame(JSON.stringify({ type: "exit", exitCode: 130, signal: "SIGINT" })),
    ).toEqual({
      type: "exit",
      exitCode: 130,
      signal: "SIGINT",
    });

    expect(
      decodeServerFrame(
        JSON.stringify({ type: "error", code: "ssh_unreachable", message: "连接超时" }),
      ),
    ).toEqual({
      type: "error",
      code: "ssh_unreachable",
      message: "连接超时",
    });

    expect(decodeServerFrame(JSON.stringify({ type: "pong", timestamp: 1000 }))).toEqual({
      type: "pong",
      timestamp: 1000,
    });

    expect(decodeServerFrame("not-json")).toBeNull();
    expect(decodeServerFrame("[]")).toBeNull();
    expect(decodeServerFrame(JSON.stringify({ type: "unknown" }))).toBeNull();
    expect(decodeServerFrame(JSON.stringify({ type: "output", data: 123 }))).toBeNull();
  });

  it("transitions terminal session state across ready, pong RTT, exit, and error frames", () => {
    let state = createInitialTerminalSessionState({ title: "ubuntu@Prod-DB-01" });
    expect(state.status).toBe("connecting");
    expect(canSendTerminalInput(state.status)).toBe(false);

    state = reduceTerminalServerFrame(
      state,
      { type: "ready", cols: 140, rows: 36, shell: "/bin/zsh", title: "ubuntu@Prod-DB-01" },
      2000,
    );
    expect(state.status).toBe("connected");
    expect(state.cols).toBe(140);
    expect(state.rows).toBe(36);
    expect(state.activeShell).toBe("/bin/zsh");
    expect(canSendTerminalInput(state.status)).toBe(true);

    state = reduceTerminalServerFrame(state, { type: "pong", timestamp: 1982 }, 2000);
    expect(state.latencyMs).toBe(18);

    state = reduceTerminalServerFrame(state, { type: "exit", exitCode: 0, signal: null }, 2500);
    expect(state.status).toBe("exited");
    expect(state.exitCode).toBe(0);
    expect(canSendTerminalInput(state.status)).toBe(false);
  });

  it("guards resize emission, clamps font size 12px-18px, and switches Fluent Light / Charcoal Dark palettes", () => {
    expect(shouldSendResizeFrame({ cols: 120, rows: 32 }, { cols: 120, rows: 32 })).toBe(false);
    expect(shouldSendResizeFrame({ cols: 120, rows: 32 }, { cols: 132, rows: 38 })).toBe(true);
    expect(shouldSendResizeFrame({ cols: 120, rows: 32 }, { cols: 0, rows: 0 })).toBe(false);

    expect(clampTerminalFontSize(9)).toBe(12);
    expect(clampTerminalFontSize(15)).toBe(15);
    expect(clampTerminalFontSize(24)).toBe(18);

    const light = getTerminalTheme("light");
    const dark = getTerminalTheme("dark");
    expect(light.background).not.toBe(dark.background);
    expect(light.foreground).not.toBe(dark.foreground);
  });
});

describe("Remote Linux host grouping and multi-dimensional filtering", () => {
  const hosts: DesktopRemoteHostItem[] = [
    sampleHost(),
    sampleHost({
      id: "188000000000000102",
      name: "Stage-App-02",
      host: "10.99.1.15",
      port: 2222,
      username: "deploy",
      tags: ["测试环境", "k8s"],
      lastProbeStatus: "untrusted_key",
      lastOsSummary: "Debian GNU/Linux 12 (bookworm)",
    }),
    sampleHost({
      id: "188000000000000103",
      name: "Jumpbox",
      host: "bastion.mistyberry.internal",
      port: 22,
      username: "ops",
      tags: [],
      lastProbeStatus: null,
      lastOsSummary: null,
    }),
  ];

  it("resolves host groups, preserves group + extra tags round-trip, and buckets hosts", () => {
    expect(resolveHostGroup(hosts[0]!)).toBe("生产集群");
    expect(resolveHostGroup(hosts[2]!)).toBe("未分组");

    const groups = extractHostGroups(hosts);
    expect(groups).toEqual(["测试环境", "生产集群", "未分组"]);

    const buckets = groupRemoteHosts(hosts);
    expect(buckets.map((b) => `${b.group}:${b.items.length}`)).toEqual([
      "测试环境:1",
      "生产集群:1",
      "未分组:1",
    ]);

    const draft = draftFromRemoteHost(hosts[0]!);
    expect(draft.group).toBe("生产集群");
    expect(draft.extraTagsText).toBe("postgresql");
    expect(buildTagsFromGroupAndExtra(draft.group, draft.extraTagsText)).toEqual([
      "生产集群",
      "postgresql",
    ]);
  });

  it("filters hosts by group and keyword across name, user@host:port, tags, and OS summary", () => {
    expect(filterRemoteHosts(hosts, { group: "测试环境" })).toHaveLength(1);
    expect(filterRemoteHosts(hosts, { search: "deploy@10.99.1.15:2222" })[0]?.id).toBe(
      "188000000000000102",
    );
    expect(filterRemoteHosts(hosts, { search: "bookworm" })[0]?.name).toBe("Stage-App-02");
    expect(filterRemoteHosts(hosts, { search: "postgresql" })[0]?.name).toBe("Prod-DB-01");
    expect(formatHostEndpoint(hosts[1]!)).toBe("deploy@10.99.1.15:2222");
    expect(classifyProbeStatusTone("healthy")).toBe("success");
    expect(classifyProbeStatusTone("untrusted_key")).toBe("warning");
    expect(classifyProbeStatusTone("unreachable")).toBe("danger");
  });
});

describe("TOFU host key fingerprint verification flow & Sudo auto-elevation", () => {
  it("classifies first-time untrusted host key and mismatched fingerprint from probe results", () => {
    const unpinnedHost = sampleHost({ pinnedFingerprint: null });
    const untrustedProbe: DesktopRemoteHostProbeResult = {
      reachable: true,
      authenticated: false,
      trustedHostKey: false,
      serverFingerprint: "SHA256:9x8y7z6w5v4u3t2s1r0qPONMLKJIHGFEDCBA9876543",
      pinnedFingerprint: null,
      hostKeyAlgorithm: "ssh-ed25519",
      osPrettyName: null,
      kernelVersion: null,
      architecture: null,
      uptimeSummary: null,
      loadAverage: null,
      latencyMs: 12,
      errorCode: "ssh_host_key_untrusted",
      message: "首次连接主机，请核验并信任主机公钥指纹",
    };

    const tofu = classifyProbeTofuPrompt(unpinnedHost, untrustedProbe);
    expect(tofu).not.toBeNull();
    expect(tofu?.mismatch).toBe(false);
    expect(tofu?.serverFingerprint).toBe("SHA256:9x8y7z6w5v4u3t2s1r0qPONMLKJIHGFEDCBA9876543");
    expect(tofu?.hostKeyAlgorithm).toBe("ssh-ed25519");

    const pinnedHost = sampleHost({
      pinnedFingerprint: "SHA256:OLD_PINNED_FINGERPRINT_1234567890",
    });
    const mismatchProbe: DesktopRemoteHostProbeResult = {
      ...untrustedProbe,
      pinnedFingerprint: pinnedHost.pinnedFingerprint,
      errorCode: "ssh_host_key_mismatch",
    };
    const mismatchPrompt = classifyProbeTofuPrompt(pinnedHost, mismatchProbe);
    expect(mismatchPrompt?.mismatch).toBe(true);
    expect(mismatchPrompt?.pinnedFingerprint).toBe("SHA256:OLD_PINNED_FINGERPRINT_1234567890");
  });

  it("detects untrustedHostKey / ssh_host_key_untrusted WebSocket error frames and extracts SHA-256 fingerprint", () => {
    expect(isUntrustedHostKeyError("untrustedHostKey", "Host key untrusted")).toEqual({
      untrusted: true,
      mismatch: false,
    });

    const initial = createInitialTerminalSessionState({ title: "ubuntu@Node-01" });
    const next = reduceTerminalServerFrame(initial, {
      type: "error",
      code: "ssh_host_key_untrusted",
      message:
        "远程主机公钥指纹 SHA256:nThbg6kXUpJWGl7E1IGOCspRomTxdCARLviKw6E5SY8 (ssh-ed25519) 尚未确认信任",
    });

    expect(next.status).toBe("untrusted-key");
    expect(next.keyMismatch).toBe(false);
    expect(next.untrustedFingerprint).toBe("SHA256:nThbg6kXUpJWGl7E1IGOCspRomTxdCARLviKw6E5SY8");
    expect(next.untrustedKeyAlgorithm).toBe("ssh-ed25519");

    const mismatchExtract = extractSshFingerprintFromText(
      "远程主机公钥指纹校验失败! 期望: SHA256:AAAA1111BBBB2222CCCC3333, 实际: SHA256:ZZZZ9999YYYY8888XXXX7777",
    );
    expect(mismatchExtract.fingerprint).toBe("SHA256:ZZZZ9999YYYY8888XXXX7777");
  });

  it("auto-elevates Sudo before privileged terminal creation and retries on expired session 403", async () => {
    const elevatedStatus: DesktopSudoStatus = {
      allowSudo: true,
      isSuperAdmin: true,
      elevated: true,
      elevatedUntil: new Date(Date.now() + 300_000).toISOString(),
      remainingSeconds: 300,
      requireMfa: false,
      hostAgentConnected: true,
    };

    expect(computeSudoRemainingSeconds(elevatedStatus)).toBeGreaterThan(290);
    expect(formatCountdownMmSs(125)).toBe("02:05");

    const requestElevation = vi.fn(async () => elevatedStatus);
    let attempts = 0;
    const ticketId = await executeWithSudoAutoElevation({
      isCurrentlyElevated: () => true,
      requestElevation,
      reason: "签发 Sudo 终端票据",
      operation: async () => {
        attempts += 1;
        if (attempts === 1) {
          throw Object.assign(new Error("需要 Sudo 提权"), {
            status: 403,
            code: "sudo_elevation_required",
          });
        }
        return "ticket_ok";
      },
    });

    expect(ticketId).toBe("ticket_ok");
    expect(requestElevation).toHaveBeenCalledTimes(1);
  });
});

describe("Remote host 2-column form validation and DTO mapping", () => {
  it("rejects option-injection hostnames, invalid ports, invalid Linux usernames, and plaintext keys", () => {
    const invalidDraft = {
      ...createEmptyRemoteHostDraft(),
      name: "",
      host: "-oProxyCommand=evil",
      port: "70000",
      username: "123-bad-user",
      secretReference: "-----BEGIN OPENSSH PRIVATE KEY-----",
      defaultCwd: "relative/path",
    };

    const errors = validateRemoteHostDraft(invalidDraft);
    expect(errors.name).toBeTruthy();
    expect(errors.host).toBeTruthy();
    expect(errors.port).toBeTruthy();
    expect(errors.username).toBeTruthy();
    expect(errors.secretReference).toBeTruthy();
    expect(errors.defaultCwd).toBeTruthy();
  });

  it("validates legal secret vault references and maps create/update DTOs cleanly", () => {
    const validDraft = {
      ...createEmptyRemoteHostDraft("secrets/ssh/id_ed25519"),
      name: "Edge-Gateway-01",
      group: "边缘节点",
      extraTagsText: "nginx, gateway",
      host: "10.99.8.10",
      port: "2222",
      username: "mistyberry_ops",
      authType: "private-key" as const,
      passphraseSecretReference: "secrets/ssh/id_ed25519_pass",
      defaultCwd: "/etc/nginx",
      defaultShell: "/bin/bash",
      description: "边缘接入网关",
    };

    expect(validateRemoteHostDraft(validDraft)).toEqual({});
    expect(isRemoteHostDraftEqual(validDraft, { ...validDraft })).toBe(true);

    const createDto = toCreateRemoteHostInput(validDraft);
    expect(createDto).toEqual({
      name: "Edge-Gateway-01",
      host: "10.99.8.10",
      port: 2222,
      username: "mistyberry_ops",
      authType: "private-key",
      secretReference: "secrets/ssh/id_ed25519",
      passphraseSecretReference: "secrets/ssh/id_ed25519_pass",
      defaultCwd: "/etc/nginx",
      defaultShell: "/bin/bash",
      tags: ["边缘节点", "nginx", "gateway"],
      description: "边缘接入网关",
    });

    const updateDto = toUpdateRemoteHostInput({ ...validDraft, id: "101", version: 5 });
    expect(updateDto.version).toBe(5);

    expect(
      validateRemoteHostDraft({
        ...validDraft,
        secretReference: "ssh/id_ed25519",
        passphraseSecretReference: "ssh/id_ed25519_pass",
      }),
    ).toEqual({});
    expect(
      validateRemoteHostDraft({
        ...validDraft,
        secretReference: "personal:ssh/test_key",
        passphraseSecretReference: "personal:ssh/test_pass",
      }),
    ).toEqual({});
    expect(
      validateRemoteHostDraft({
        ...validDraft,
        secretReference: "service:ssh/prod_key",
        passphraseSecretReference: "",
      }),
    ).toEqual({});
    expect(
      validateRemoteHostDraft({
        ...validDraft,
        secretReference: "",
      }).secretReference,
    ).toBeTruthy();
    expect(
      validateRemoteHostDraft({
        ...validDraft,
        secretReference: "../id_ed25519",
      }).secretReference,
    ).toBeTruthy();
    for (const invalidScoped of [
      "personal:",
      "service:",
      "personal:../escape",
      "personal:/ssh/test_key",
      "unknown:ssh/test_key",
      "personal:service:ssh/test_key",
    ]) {
      expect(
        validateRemoteHostDraft({
          ...validDraft,
          secretReference: invalidScoped,
        }).secretReference,
      ).toBeTruthy();
    }
  });
});

describe("Cross-app Intent handling & custom local terminal cwd presentation", () => {
  it("formats local terminal tab title as '本地 · <DirName>' when custom cwd is provided and forwards cwd to createTicket payload", () => {
    expect(normalizeTerminalCwd("/home/hope/development/MistyBerry///")).toBe(
      "/home/hope/development/MistyBerry",
    );
    expect(normalizeTerminalCwd("/")).toBe("/");
    expect(extractCwdDisplayName("/home/hope/development/MistyBerry")).toBe("MistyBerry");
    expect(extractCwdDisplayName("/")).toBe("/");

    const customMeta = buildLocalUserTabPresentation({
      customCwd: "/home/hope/development/MistyBerry/",
      localUsername: "hope",
      localHomePath: "/home/hope",
    });
    expect(customMeta).toEqual({
      title: "本地 · MistyBerry",
      subtitle: "/home/hope/development/MistyBerry",
      tooltip: "本地 · MistyBerry (/home/hope/development/MistyBerry)",
      cwd: "/home/hope/development/MistyBerry",
    });

    const defaultMeta = buildLocalUserTabPresentation({
      localUsername: "hope",
      localHomePath: "/home/hope",
    });
    expect(defaultMeta.title).toBe("hope@localhost");
    expect(defaultMeta.cwd).toBe("/home/hope");
    expect(defaultMeta.tooltip).toContain("本地 · hope");

    const localTicketInput = buildTerminalTicketInput(
      {
        kind: "local-user",
        cwd: customMeta.cwd,
        shell: "/bin/bash",
      },
      { cols: 120, rows: 34 },
    );
    expect(localTicketInput).toEqual({
      targetKind: "local",
      sudo: false,
      cwd: "/home/hope/development/MistyBerry",
      shell: "/bin/bash",
      cols: 120,
      rows: 34,
    });
  });

  it("parses open-local-cwd and open-remote-host intents and matches remote host by id", () => {
    const cwdParams = encodeAppIntent({
      intent: "open-local-cwd",
      cwd: "/home/hope/development/MistyBerry",
    });
    expect(parseHostTerminalIntent(cwdParams)).toEqual({
      intent: "open-local-cwd",
      cwd: "/home/hope/development/MistyBerry",
    });

    const remoteParams = encodeAppIntent({
      intent: "open-remote-host",
      hostId: "188000000000000101",
    });
    expect(parseHostTerminalIntent(remoteParams)).toEqual({
      intent: "open-remote-host",
      hostId: "188000000000000101",
    });

    // Unrelated intents or invalid payloads safely return null
    expect(
      parseHostTerminalIntent(encodeAppIntent({ intent: "reveal-path", path: "/var/log" })),
    ).toBeNull();
    expect(parseHostTerminalIntent({ intent: "open-local-cwd", cwd: "   " })).toBeNull();
    expect(parseHostTerminalIntent(null)).toBeNull();

    const catalog = [
      sampleHost({ id: "188000000000000101", name: "Prod-DB-01" }),
      sampleHost({ id: "188000000000000102", name: "Stage-App-02" }),
    ];
    expect(findRemoteHostById(catalog, "188000000000000102")?.name).toBe("Stage-App-02");
    expect(findRemoteHostById(catalog, "non-existent")).toBeUndefined();
  });

  it("parses open-remote-files as an inbound intent and builds targets for the integrated SFTP dock", () => {
    const hostWithCwd = sampleHost({
      id: "188000000000000101",
      defaultCwd: "/var/lib/postgresql",
    });
    const hostWithoutCwd = sampleHost({
      id: "188000000000000102",
      defaultCwd: null,
    });

    const intentWithCwd = buildOpenRemoteFilesIntent(hostWithCwd);
    expect(intentWithCwd).toEqual({
      intent: "open-remote-files",
      hostId: "188000000000000101",
      remotePath: "/var/lib/postgresql",
    });
    expect(parseAppIntent(encodeAppIntent(intentWithCwd))).toEqual(intentWithCwd);
    expect(parseHostTerminalIntent(encodeAppIntent(intentWithCwd))).toEqual(intentWithCwd);

    const localOnlyIntent = encodeAppIntent({
      intent: "open-remote-files",
      localPath: "/home/hope/builds",
    });
    expect(parseHostTerminalIntent(localOnlyIntent)).toEqual({
      intent: "open-remote-files",
      localPath: "/home/hope/builds",
    });

    const intentWithoutCwd = buildOpenRemoteFilesIntent(hostWithoutCwd);
    expect(intentWithoutCwd).toEqual({
      intent: "open-remote-files",
      hostId: "188000000000000102",
    });
    expect("remotePath" in intentWithoutCwd).toBe(false);

    expect(
      resolveRemoteFilesTargetFromTab(
        { kind: "local-user", remoteHostId: undefined, cwd: "/home/hope" },
        [hostWithCwd],
      ),
    ).toBeNull();
    expect(
      resolveRemoteFilesTargetFromTab(
        { kind: "remote-ssh", remoteHostId: "188000000000000101", cwd: "/tmp" },
        [hostWithCwd],
      ),
    ).toEqual({
      id: "188000000000000101",
      defaultCwd: "/var/lib/postgresql",
    });
    expect(
      resolveRemoteFilesTargetFromTab(
        { kind: "remote-ssh", remoteHostId: "188000000000000999", cwd: "/srv/data" },
        [hostWithCwd],
      ),
    ).toEqual({
      id: "188000000000000999",
      defaultCwd: "/srv/data",
    });
  });
});

afterEach(() => {
  setDesktopLocale();
});

describe("Windows 11 Fluent Design CSS & Vue token hygiene", () => {
  it("contains zero hardcoded hex, rgb(), or hsl() colors and zero redundant <h1> headers in .vue and .css files", () => {
    const srcRoot = fileURLToPath(new URL(".", import.meta.url));
    const collected: string[] = [];

    const walk = (dir: string): void => {
      for (const entry of readdirSync(dir, { withFileTypes: true })) {
        const full = resolve(dir, entry.name);
        if (entry.isDirectory()) {
          walk(full);
        } else if (entry.name.endsWith(".vue") || entry.name.endsWith(".css")) {
          collected.push(full);
        }
      }
    };
    walk(srcRoot);
    expect(collected.length).toBeGreaterThanOrEqual(6);

    const forbiddenColorPattern = /#[0-9a-fA-F]{3,8}\b|\brgba?\s*\(|\bhsla?\s*\(/;
    for (const filePath of collected) {
      const text = readFileSync(filePath, "utf8");
      expect(text, `Hardcoded color found in ${filePath}`).not.toMatch(forbiddenColorPattern);
      if (filePath.endsWith(".vue")) {
        expect(text, `Redundant <h1> header found in ${filePath}`).not.toMatch(/<h1[\s>]/i);
      }
    }
  });

  it("enforces zero in-page FeedbackToast, banners, inline notices, or window.alert/confirm across all production source files", () => {
    const srcRoot = fileURLToPath(new URL(".", import.meta.url));
    const prodFiles: string[] = [];

    const walk = (dir: string): void => {
      for (const entry of readdirSync(dir, { withFileTypes: true })) {
        const full = resolve(dir, entry.name);
        if (entry.isDirectory()) {
          walk(full);
        } else if (
          (entry.name.endsWith(".vue") ||
            entry.name.endsWith(".css") ||
            entry.name.endsWith(".ts")) &&
          !entry.name.endsWith(".test.ts")
        ) {
          prodFiles.push(full);
        }
      }
    };
    walk(srcRoot);

    const forbiddenFeedbackPattern =
      /FeedbackToast|useToastFeedback|window\.alert|window\.confirm|banner|inline-notice|pane-notice|role="alert"/i;
    for (const filePath of prodFiles) {
      const text = readFileSync(filePath, "utf8");
      expect(text, `Forbidden in-page alert/banner token in ${filePath}`).not.toMatch(
        forbiddenFeedbackPattern,
      );
    }
  });

  it("wires SDK 1.2.0 collapsible 52px icon rail, AppPageTransition, useAppLoading, and bilingual operationMessages", () => {
    const srcRoot = fileURLToPath(new URL(".", import.meta.url));
    const appVue = readFileSync(resolve(srcRoot, "App.vue"), "utf8");
    const sidebarVue = readFileSync(resolve(srcRoot, "components/HostSidebar.vue"), "utf8");
    const styleCss = readFileSync(resolve(srcRoot, "style.css"), "utf8");

    expect(appVue).toContain("useAppFeedback(client)");
    expect(appVue).toContain("useAppLoading({ delayMs: 100 })");
    expect(appVue).toContain("<AppLoadingOverlay");
    expect(appVue).toContain("<AppPageTransition");
    expect(appVue).toContain("feedback.message.confirm");

    expect(sidebarVue).toContain("sidebar-toggle-btn");
    expect(sidebarVue).toContain("ht-rail-indicator");
    expect(styleCss).toContain("width: 52px;");
    expect(styleCss).toContain("min-width: 36px;");
    expect(styleCss).toContain("min-height: 36px;");

    setDesktopLocale("zh-CN");
    expect(operationMessage("sidebarOverview")).toBe("主机总览");
    expect(operationMessage("sidebarCollapse")).toBe("收起侧栏");
    setDesktopLocale("en-US");
    expect(operationMessage("sidebarOverview")).toBe("Host Overview");
    expect(operationMessage("sidebarCollapse")).toBe("Collapse Sidebar");
  });
});

describe("MistyBerry Terminal 会话标签", () => {
  it("默认显示总览，重复连接同一主机也会建立独立标签", () => {
    const manager = useTerminalTabs();
    expect(manager.tabs.value).toEqual([]);
    expect(manager.activeTabId.value).toBeNull();
    const host = sampleHost();
    manager.openRemoteHostTab(host);
    const first = manager.activeTab.value!;
    expect(first).toMatchObject({ kind: "remote-ssh", title: host.name, remoteHostId: host.id });
    manager.activeTabId.value = null;
    expect(manager.activeTab.value).toBeUndefined();
    expect(manager.tabs.value[0]).toBe(first);
    manager.openRemoteHostTab(host);
    const second = manager.activeTab.value!;
    expect(first.id).not.toBe(second.id);
    expect(buildTerminalTicketInput(second, { cols: 100, rows: 30 })).not.toHaveProperty("sudo");
    manager.closeTab(second.id);
    expect(manager.activeTab.value).toBe(first);
    manager.closeTab(first.id);
    expect(manager.activeTabId.value).toBeNull();
  });

  it("仅能由当前普通本机标签发起提权，保留普通会话和目录", () => {
    const manager = useTerminalTabs();
    manager.openLocalUserTab("dev", "/home/dev", "/srv/code");
    const user = manager.activeTab.value!;
    manager.openRemoteHostTab(sampleHost());
    const remote = manager.activeTab.value!;
    manager.openElevatedTab(remote.id);
    manager.openElevatedTab(user.id);
    expect(manager.tabs.value).toHaveLength(2);
    manager.activeTabId.value = user.id;
    manager.openElevatedTab(user.id);
    const elevated = manager.activeTab.value!;
    expect(elevated.kind).toBe("local-sudo");
    const size = { cols: 100, rows: 30 };
    expect(buildTerminalTicketInput(elevated, size)).toMatchObject({
      targetKind: "local",
      sudo: true,
      cwd: "/root",
    });
    expect(buildTerminalTicketInput(user, size)).toMatchObject({
      targetKind: "local",
      sudo: false,
      cwd: "/srv/code",
    });
    manager.activeTabId.value = null;
    manager.closeTab(elevated.id);
    expect(manager.activeTabId.value).toBeNull();
    expect(manager.tabs.value).toEqual([user, remote]);
  });

  it("取消提权时不签发特权票据", async () => {
    const operation = vi.fn();
    const cancelled = Object.assign(new Error("cancelled"), { code: "USER_CANCELLED" });
    await expect(
      executeWithSudoAutoElevation({
        isCurrentlyElevated: () => false,
        requestElevation: async () => {
          throw cancelled;
        },
        reason: "本机提权",
        operation,
      }),
    ).rejects.toBe(cancelled);
    expect(operation).not.toHaveBeenCalled();
  });
});
