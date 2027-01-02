import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { encodeAppIntent, parseAppIntent } from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import { createHostPortsModuleApi } from "./host-ports/api";
import { hostPortsColumns } from "./host-ports/definitions/columns";
import type {
  DesktopHostPortItem,
  DesktopSudoStatus,
  HostPortsDesktopClient,
} from "./host-ports/definitions/types";
import {
  buildDebugHttpEndpointBaseUrl,
  buildDebugHttpEndpointIntent,
  buildHostPortsQuery,
  isValidTcpPort,
  classifyPortExposure,
  computeSudoRemainingSeconds,
  describePreviewDisabledReason,
  describeTerminateDisabledReason,
  executeTerminateWithAutoSudo,
  formatCountdownMmSs,
  hasActivePortFilters,
  isSudoElevationRequiredError,
  isUserCancelledError,
  normalizePreviewTargetPath,
  parseQuickPortInput,
  resolveIncomingHostPortsIntent,
  resolveViewportFrameStyle,
  resolveViewportPresetMeta,
  sortHostPortItems,
  validateAndNormalizePreviewPath,
} from "./host-ports/helpers";

const samplePorts: DesktopHostPortItem[] = [
  {
    key: "tcp:ipv4:0.0.0.0:8080:pid:1024",
    protocol: "tcp",
    localAddress: "0.0.0.0",
    port: 8080,
    ipFamily: "ipv4",
    state: "LISTEN",
    exposure: "public",
    pid: 1024,
    processName: "MistyBerry.Kernel",
    commandLine: "/opt/mistyberry/MistyBerry.Kernel",
    username: "mistyberry",
    uid: 998,
    workingDirectory: "/opt/mistyberry",
    isProtected: true,
    isMistyBerryPort: true,
    canPreviewPort: false,
    canTerminate: false,
  },
  {
    key: "tcp:ipv4:127.0.0.1:5173:pid:4120",
    protocol: "tcp",
    localAddress: "127.0.0.1",
    port: 5173,
    ipFamily: "ipv4",
    state: "LISTEN",
    exposure: "loopback",
    pid: 4120,
    processName: "vite",
    commandLine: "vite --port 5173",
    username: "hope",
    uid: 1000,
    workingDirectory: "/srv/app",
    isProtected: false,
    isMistyBerryPort: false,
    canPreviewPort: true,
    canTerminate: true,
  },
  {
    key: "udp:ipv4:10.99.0.5:5353:pid:820",
    protocol: "udp",
    localAddress: "10.99.0.5",
    port: 5353,
    ipFamily: "ipv4",
    state: "UNCONN",
    exposure: "private",
    pid: 820,
    processName: "avahi-daemon",
    commandLine: "avahi-daemon: running",
    username: "avahi",
    uid: 112,
    workingDirectory: "/",
    isProtected: false,
    isMistyBerryPort: false,
    canPreviewPort: false,
    canTerminate: true,
  },
];

describe("host-ports cross-app intent resolution", () => {
  it("parses focus-port intent with port, pid, or both", () => {
    expect(
      resolveIncomingHostPortsIntent(encodeAppIntent({ intent: "focus-port", port: 5173 })),
    ).toEqual({
      kind: "focus-port",
      port: 5173,
    });

    expect(
      resolveIncomingHostPortsIntent(encodeAppIntent({ intent: "focus-port", pid: 4120 })),
    ).toEqual({
      kind: "focus-port",
      pid: 4120,
    });

    expect(
      resolveIncomingHostPortsIntent(
        encodeAppIntent({ intent: "focus-port", port: 3000, pid: 9912 }),
      ),
    ).toEqual({
      kind: "focus-port",
      port: 3000,
      pid: 9912,
    });
  });

  it("supports bare focus-port intent and ignores invalid or unrelated intents", () => {
    expect(resolveIncomingHostPortsIntent(encodeAppIntent({ intent: "focus-port" }))).toEqual({
      kind: "focus-port",
    });
    expect(resolveIncomingHostPortsIntent({ intent: "focus-port", port: -1 })).toBeNull();
    expect(
      resolveIncomingHostPortsIntent(
        encodeAppIntent({ intent: "reveal-path", path: "/srv/workspace" }),
      ),
    ).toBeNull();
    expect(resolveIncomingHostPortsIntent(null)).toBeNull();
    expect(resolveIncomingHostPortsIntent(undefined)).toBeNull();
  });

  it("parses preview-port intent and normalizes optional subpath", () => {
    expect(
      resolveIncomingHostPortsIntent(encodeAppIntent({ intent: "preview-port", port: 3000 })),
    ).toEqual({
      kind: "preview-port",
      port: 3000,
      path: "/",
    });

    expect(
      resolveIncomingHostPortsIntent(
        encodeAppIntent({ intent: "preview-port", port: 5173, path: "docs/getting-started?tab=1" }),
      ),
    ).toEqual({
      kind: "preview-port",
      port: 5173,
      path: "/docs/getting-started?tab=1",
    });

    expect(resolveIncomingHostPortsIntent({ intent: "preview-port", port: 70_000 })).toBeNull();
  });

  it("enables 接口调试 and 反向代理 for valid TCP ports and opens their target apps", async () => {
    expect(isValidTcpPort(samplePorts[0]!)).toBe(true);
    expect(isValidTcpPort(samplePorts[1]!)).toBe(true);
    expect(isValidTcpPort(samplePorts[2]!)).toBe(false);
    expect(isValidTcpPort({ protocol: "tcp", port: 0 })).toBe(false);
    expect(isValidTcpPort({ protocol: "tcp", port: 70_000 })).toBe(false);

    expect(buildDebugHttpEndpointBaseUrl(5173)).toBe("http://127.0.0.1:5173");
    const intent = buildDebugHttpEndpointIntent(5173);
    expect(intent).toEqual({
      intent: "debug-http-endpoint",
      baseUrl: "http://127.0.0.1:5173",
    });
    expect(parseAppIntent(encodeAppIntent(intent))).toEqual(intent);

    const openSpy = vi.fn().mockResolvedValue(undefined);
    const mockClient = {
      window: { open: openSpy },
    } as unknown as HostPortsDesktopClient;
    const api = createHostPortsModuleApi(mockClient);

    await api.openProxyPort(samplePorts[0]!.port);
    expect(openSpy).toHaveBeenCalledWith("host-gateway", {
      intent: "open-proxy-port",
      upstreamPort: samplePorts[0]!.port,
    });
    await api.openApiClientDebug(5173);
    expect(openSpy).toHaveBeenCalledWith("api-client", {
      intent: "debug-http-endpoint",
      baseUrl: "http://127.0.0.1:5173",
    });
  });
});

describe("host-ports filter query mapping", () => {
  it("omits empty default filters and maps active filters cleanly", () => {
    expect(
      buildHostPortsQuery({
        search: "   ",
        protocol: "all",
        exposure: "all",
        pid: null,
      }),
    ).toBeUndefined();

    expect(
      hasActivePortFilters({
        search: "",
        protocol: "all",
        exposure: "all",
        pid: null,
      }),
    ).toBe(false);

    expect(
      buildHostPortsQuery({
        search: "  vite  ",
        protocol: "tcp",
        exposure: "loopback",
        pid: 4120,
      }),
    ).toEqual({
      search: "vite",
      protocol: "tcp",
      exposure: "loopback",
      pid: 4120,
    });

    expect(
      hasActivePortFilters({
        search: "",
        protocol: "all",
        exposure: "all",
        pid: 4120,
      }),
    ).toBe(true);
  });
});

describe("preview path validation & quick port input parsing", () => {
  it("normalizes relative preview subpaths and rejects protocol-relative or external URLs", () => {
    expect(validateAndNormalizePreviewPath("")).toEqual({ ok: true, path: "/" });
    expect(validateAndNormalizePreviewPath(null)).toEqual({ ok: true, path: "/" });
    expect(validateAndNormalizePreviewPath("swagger/index.html")).toEqual({
      ok: true,
      path: "/swagger/index.html",
    });
    expect(validateAndNormalizePreviewPath("/api/health?verbose=1#top")).toEqual({
      ok: true,
      path: "/api/health?verbose=1#top",
    });

    expect(validateAndNormalizePreviewPath("//evil.example/steal").ok).toBe(false);
    expect(validateAndNormalizePreviewPath("https://evil.example/steal").ok).toBe(false);
    expect(validateAndNormalizePreviewPath("/bad\npath").ok).toBe(false);
    expect(normalizePreviewTargetPath("//evil.example")).toBe("/");
  });

  it("parses quick port inputs including bare port, host:port, and port/subpath", () => {
    expect(parseQuickPortInput("3000")).toEqual({ ok: true, port: 3000, path: "/" });
    expect(parseQuickPortInput(" :5173 ")).toEqual({ ok: true, port: 5173, path: "/" });
    expect(parseQuickPortInput("5173/docs/api")).toEqual({
      ok: true,
      port: 5173,
      path: "/docs/api",
    });
    expect(parseQuickPortInput("http://localhost:4321/preview?draft=1")).toEqual({
      ok: true,
      port: 4321,
      path: "/preview?draft=1",
    });
  });

  it("rejects out-of-range ports or external non-loopback URLs in quick preview input", () => {
    expect(parseQuickPortInput("").ok).toBe(false);
    expect(parseQuickPortInput("0").ok).toBe(false);
    expect(parseQuickPortInput("65536").ok).toBe(false);
    expect(parseQuickPortInput("abc").ok).toBe(false);
    expect(parseQuickPortInput("http://example.com:3000/").ok).toBe(false);
  });
});

describe("viewport preset configuration", () => {
  it("resolves responsive and fixed viewport widths accurately", () => {
    expect(resolveViewportPresetMeta("responsive").widthPx).toBeNull();
    expect(resolveViewportFrameStyle("responsive")).toEqual({
      width: "100%",
      maxWidth: "100%",
    });

    expect(resolveViewportFrameStyle("desktop")).toEqual({
      width: "1280px",
      maxWidth: "100%",
    });
    expect(resolveViewportFrameStyle("tablet")).toEqual({
      width: "768px",
      maxWidth: "100%",
    });
    expect(resolveViewportFrameStyle("mobile")).toEqual({
      width: "390px",
      maxWidth: "100%",
    });
  });
});

describe("sudo elevation error detection & automatic retry", () => {
  it("distinguishes sudo_elevation_required from sudo_not_permitted and user cancellation", () => {
    expect(
      isSudoElevationRequiredError(
        Object.assign(new Error("执行终止端口监听归属进程需要先完成 Sudo 提权验证"), {
          code: "sudo_elevation_required",
          status: 403,
        }),
      ),
    ).toBe(true);

    expect(
      isSudoElevationRequiredError(
        Object.assign(new Error("需要先完成 Sudo 提权"), {
          status: 403,
        }),
      ),
    ).toBe(true);

    expect(
      isSudoElevationRequiredError(
        Object.assign(new Error("当前账号未被授予 Sudo 提权权限"), {
          code: "sudo_not_permitted",
          status: 403,
        }),
      ),
    ).toBe(false);

    expect(isUserCancelledError({ code: "USER_CANCELLED" })).toBe(true);
    expect(isUserCancelledError(new Error("other"))).toBe(false);
  });

  it("executes own-process termination directly without unnecessary sudo prompt", async () => {
    const requestElevation = vi.fn();
    const operation = vi.fn().mockResolvedValue({ pid: 4120, signal: "SIGTERM", terminated: true });

    const result = await executeTerminateWithAutoSudo({
      requestElevation,
      reason: "终止 vite",
      operation,
    });

    expect(result).toEqual({ pid: 4120, signal: "SIGTERM", terminated: true });
    expect(operation).toHaveBeenCalledTimes(1);
    expect(requestElevation).not.toHaveBeenCalled();
  });

  it("requests sudo elevation and retries once when backend returns sudo_elevation_required", async () => {
    const elevatedStatus: DesktopSudoStatus = {
      allowSudo: true,
      isSuperAdmin: true,
      elevated: true,
      elevatedUntil: "2026-12-20T07:10:00.000Z",
      remainingSeconds: 300,
      requireMfa: false,
      hostAgentConnected: true,
    };
    const requestElevation = vi.fn().mockResolvedValue(elevatedStatus);
    const onElevated = vi.fn();
    const operation = vi
      .fn()
      .mockRejectedValueOnce(
        Object.assign(new Error("需要先完成 Sudo 提权验证"), {
          code: "sudo_elevation_required",
          status: 403,
        }),
      )
      .mockResolvedValueOnce({ pid: 820, signal: "SIGKILL", terminated: true });

    const result = await executeTerminateWithAutoSudo({
      requestElevation,
      onElevated,
      reason: "强制终止 (SIGKILL) 端口 :5353 归属进程",
      operation,
    });

    expect(result).toEqual({ pid: 820, signal: "SIGKILL", terminated: true });
    expect(requestElevation).toHaveBeenCalledWith("强制终止 (SIGKILL) 端口 :5353 归属进程");
    expect(onElevated).toHaveBeenCalledWith(elevatedStatus);
    expect(operation).toHaveBeenCalledTimes(2);
  });

  it("computes sudo countdown remaining seconds accurately", () => {
    expect(
      computeSudoRemainingSeconds(
        {
          allowSudo: true,
          isSuperAdmin: true,
          elevated: true,
          remainingSeconds: 120,
          elevatedUntil: "2026-12-20T07:05:00.000Z",
          requireMfa: false,
          hostAgentConnected: true,
        },
        Date.parse("2026-12-20T07:03:30.000Z"),
      ),
    ).toBe(90);
    expect(formatCountdownMmSs(90)).toBe("01:30");
  });
});

describe("exposure semantics, protection tooltips & port sorting", () => {
  it("classifies loopback, private, and public exposure semantics", () => {
    expect(classifyPortExposure("loopback")).toMatchObject({
      label: "仅本机回环",
      tone: "success",
    });
    expect(classifyPortExposure("private")).toMatchObject({
      label: "局域网·专网",
      tone: "info",
    });
    expect(classifyPortExposure("public")).toMatchObject({
      label: "全网卡公网",
      tone: "warning",
    });
  });

  it("explains MistyBerry self-protection and UDP restrictions in action tooltips", () => {
    expect(describePreviewDisabledReason(samplePorts[0]!, true)).toContain(
      "MistyBerry 自身核心服务端口",
    );
    expect(describePreviewDisabledReason(samplePorts[2]!, true)).toContain("仅 TCP");
    expect(describeTerminateDisabledReason(samplePorts[0]!, true)).toContain("防自杀保护");
  });

  it("sorts listening port rows by port number and exposure rank", () => {
    const byPortAsc = sortHostPortItems(samplePorts, { sort: { field: "port", order: "asc" } });
    expect(byPortAsc.map((item) => item.port)).toEqual([5173, 5353, 8080]);

    const byExposureDesc = sortHostPortItems(samplePorts, {
      sort: { field: "localAddress", order: "desc" },
    });
    expect(byExposureDesc.map((item) => item.exposure)).toEqual(["public", "private", "loopback"]);
  });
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
      expect(text, `In-page toast found in ${filePath}`).not.toMatch(
        /FeedbackToast|useToastFeedback/,
      );
      expect(text, `In-page alert-banner found in ${filePath}`).not.toMatch(
        /hp-alert-banner|window\.(alert|confirm)\b/,
      );
      if (filePath.endsWith(".vue")) {
        expect(text, `Redundant <h1> header found in ${filePath}`).not.toMatch(/<h1[\s>]/i);
      }
    }
    const appVue = readFileSync(resolve(srcRoot, "host-ports/HostPortsApp.vue"), "utf8");
    expect(appVue).toContain("AppSidebarLayout");
    expect(appVue).toContain("useMistyBerryDesktop");
  });
});

describe("MistyBerry Net package metadata & compact action column layout", () => {
  it("keeps MistyBerry Net desktop and web versions in sync with the mbpkg manifest", () => {
    const appRoot = fileURLToPath(new URL("..", import.meta.url));
    const manifest = JSON.parse(readFileSync(resolve(appRoot, "desktop-package.jsonc"), "utf8"));
    const mbpkgManifest = JSON.parse(readFileSync(resolve(appRoot, "../manifest.json"), "utf8"));
    const pkg = JSON.parse(readFileSync(resolve(appRoot, "package.json"), "utf8"));
    const indexHtml = readFileSync(resolve(appRoot, "index.html"), "utf8");

    expect(manifest.id).toBe("host-ports");
    expect(manifest.name).toBe("MistyBerry Net");
    expect(mbpkgManifest.version).toMatch(/^\d+\.\d+\.\d+$/);
    expect(manifest.version).toBe(mbpkgManifest.version);
    expect(pkg.version).toBe(mbpkgManifest.version);
    expect(indexHtml).toContain("<title>MistyBerry Net</title>");
  });

  it("omits the layout mode switcher from the top toolbar and renders preview as a right-side modal drawer", () => {
    const toolbarSource = readFileSync(
      fileURLToPath(new URL("./host-ports/components/PortsTopToolbar.vue", import.meta.url)),
      "utf8",
    );
    expect(toolbarSource).not.toContain("布局视图切换");
    expect(toolbarSource).not.toContain("端口列表");
    expect(toolbarSource).not.toContain("左右分屏预览");
    expect(toolbarSource).not.toContain("专注预览");

    const previewSource = readFileSync(
      fileURLToPath(new URL("./host-ports/components/PortPreviewWorkspace.vue", import.meta.url)),
      "utf8",
    );
    expect(previewSource).toContain('data-testid="port-preview-drawer"');
    expect(previewSource).toContain('role="dialog"');
    expect(previewSource).toContain('aria-modal="true"');
    expect(previewSource).toContain('class="hp-preview-drawer"');
    expect(previewSource).toContain('data-testid="preview-drawer-close"');
  });

  it("keeps 打开目录, 结束进程, and 更多 directly in the action column and groups remaining actions in the More popover", () => {
    const actionsColumn = hostPortsColumns().find((col) => col.field === "actions");
    expect(actionsColumn?.width).toBe(196);

    const gridSource = readFileSync(
      fileURLToPath(new URL("./host-ports/components/PortsGridWorkspace.vue", import.meta.url)),
      "utf8",
    );
    const actionsSlotMatch = gridSource.match(
      /<template #actions="\{ row \}">([\s\S]*?)<\/template>/,
    );
    expect(actionsSlotMatch).not.toBeNull();
    const actionsSlot = actionsSlotMatch![1]!;
    expect(actionsSlot).toContain("打开目录");
    expect(actionsSlot).toContain("结束进程");
    expect(actionsSlot).toContain("更多<ChevronDown");
    expect(actionsSlot).not.toContain("Web 预览");
    expect(actionsSlot).not.toContain("新标签打开");
    expect(actionsSlot).not.toContain("接口调试");
    expect(actionsSlot).not.toContain("反向代理");
    expect(actionsSlot).not.toContain("防火墙规则");

    const moreMenuMatch = gridSource.match(
      /<div[\s\S]*?id="port-more-options"[\s\S]*?role="group"[\s\S]*?>([\s\S]*?)<\/div>/,
    );
    expect(moreMenuMatch).not.toBeNull();
    const moreMenu = moreMenuMatch![1]!;
    expect(moreMenu).toContain("Web 预览");
    expect(moreMenu).toContain("新标签打开");
    expect(moreMenu).not.toContain(">\n          接口调试\n        </button>");
    expect(moreMenu).toContain("debugHttpHandlers");
    expect(moreMenu).toContain("反向代理");
    expect(moreMenu).toContain("防火墙规则");
  });
});
