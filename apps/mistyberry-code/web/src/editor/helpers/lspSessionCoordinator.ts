import {
  MonacoLspBridge,
  type LspApi,
  type LspBridgeState,
  type LspDiagnosticMarker,
  type LspServerItem,
  type MonacoLspBridgeOptions,
} from "./lspClient";
import type { ProjectState } from "./useProjectChecking";

export interface DisposableLike {
  dispose(): void;
}

export interface LspBridgeInstance {
  readonly currentState: LspBridgeState;
  readonly serverLanguageId: string;
  readonly supportsPullDiagnostics: boolean;
  connect(): Promise<void>;
  dispose(): void;
  didOpen(relativePath: string, languageId: string, version: number, text: string): void;
  didChange(relativePath: string, version: number, text: string): void;
  didSave(relativePath: string, text?: string): void;
  didClose(relativePath: string): void;
  requestDocumentDiagnostics(relativePath: string): Promise<LspDiagnosticMarker[]>;
}

export interface LspResolvedTabDescriptor {
  key: string;
  rootPath: string;
  relativePath: string;
  resolvedLanguageId: string;
  isBinary: boolean;
  isTooLarge: boolean;
}

export interface LspSessionCoordinatorOptions<TBridge extends LspBridgeInstance = MonacoLspBridge> {
  getRootPath(): string;
  canUseLsp(): boolean;
  getLspApi(): LspApi | undefined;
  getLspServers(): readonly LspServerItem[];
  getActiveTab(): LspResolvedTabDescriptor | null;
  getOpenTabs(): readonly LspResolvedTabDescriptor[];
  getModelVersion?(tabKey: string): number | null;
  getModelSnapshot(tabKey: string): { version: number; value: string } | null;
  clearOfflineMarkers(tabKey: string): void;
  clearServerMarkers(rootPath: string, languageId: string, serverId: string): void;
  applyDiagnostics(
    rootPath: string,
    server: LspServerItem,
    relativePath: string,
    markers: LspDiagnosticMarker[],
  ): void;
  registerProviders(
    key: string,
    server: LspServerItem,
    rootPath: string,
    bridge: TBridge,
  ): DisposableLike[];
  onBridgeActivated?(bridge: TBridge): void;
  onBridgeInvalidated?(): void;
  onStateRevisionChange(): void;
  createBridge?: (options: MonacoLspBridgeOptions) => TBridge;
}

export interface LspSessionCoordinator<TBridge extends LspBridgeInstance = MonacoLspBridge> {
  findAvailableServer(languageId: string): LspServerItem | undefined;
  findUsableServer(rootPath: string, languageId: string): LspServerItem | undefined;
  hasFailed(rootPath: string, languageId: string): boolean;
  getBridge(rootPath: string, languageId: string): TBridge | undefined;
  resolveNativeState(rootPath: string, languageId: string): ProjectState | null;
  ensureForActiveTab(): Promise<void>;
  notifyBackgroundContentChange(
    rootPath: string,
    languageId: string,
    relativePath: string,
    version: number,
    value: string,
  ): void;
  notifyDocumentSaved(
    rootPath: string,
    languageId: string,
    relativePath: string,
    content: string,
  ): void;
  notifyDocumentClosed(rootPath: string, languageId: string, relativePath: string): boolean;
  syncAvailableServers(): void;
  retryFailed(rootPath?: string): void;
  disposeAll(): void;
}

function makeKey(rootPath: string, languageId: string): string {
  return `${rootPath}::${languageId}`;
}

export function createLspSessionCoordinator<TBridge extends LspBridgeInstance = MonacoLspBridge>(
  options: LspSessionCoordinatorOptions<TBridge>,
): LspSessionCoordinator<TBridge> {
  const createBridge =
    options.createBridge ??
    ((opts: MonacoLspBridgeOptions) => new MonacoLspBridge(opts) as unknown as TBridge);

  let generation = 0;
  const bridges = new Map<string, TBridge>();
  const pendingBridges = new Map<string, TBridge>();
  const knownServerIds = new Map<string, string>();
  const connecting = new Map<string, Promise<TBridge | undefined>>();
  const failedKeys = new Set<string>();
  const openedDocs = new Map<string, number>();
  const providerDisposables = new Map<string, DisposableLike[]>();
  const diagTimers = new Map<string, ReturnType<typeof setTimeout>>();
  const disposingBridges = new WeakSet<object>();

  function safeDisposeBridge(bridge: TBridge | undefined): void {
    if (!bridge) {
      return;
    }
    disposingBridges.add(bridge);
    bridge.dispose();
  }

  function clearTimerForDoc(key: string, relativePath: string): void {
    const timerKey = `${key}::${relativePath}`;
    const timer = diagTimers.get(timerKey);
    if (timer !== undefined) {
      clearTimeout(timer);
      diagTimers.delete(timerKey);
    }
  }

  function clearTimersForKey(key: string): void {
    const prefix = `${key}::`;
    for (const [timerKey, timer] of diagTimers.entries()) {
      if (timerKey.startsWith(prefix)) {
        clearTimeout(timer);
        diagTimers.delete(timerKey);
      }
    }
  }

  function clearProvidersForKey(key: string): void {
    const list = providerDisposables.get(key);
    if (list) {
      providerDisposables.delete(key);
      for (const item of list) {
        item.dispose();
      }
    }
  }

  function clearOpenedDocsForKey(key: string): void {
    const prefix = `${key}::`;
    for (const docKey of openedDocs.keys()) {
      if (docKey.startsWith(prefix)) {
        openedDocs.delete(docKey);
      }
    }
  }

  function scheduleDiagnostics(
    key: string,
    bridge: TBridge,
    relativePath: string,
    delayMs = 250,
  ): void {
    if (!bridge.supportsPullDiagnostics) {
      return;
    }
    const timerKey = `${key}::${relativePath}`;
    const prev = diagTimers.get(timerKey);
    if (prev !== undefined) {
      clearTimeout(prev);
    }
    diagTimers.set(
      timerKey,
      setTimeout(() => {
        diagTimers.delete(timerKey);
        if (
          disposingBridges.has(bridge) ||
          bridge.currentState !== "ready" ||
          !openedDocs.has(timerKey)
        ) {
          return;
        }
        void bridge.requestDocumentDiagnostics(relativePath).catch(() => {
          // 忽略项目加载期或文档关闭导致的瞬时拉取失败
        });
      }, delayMs),
    );
  }

  function teardownKey(
    key: string,
    rootPath: string,
    languageId: string,
    serverId?: string,
    targetBridge?: TBridge,
  ): void {
    const active = bridges.get(key);
    if (targetBridge && active && active !== targetBridge) {
      return;
    }
    const resolvedServerId =
      serverId ?? knownServerIds.get(key) ?? findAvailableServer(languageId)?.serverId;
    if (targetBridge) {
      if (pendingBridges.get(key) === targetBridge) {
        pendingBridges.delete(key);
      }
      safeDisposeBridge(targetBridge);
    }
    if (active && (!targetBridge || active === targetBridge)) {
      bridges.delete(key);
      safeDisposeBridge(active);
    }
    const pending = pendingBridges.get(key);
    if (!targetBridge && pending) {
      pendingBridges.delete(key);
      safeDisposeBridge(pending);
    }
    if (!bridges.has(key) && !pendingBridges.has(key)) {
      knownServerIds.delete(key);
    }
    clearTimersForKey(key);
    clearProvidersForKey(key);
    clearOpenedDocsForKey(key);
    if (resolvedServerId) {
      options.clearServerMarkers(rootPath, languageId, resolvedServerId);
    }
  }

  function markFailedAndCleanup(
    key: string,
    rootPath: string,
    server: LspServerItem,
    targetBridge?: TBridge,
  ): void {
    const active = bridges.get(key);
    if (targetBridge && active && active !== targetBridge) {
      return;
    }
    const wasNewFailure = !failedKeys.has(key);
    const hadActiveBridge = Boolean(active);
    failedKeys.add(key);
    teardownKey(key, rootPath, server.languageId, server.serverId, targetBridge);
    if (hadActiveBridge || wasNewFailure) {
      options.onBridgeInvalidated?.();
    }
    options.onStateRevisionChange();
  }

  function findAvailableServer(languageId: string): LspServerItem | undefined {
    if (!languageId) {
      return undefined;
    }
    return options.getLspServers().find((s) => s.available && s.languageId === languageId);
  }

  function hasFailed(rootPath: string, languageId: string): boolean {
    if (!rootPath || !languageId) {
      return false;
    }
    return failedKeys.has(makeKey(rootPath, languageId));
  }

  function findUsableServer(rootPath: string, languageId: string): LspServerItem | undefined {
    if (!options.canUseLsp() || !rootPath || rootPath !== options.getRootPath()) {
      return undefined;
    }
    const server = findAvailableServer(languageId);
    if (!server) {
      return undefined;
    }
    if (failedKeys.has(makeKey(rootPath, server.languageId))) {
      return undefined;
    }
    return server;
  }

  function getBridge(rootPath: string, languageId: string): TBridge | undefined {
    if (!rootPath || !languageId) {
      return undefined;
    }
    return bridges.get(makeKey(rootPath, languageId));
  }

  function resolveNativeState(rootPath: string, languageId: string): ProjectState | null {
    const server = findUsableServer(rootPath, languageId);
    if (!server) {
      return null;
    }
    const key = makeKey(rootPath, server.languageId);
    const bridge = bridges.get(key);
    if (bridge?.currentState === "ready") {
      return {
        label: "LSP",
        detail: `${server.displayName} · 宿主机完整语言服务`,
      };
    }
    return {
      label: "LSP 加载中",
      detail: `正在连接宿主机 ${server.displayName}…`,
    };
  }

  function syncOpenMatchingTabs(
    key: string,
    rootPath: string,
    server: LspServerItem,
    bridge: TBridge,
  ): void {
    if (disposingBridges.has(bridge) || bridge.currentState !== "ready") {
      return;
    }
    const openTabs = options.getOpenTabs();
    const activeKey = options.getActiveTab()?.key;
    let openedAnyNewDoc = false;
    for (const openTab of openTabs) {
      if (
        openTab.isBinary ||
        openTab.isTooLarge ||
        openTab.rootPath !== rootPath ||
        openTab.resolvedLanguageId !== server.languageId
      ) {
        continue;
      }
      const docKey = `${key}::${openTab.relativePath}`;
      const prevVer = openedDocs.get(docKey);
      if (prevVer !== undefined && options.getModelVersion) {
        const currentVer = options.getModelVersion(openTab.key);
        if (currentVer === null || currentVer === prevVer) {
          continue;
        }
      }
      const snapshot = options.getModelSnapshot(openTab.key);
      if (!snapshot) {
        continue;
      }
      const isActive = openTab.key === activeKey;
      if (prevVer === undefined) {
        options.clearOfflineMarkers(openTab.key);
        openedDocs.set(docKey, snapshot.version);
        bridge.didOpen(openTab.relativePath, server.languageId, snapshot.version, snapshot.value);
        scheduleDiagnostics(key, bridge, openTab.relativePath, isActive ? 300 : 450);
        openedAnyNewDoc = true;
      } else if (snapshot.version !== prevVer) {
        options.clearOfflineMarkers(openTab.key);
        openedDocs.set(docKey, snapshot.version);
        bridge.didChange(openTab.relativePath, snapshot.version, snapshot.value);
        scheduleDiagnostics(key, bridge, openTab.relativePath, isActive ? 500 : 650);
      }
    }
    if (openedAnyNewDoc && bridge.currentState === "ready") {
      options.onBridgeActivated?.(bridge);
    }
  }

  async function ensureForActiveTab(): Promise<void> {
    if (!options.canUseLsp()) {
      return;
    }
    const tab = options.getActiveTab();
    const rootPath = options.getRootPath();
    if (!tab || !rootPath || tab.isBinary || tab.isTooLarge || tab.rootPath !== rootPath) {
      return;
    }
    const server = findUsableServer(rootPath, tab.resolvedLanguageId);
    if (!server) {
      return;
    }
    const key = makeKey(rootPath, server.languageId);
    let bridge = bridges.get(key);
    if (!bridge) {
      let pending = connecting.get(key);
      if (!pending) {
        const lspApi = options.getLspApi();
        if (!lspApi) {
          return;
        }
        const currentGen = generation;
        let createdRef: TBridge | undefined;
        const attempt = (async (): Promise<TBridge | undefined> => {
          options.onStateRevisionChange();
          let ticket;
          try {
            ticket = await lspApi.createLspTicket({
              rootPath,
              languageId: server.languageId,
            });
          } catch {
            if (currentGen === generation && options.getRootPath() === rootPath) {
              markFailedAndCleanup(key, rootPath, server);
            }
            return undefined;
          }
          if (
            currentGen !== generation ||
            options.getRootPath() !== rootPath ||
            !options.canUseLsp()
          ) {
            return undefined;
          }

          const created = createBridge({
            rootPath,
            languageId: server.languageId,
            ticket,
            onStateChange: (state) => {
              if (
                disposingBridges.has(created) ||
                currentGen !== generation ||
                options.getRootPath() !== rootPath
              ) {
                return;
              }
              if (state === "connecting") {
                options.onStateRevisionChange();
              } else if (state === "ready") {
                options.onStateRevisionChange();
              } else if (state === "error" || state === "closed") {
                markFailedAndCleanup(key, rootPath, server, created);
              }
            },
            onDiagnosticsRefresh: () => {
              if (
                disposingBridges.has(created) ||
                currentGen !== generation ||
                options.getRootPath() !== rootPath
              ) {
                return;
              }
              for (const openTab of options.getOpenTabs()) {
                if (
                  openTab.rootPath === rootPath &&
                  openTab.resolvedLanguageId === server.languageId
                ) {
                  scheduleDiagnostics(key, created, openTab.relativePath, 150);
                }
              }
            },
            onDiagnostics: (relPath, markers) => {
              if (
                disposingBridges.has(created) ||
                currentGen !== generation ||
                options.getRootPath() !== rootPath ||
                !openedDocs.has(`${key}::${relPath}`)
              ) {
                return;
              }
              options.applyDiagnostics(rootPath, server, relPath, markers);
            },
          });
          createdRef = created;
          knownServerIds.set(key, server.serverId);
          pendingBridges.set(key, created);

          try {
            await created.connect();
            if (pendingBridges.get(key) === created) {
              pendingBridges.delete(key);
            }
            if (
              disposingBridges.has(created) ||
              currentGen !== generation ||
              options.getRootPath() !== rootPath ||
              !options.canUseLsp() ||
              !findAvailableServer(server.languageId)
            ) {
              safeDisposeBridge(created);
              return undefined;
            }
            failedKeys.delete(key);
            knownServerIds.set(key, server.serverId);
            bridges.set(key, created);
            if (!providerDisposables.has(key)) {
              providerDisposables.set(
                key,
                options.registerProviders(key, server, rootPath, created),
              );
            }
            options.onStateRevisionChange();
            syncOpenMatchingTabs(key, rootPath, server, created);
            return created;
          } catch {
            if (pendingBridges.get(key) === created) {
              pendingBridges.delete(key);
            }
            const shouldFail =
              !disposingBridges.has(created) &&
              currentGen === generation &&
              options.getRootPath() === rootPath;
            safeDisposeBridge(created);
            if (shouldFail) {
              markFailedAndCleanup(key, rootPath, server, created);
            }
            return undefined;
          }
        })().finally(() => {
          if (createdRef && pendingBridges.get(key) === createdRef) {
            pendingBridges.delete(key);
          }
          if (connecting.get(key) === attempt) {
            connecting.delete(key);
          }
        });

        connecting.set(key, attempt);
        pending = attempt;
      }
      bridge = await pending;
      if (!bridge || !options.canUseLsp() || options.getRootPath() !== rootPath) {
        return;
      }
    }

    syncOpenMatchingTabs(key, rootPath, server, bridge);
  }

  function notifyBackgroundContentChange(
    rootPath: string,
    languageId: string,
    relativePath: string,
    version: number,
    value: string,
  ): void {
    const key = makeKey(rootPath, languageId);
    const docKey = `${key}::${relativePath}`;
    if (!openedDocs.has(docKey)) {
      return;
    }
    openedDocs.set(docKey, version);
    const bridge = bridges.get(key);
    if (bridge) {
      bridge.didChange(relativePath, version, value);
      scheduleDiagnostics(key, bridge, relativePath, 500);
    }
  }

  function notifyDocumentSaved(
    rootPath: string,
    languageId: string,
    relativePath: string,
    content: string,
  ): void {
    bridges.get(makeKey(rootPath, languageId))?.didSave(relativePath, content);
  }

  function notifyDocumentClosed(
    rootPath: string,
    languageId: string,
    relativePath: string,
  ): boolean {
    const key = makeKey(rootPath, languageId);
    clearTimerForDoc(key, relativePath);
    if (!openedDocs.delete(`${key}::${relativePath}`)) {
      return false;
    }
    bridges.get(key)?.didClose(relativePath);
    return true;
  }

  function syncAvailableServers(): void {
    let changed = false;
    if (failedKeys.size > 0) {
      failedKeys.clear();
      changed = true;
    }
    for (const key of Array.from(bridges.keys())) {
      const sep = key.indexOf("::");
      if (sep < 0) {
        continue;
      }
      const rootPath = key.slice(0, sep);
      const languageId = key.slice(sep + 2);
      if (!findAvailableServer(languageId)) {
        teardownKey(key, rootPath, languageId);
        changed = true;
      }
    }
    if (changed) {
      options.onBridgeInvalidated?.();
      options.onStateRevisionChange();
    }
    void ensureForActiveTab();
  }

  function retryFailed(rootPath?: string): void {
    let cleared = false;
    if (!rootPath) {
      if (failedKeys.size > 0) {
        failedKeys.clear();
        cleared = true;
      }
    } else {
      const prefix = `${rootPath}::`;
      for (const key of Array.from(failedKeys)) {
        if (key.startsWith(prefix)) {
          failedKeys.delete(key);
          cleared = true;
        }
      }
    }
    if (cleared) {
      options.onStateRevisionChange();
    }
    void ensureForActiveTab();
  }

  function disposeAll(): void {
    generation++;
    for (const timer of diagTimers.values()) {
      clearTimeout(timer);
    }
    diagTimers.clear();
    for (const list of providerDisposables.values()) {
      for (const item of list) {
        item.dispose();
      }
    }
    providerDisposables.clear();
    for (const pendingBridge of pendingBridges.values()) {
      safeDisposeBridge(pendingBridge);
    }
    pendingBridges.clear();
    connecting.clear();
    for (const bridge of bridges.values()) {
      safeDisposeBridge(bridge);
    }
    bridges.clear();
    knownServerIds.clear();
    openedDocs.clear();
    failedKeys.clear();
  }

  return {
    findAvailableServer,
    findUsableServer,
    hasFailed,
    getBridge,
    resolveNativeState,
    ensureForActiveTab,
    notifyBackgroundContentChange,
    notifyDocumentSaved,
    notifyDocumentClosed,
    syncAvailableServers,
    retryFailed,
    disposeAll,
  };
}
