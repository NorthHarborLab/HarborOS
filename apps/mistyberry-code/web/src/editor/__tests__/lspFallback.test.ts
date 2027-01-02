import { afterEach, describe, expect, it, vi } from "vitest";
import {
  MonacoLspBridge,
  type IdeWebSocketTicket,
  type LspBridgeState,
  type LspDiagnosticMarker,
  type LspServerItem,
  type MonacoLspBridgeOptions,
} from "../helpers/lspClient";
import {
  createLspSessionCoordinator,
  type DisposableLike,
  type LspBridgeInstance,
  type LspResolvedTabDescriptor,
} from "../helpers/lspSessionCoordinator";

const csharpServer: LspServerItem = {
  languageId: "csharp",
  serverId: "csharp-ls",
  displayName: "C# Language Server",
  available: true,
  binaryPath: "/usr/local/bin/csharp-ls",
  installHint: "dotnet tool install -g csharp-ls",
};

const clangCServer: LspServerItem = {
  languageId: "c",
  serverId: "clangd",
  displayName: "Clangd (C)",
  available: true,
  binaryPath: "/usr/bin/clangd",
  installHint: "apt install clangd",
};

const clangCppServer: LspServerItem = {
  languageId: "cpp",
  serverId: "clangd",
  displayName: "Clangd (C++)",
  available: true,
  binaryPath: "/usr/bin/clangd",
  installHint: "apt install clangd",
};

function sampleTicket(languageId = "csharp"): IdeWebSocketTicket {
  return {
    ticket: `ticket-${languageId}`,
    wsPath: `ws://10.99.0.5:81/api/apps/mistyberry-code/lsp/ws?__mistyberry_ticket=ticket-${languageId}`,
    wsUrl: `ws://10.99.0.5:81/api/apps/mistyberry-code/lsp/ws?__mistyberry_ticket=ticket-${languageId}`,
    protocol: "lsp",
    id: languageId,
    displayName: languageId,
    expiresAt: "2026-12-27T03:00:00Z",
  };
}

class FakeLspBridge implements LspBridgeInstance {
  public currentState: LspBridgeState = "idle";
  public readonly serverLanguageId: string;
  public supportsPullDiagnostics = true;
  public disposed = false;
  public readonly didOpenCalls: Array<{
    relativePath: string;
    languageId: string;
    version: number;
    text: string;
  }> = [];
  public readonly didChangeCalls: Array<{
    relativePath: string;
    version: number;
    text: string;
  }> = [];
  public readonly didCloseCalls: string[] = [];
  public readonly diagnosticRequests: string[] = [];

  private readonly options: MonacoLspBridgeOptions;
  private connectBehavior: () => Promise<void>;

  constructor(options: MonacoLspBridgeOptions, connectBehavior: () => Promise<void>) {
    this.options = options;
    this.serverLanguageId = options.languageId;
    this.connectBehavior = connectBehavior;
  }

  public setState(state: LspBridgeState, detail?: string): void {
    this.currentState = state;
    this.options.onStateChange?.(state, detail);
  }

  public emitDiagnostics(relativePath: string, markers: LspDiagnosticMarker[]): void {
    this.options.onDiagnostics?.(relativePath, markers);
  }

  public async connect(): Promise<void> {
    this.setState("connecting");
    try {
      await this.connectBehavior();
      if (this.disposed) {
        throw new Error("disposed");
      }
      this.setState("ready");
    } catch (err) {
      const msg = err instanceof Error ? err.message : String(err);
      this.setState("error", msg);
      throw err;
    }
  }

  public dispose(): void {
    if (this.disposed) {
      return;
    }
    this.disposed = true;
    this.setState("closed");
  }

  public didOpen(relativePath: string, languageId: string, version: number, text: string): void {
    this.didOpenCalls.push({ relativePath, languageId, version, text });
  }

  public didChange(relativePath: string, version: number, text: string): void {
    this.didChangeCalls.push({ relativePath, version, text });
  }

  public didSave(): void {
    // no-op
  }

  public didClose(relativePath: string): void {
    this.didCloseCalls.push(relativePath);
  }

  public async requestDocumentDiagnostics(relativePath: string): Promise<LspDiagnosticMarker[]> {
    this.diagnosticRequests.push(relativePath);
    return [];
  }
}

describe("LSP connection failure recovery & offline checking fallback", () => {
  const originalWebSocket = globalThis.WebSocket;

  afterEach(() => {
    vi.useRealTimers();
    globalThis.WebSocket = originalWebSocket;
  });

  it("clears stuck 'LSP 加载中' immediately when WebSocket connect() fails with 403 and does not spam tickets on typing until explicit refresh", async () => {
    let rootPath = "/home/hope/development/MistyBerry";
    const canRead = true;
    let servers: LspServerItem[] = [csharpServer];
    let activeTab: LspResolvedTabDescriptor | null = {
      key: "tab-program",
      rootPath,
      relativePath: "Program.cs",
      resolvedLanguageId: "csharp",
      isBinary: false,
      isTooLarge: false,
    };
    const snapshots = new Map<string, { version: number; value: string }>([
      ["tab-program", { version: 1, value: "class Program {}" }],
    ]);

    const createLspTicket = vi.fn(
      async ({ languageId }: { rootPath: string; languageId: string }) => sampleTicket(languageId),
    );
    let shouldFailConnect = true;
    const bridges: FakeLspBridge[] = [];
    const clearedServerMarkers: Array<{ rootPath: string; languageId: string; serverId: string }> =
      [];
    const stateHistory: Array<{ label: string; detail: string } | null> = [];
    let invalidatedCount = 0;

    const coordinatorRef: {
      current?: ReturnType<typeof createLspSessionCoordinator<FakeLspBridge>>;
    } = {};
    const coordinator = createLspSessionCoordinator<FakeLspBridge>({
      getRootPath: () => rootPath,
      canUseLsp: () => canRead && Boolean(rootPath),
      getLspApi: () => ({
        listLspServers: async () => ({ items: servers }),
        createLspTicket,
      }),
      getLspServers: () => servers,
      getActiveTab: () => activeTab,
      getOpenTabs: () => (activeTab ? [activeTab] : []),
      getModelSnapshot: (key) => snapshots.get(key) ?? null,
      clearOfflineMarkers: vi.fn(),
      clearServerMarkers: (rp, lang, sid) => {
        clearedServerMarkers.push({ rootPath: rp, languageId: lang, serverId: sid });
      },
      applyDiagnostics: vi.fn(),
      registerProviders: (): DisposableLike[] => [{ dispose: vi.fn() }],
      onBridgeInvalidated: () => {
        invalidatedCount++;
      },
      onStateRevisionChange: () => {
        if (activeTab && coordinatorRef.current) {
          stateHistory.push(
            coordinatorRef.current.resolveNativeState(
              activeTab.rootPath,
              activeTab.resolvedLanguageId,
            ),
          );
        }
      },
      createBridge: (opts) => {
        const bridge = new FakeLspBridge(opts, async () => {
          if (shouldFailConnect) {
            throw new Error("LSP WebSocket closed before ready (code 1006 / 403 Forbidden)");
          }
        });
        bridges.push(bridge);
        return bridge;
      },
    });
    coordinatorRef.current = coordinator;

    // Initial connect enters "LSP 加载中", then immediately clears to null (offline fallback) upon 403 failure.
    await coordinator.ensureForActiveTab();

    expect(createLspTicket).toHaveBeenCalledTimes(1);
    expect(bridges).toHaveLength(1);
    expect(bridges[0]!.disposed).toBe(true);
    expect(stateHistory[0]).toEqual({
      label: "LSP 加载中",
      detail: "正在连接宿主机 C# Language Server…",
    });
    expect(coordinator.hasFailed(rootPath, "csharp")).toBe(true);
    expect(coordinator.findUsableServer(rootPath, "csharp")).toBeUndefined();
    expect(coordinator.resolveNativeState(rootPath, "csharp")).toBeNull();
    expect(stateHistory.at(-1)).toBeNull();
    expect(invalidatedCount).toBe(1);
    expect(clearedServerMarkers).toEqual([
      { rootPath, languageId: "csharp", serverId: "csharp-ls" },
    ]);

    // Typing / editing after failure MUST NOT mint new tickets or re-enter "LSP 加载中".
    snapshots.set("tab-program", { version: 2, value: "class Program { static void Main() {} }" });
    await coordinator.ensureForActiveTab();
    expect(createLspTicket).toHaveBeenCalledTimes(1);
    expect(coordinator.resolveNativeState(rootPath, "csharp")).toBeNull();

    // Explicit refresh (projectRevision / retryFailed) clears the failure and reconnects cleanly once fixed.
    shouldFailConnect = false;
    coordinator.retryFailed(rootPath);
    await vi.waitFor(() => {
      expect(coordinator.getBridge(rootPath, "csharp")?.currentState).toBe("ready");
    });

    expect(createLspTicket).toHaveBeenCalledTimes(2);
    expect(coordinator.hasFailed(rootPath, "csharp")).toBe(false);
    expect(coordinator.resolveNativeState(rootPath, "csharp")).toEqual({
      label: "LSP",
      detail: "C# Language Server · 宿主机完整语言服务",
    });
    expect(bridges[1]!.didOpenCalls).toHaveLength(1);
    expect(bridges[1]!.didOpenCalls[0]!.relativePath).toBe("Program.cs");

    // Workspace switch clears bridges and state cleanly without marking intentional disposal as failure.
    rootPath = "/home/hope/other-project";
    activeTab = {
      key: "tab-other",
      rootPath,
      relativePath: "Other.cs",
      resolvedLanguageId: "csharp",
      isBinary: false,
      isTooLarge: false,
    };
    coordinator.disposeAll();
    expect(bridges[1]!.disposed).toBe(true);
    expect(coordinator.hasFailed("/home/hope/development/MistyBerry", "csharp")).toBe(false);
    servers = [];
  });

  it("recovers from ticket minting failure and isolates shared clangd markers per language on unexpected bridge close", async () => {
    const rootPath = "/workspace/native";
    const tabs: LspResolvedTabDescriptor[] = [
      {
        key: "tab-c",
        rootPath,
        relativePath: "main.c",
        resolvedLanguageId: "c",
        isBinary: false,
        isTooLarge: false,
      },
      {
        key: "tab-cpp",
        rootPath,
        relativePath: "engine.cpp",
        resolvedLanguageId: "cpp",
        isBinary: false,
        isTooLarge: false,
      },
    ];
    let activeTab: LspResolvedTabDescriptor | null = tabs[0]!;
    let failTicketForC = true;
    const clearedMarkers: Array<{ languageId: string; serverId: string }> = [];
    const createdBridges = new Map<string, FakeLspBridge>();

    const coordinator = createLspSessionCoordinator<FakeLspBridge>({
      getRootPath: () => rootPath,
      canUseLsp: () => true,
      getLspApi: () => ({
        listLspServers: async () => ({ items: [clangCServer, clangCppServer] }),
        createLspTicket: async ({ languageId }) => {
          if (languageId === "c" && failTicketForC) {
            throw new Error("HTTP 401 stream ticket rejected");
          }
          return sampleTicket(languageId);
        },
      }),
      getLspServers: () => [clangCServer, clangCppServer],
      getActiveTab: () => activeTab,
      getOpenTabs: () => tabs,
      getModelSnapshot: () => ({ version: 1, value: "int main() { return 0; }" }),
      clearOfflineMarkers: vi.fn(),
      clearServerMarkers: (_rp, languageId, serverId) => {
        clearedMarkers.push({ languageId, serverId });
      },
      applyDiagnostics: vi.fn(),
      registerProviders: () => [],
      onStateRevisionChange: vi.fn(),
      createBridge: (opts) => {
        const bridge = new FakeLspBridge(opts, async () => undefined);
        createdBridges.set(opts.languageId, bridge);
        return bridge;
      },
    });

    // 1. Ticket failure on C immediately marks C failed and falls back without touching C++.
    await coordinator.ensureForActiveTab();
    expect(coordinator.hasFailed(rootPath, "c")).toBe(true);
    expect(coordinator.resolveNativeState(rootPath, "c")).toBeNull();

    // 2. Switching to C++ connects normally.
    activeTab = tabs[1]!;
    await coordinator.ensureForActiveTab();
    const cppBridge = createdBridges.get("cpp");
    expect(cppBridge?.currentState).toBe("ready");
    expect(coordinator.resolveNativeState(rootPath, "cpp")?.label).toBe("LSP");

    // 3. Re-enabling C via retryFailed connects C, then unexpected close on C cleans ONLY C markers (not C++).
    failTicketForC = false;
    activeTab = tabs[0]!;
    coordinator.retryFailed(rootPath);
    await vi.waitFor(() => {
      expect(createdBridges.get("c")?.currentState).toBe("ready");
    });

    clearedMarkers.length = 0;
    createdBridges.get("c")!.setState("closed", "process exited");
    expect(coordinator.hasFailed(rootPath, "c")).toBe(true);
    expect(coordinator.resolveNativeState(rootPath, "c")).toBeNull();
    expect(clearedMarkers).toEqual([{ languageId: "c", serverId: "clangd" }]);
    expect(coordinator.resolveNativeState(rootPath, "cpp")?.label).toBe("LSP");
  });

  it("times out a hung WebSocket handshake in MonacoLspBridge instead of waiting indefinitely", async () => {
    vi.useFakeTimers();

    class HungWebSocket {
      public static readonly CONNECTING = 0;
      public static readonly OPEN = 1;
      public static readonly CLOSING = 2;
      public static readonly CLOSED = 3;
      public readyState = HungWebSocket.CONNECTING;
      public closed = false;
      public addEventListener(): void {
        // Never fires open/error/close on its own.
      }
      public close(): void {
        this.closed = true;
        this.readyState = HungWebSocket.CLOSED;
      }
      public send(): void {
        // no-op
      }
    }

    globalThis.WebSocket = HungWebSocket as unknown as typeof WebSocket;
    const states: LspBridgeState[] = [];
    const bridge = new MonacoLspBridge({
      rootPath: "/workspace",
      languageId: "csharp",
      ticket: sampleTicket("csharp"),
      connectTimeoutMs: 500,
      onStateChange: (state) => states.push(state),
    });

    const connectPromise = bridge.connect();
    const rejection = expect(connectPromise).rejects.toThrow(/timed out/i);
    await vi.advanceTimersByTimeAsync(600);
    await rejection;
    expect(states).toEqual(["connecting", "error"]);
    bridge.dispose();
  });

  it("clears server diagnostic markers when an active server is removed in syncAvailableServers and cancels per-document diagnostic timers on close", async () => {
    vi.useFakeTimers();

    const rootPath = "/workspace/app";
    let servers: LspServerItem[] = [csharpServer];
    const activeTab: LspResolvedTabDescriptor = {
      key: "tab-a",
      rootPath,
      relativePath: "Service.cs",
      resolvedLanguageId: "csharp",
      isBinary: false,
      isTooLarge: false,
    };
    const clearedMarkers: Array<{ rootPath: string; languageId: string; serverId: string }> = [];
    const appliedDiagnostics: Array<{ relativePath: string; count: number }> = [];
    let latestBridge: FakeLspBridge | undefined;

    const coordinator = createLspSessionCoordinator<FakeLspBridge>({
      getRootPath: () => rootPath,
      canUseLsp: () => true,
      getLspApi: () => ({
        listLspServers: async () => ({ items: servers }),
        createLspTicket: async ({ languageId }) => sampleTicket(languageId),
      }),
      getLspServers: () => servers,
      getActiveTab: () => activeTab,
      getOpenTabs: () => [activeTab],
      getModelSnapshot: () => ({ version: 1, value: "class Service {}" }),
      clearOfflineMarkers: vi.fn(),
      clearServerMarkers: (rp, languageId, serverId) => {
        clearedMarkers.push({ rootPath: rp, languageId, serverId });
      },
      applyDiagnostics: (_rp, _server, relativePath, markers) => {
        appliedDiagnostics.push({ relativePath, count: markers.length });
      },
      registerProviders: () => [],
      onStateRevisionChange: vi.fn(),
      createBridge: (opts) => {
        latestBridge = new FakeLspBridge(opts, async () => undefined);
        return latestBridge;
      },
    });

    // 1. Connect and open Service.cs (which schedules a 300ms pull-diagnostics timer).
    await coordinator.ensureForActiveTab();
    expect(latestBridge).toBeDefined();
    expect(latestBridge!.didOpenCalls).toHaveLength(1);

    // Diagnostics pushed while Service.cs is open are delivered normally.
    latestBridge!.emitDiagnostics("Service.cs", [
      {
        severity: "warning",
        message: "CS0168",
        startLineNumber: 1,
        startColumn: 1,
        endLineNumber: 1,
        endColumn: 5,
      },
    ]);
    expect(appliedDiagnostics).toEqual([{ relativePath: "Service.cs", count: 1 }]);

    // 2. Close Service.cs BEFORE the 300ms pull-diagnostics timer fires: timer must be cancelled and late push diagnostics ignored.
    expect(coordinator.notifyDocumentClosed(rootPath, "csharp", "Service.cs")).toBe(true);
    expect(latestBridge!.didCloseCalls).toEqual(["Service.cs"]);
    await vi.advanceTimersByTimeAsync(500);
    expect(latestBridge!.diagnosticRequests).toEqual([]);

    latestBridge!.emitDiagnostics("Service.cs", [
      {
        severity: "error",
        message: "stale diagnostic after close",
        startLineNumber: 1,
        startColumn: 1,
        endLineNumber: 1,
        endColumn: 5,
      },
    ]);
    expect(appliedDiagnostics).toHaveLength(1);

    // 3. Server becomes unavailable in lspServers: syncAvailableServers tears down bridge AND clears lsp:csharp-ls markers.
    servers = [{ ...csharpServer, available: false, binaryPath: null }];
    coordinator.syncAvailableServers();
    expect(latestBridge!.disposed).toBe(true);
    expect(coordinator.getBridge(rootPath, "csharp")).toBeUndefined();
    expect(clearedMarkers).toEqual([{ rootPath, languageId: "csharp", serverId: "csharp-ls" }]);
  });

  it("syncs didOpen for all still-open matching tabs when active tab switches during pending connect(), schedules background pull diagnostics, and skips unchanged tab snapshots", async () => {
    vi.useFakeTimers();
    const rootPath = "/workspace/multi-tab";
    const tabA: LspResolvedTabDescriptor = {
      key: "tab-a",
      rootPath,
      relativePath: "A.cs",
      resolvedLanguageId: "csharp",
      isBinary: false,
      isTooLarge: false,
    };
    const tabB: LspResolvedTabDescriptor = {
      key: "tab-b",
      rootPath,
      relativePath: "B.cs",
      resolvedLanguageId: "csharp",
      isBinary: false,
      isTooLarge: false,
    };
    let activeTab: LspResolvedTabDescriptor | null = tabA;
    const snapshots = new Map<string, { version: number; value: string }>([
      ["tab-a", { version: 1, value: "class A {}" }],
      ["tab-b", { version: 1, value: "class B : A {}" }],
    ]);
    const clearedOfflineTabs: string[] = [];
    const snapshotReadKeys: string[] = [];
    let resolveConnect!: () => void;
    let bridgeInstance: FakeLspBridge | undefined;

    const coordinator = createLspSessionCoordinator<FakeLspBridge>({
      getRootPath: () => rootPath,
      canUseLsp: () => true,
      getLspApi: () => ({
        listLspServers: async () => ({ items: [csharpServer] }),
        createLspTicket: async ({ languageId }) => sampleTicket(languageId),
      }),
      getLspServers: () => [csharpServer],
      getActiveTab: () => activeTab,
      getOpenTabs: () => [tabA, tabB],
      getModelVersion: (key) => snapshots.get(key)?.version ?? null,
      getModelSnapshot: (key) => {
        snapshotReadKeys.push(key);
        return snapshots.get(key) ?? null;
      },
      clearOfflineMarkers: (key) => {
        clearedOfflineTabs.push(key);
      },
      clearServerMarkers: vi.fn(),
      applyDiagnostics: vi.fn(),
      registerProviders: () => [],
      onStateRevisionChange: vi.fn(),
      createBridge: (opts) => {
        bridgeInstance = new FakeLspBridge(
          opts,
          () =>
            new Promise<void>((resolve) => {
              resolveConnect = resolve;
            }),
        );
        return bridgeInstance;
      },
    });

    // 1. Start connecting while A.cs is active.
    const pendingA = coordinator.ensureForActiveTab();
    await vi.waitFor(() => {
      expect(bridgeInstance).toBeDefined();
    });

    // 2. User switches to B.cs while connect() is still pending.
    activeTab = tabB;
    const pendingB = coordinator.ensureForActiveTab();

    // 3. Complete connect(): BOTH A.cs and B.cs must receive didOpen and offline marker cleanup.
    resolveConnect();
    await Promise.all([pendingA, pendingB]);

    expect(bridgeInstance!.didOpenCalls.map((c) => c.relativePath)).toEqual(["A.cs", "B.cs"]);
    expect(clearedOfflineTabs).toEqual(["tab-a", "tab-b"]);
    await vi.advanceTimersByTimeAsync(500);
    bridgeInstance!.diagnosticRequests.length = 0;

    // 4. Typing in active B.cs reads ONLY tab-b snapshot and skips unchanged tab-a snapshot & marker clear.
    snapshotReadKeys.length = 0;
    clearedOfflineTabs.length = 0;
    snapshots.set("tab-b", { version: 2, value: "class B : A { int Y; }" });
    await coordinator.ensureForActiveTab();
    expect(snapshotReadKeys).toEqual(["tab-b"]);
    expect(clearedOfflineTabs).toEqual(["tab-b"]);

    // 5. Subsequent background edit on A.cs (while B.cs remains active) sends didChange AND schedules pull diagnostics.
    snapshots.set("tab-a", { version: 2, value: "public class A { public int X; }" });
    coordinator.notifyBackgroundContentChange(
      rootPath,
      "csharp",
      "A.cs",
      2,
      "public class A { public int X; }",
    );
    expect(bridgeInstance!.didChangeCalls).toEqual([
      { relativePath: "B.cs", version: 2, text: "class B : A { int Y; }" },
      { relativePath: "A.cs", version: 2, text: "public class A { public int X; }" },
    ]);
    await vi.advanceTimersByTimeAsync(500);
    expect(bridgeInstance!.diagnosticRequests).toContain("A.cs");
  });
});
