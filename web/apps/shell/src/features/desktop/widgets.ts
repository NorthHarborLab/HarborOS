import { toRaw } from "vue";
import { canUseModulePermission } from "./moduleAccess";
import type { AppManifest } from "@desktop/core";
import type {
  WidgetBounds,
  DesktopPushState,
  DesktopWidgetDefinition,
  DesktopWidgets,
  DesktopTheme,
  DesktopContext,
  DesktopOpenParams,
  StorageService,
} from "@desktop/contracts";
import { createDesktopHost, encodeDesktopBootstrap } from "@desktop/sdk";
import { createStorageService } from "@desktop/storage";
import { createSnowflakeId } from "@desktop/core";
import { canUseAiManagement, createAiManagementBridge } from "../aiAdmin/bridge";
import { canUseHostMonitor, createHostMonitorBridge } from "../hostMonitor/bridge";
import type { createMonitorHub } from "../hostMonitor/stream";
import type { DesktopLayout, WidgetPlacement } from "./layout";
import { gridColumns } from "./gridSettings";
export interface WidgetItem {
  app: AppManifest;
  definition: DesktopWidgetDefinition;
  placement: WidgetPlacement;
}
export function sameWidget(a: WidgetPlacement, b: WidgetPlacement) {
  return a.id === b.id && a.appId === b.appId;
}
export function fitWidgets(placements: WidgetPlacement[], apps: AppManifest[], columns: number) {
  const taken = new Set<number>();
  const initial = new Set<number>();
  const cells = (w: WidgetPlacement) =>
    Array.from(
      { length: w.columns * w.rows },
      (_, i) => (w.row + Math.floor(i / w.columns)) * columns + w.col + (i % w.columns),
    ).filter((_, i) => w.col + (i % w.columns) < columns);
  const items: WidgetItem[] = [];
  for (const input of placements) {
    const app = apps.find((a) => a.id === input.appId);
    const definition = app?.widgets?.find((w) => w.id === input.id);
    if (!app || !definition) continue;
    const { minSize: min, maxSize: max } = definition;
    const w = {
      ...input,
      columns: Math.max(min.columns, Math.min(input.columns, columns, max.columns)),
      rows: Math.max(min.rows, Math.min(input.rows, max.rows)),
    };
    w.col = Math.max(0, Math.min(columns - w.columns, w.col));
    w.row = Math.max(0, Math.min(255, w.row));
    const free = definition.snapToGrid === false;
    if (!free) delete w.position;
    // Use an empty cell as a starting point only. A freely placed widget never reserves cells.
    const occupied = () => cells(w).some((c) => taken.has(c) || (free && initial.has(c)));
    if (!w.position && occupied()) {
      w.row = 0;
      w.col = 0;
      while (occupied()) {
        if (++w.col + w.columns > columns) {
          w.col = 0;
          w.row++;
        }
      }
    }
    if (!w.position) cells(w).forEach((c) => (free ? initial : taken).add(c));
    items.push({ app, definition, placement: w });
  }
  return { items, taken };
}
export function widgetLayout(layout: DesktopLayout, apps: AppManifest[], columns: number) {
  const { items, taken } = fitWidgets(layout.widgets ?? [], apps, columns);
  let next = 0;
  const entries = layout.entries.map((entry) => {
    let index = entry.cell.row * columns + Math.min(entry.cell.col, columns - 1);
    if (taken.has(index)) {
      while (taken.has(next)) next++;
      index = next;
    }
    taken.add(index);
    return { ...entry, cell: { col: index % columns, row: Math.floor(index / columns) } };
  });
  return { items, entries };
}
export function createWidgets(options: {
  layout: () => DesktopLayout;
  update: (layout: DesktopLayout) => void;
  apps: () => AppManifest[];
  identity: () => { accountId: string; environmentId: string } | undefined;
  active: () => boolean;
  permissions: () => string[];
  generation: () => number;
  theme: () => DesktopTheme;
  timeZone?: () => string;
  wrapStorage?: (appId: string, base: StorageService) => StorageService;
  pushState: () => DesktopPushState;
  monitor: ReturnType<typeof createMonitorHub>;
  open: (app: AppManifest, params?: DesktopOpenParams) => Promise<unknown>;
  confirm: (text: string) => Promise<boolean>;
}) {
  type WidgetHost = ReturnType<typeof createDesktopHost>;
  const frames = new Set<{ app: AppManifest; host: WidgetHost; allowed: () => boolean }>();
  function forEachFrame(visit: (app: AppManifest, host: WidgetHost) => void) {
    for (const frame of frames) if (frame.allowed()) visit(frame.app, frame.host);
  }
  const current = (app: AppManifest) =>
    options
      .apps()
      .find((a) => a.id === app.id && a.version === app.version && a.entryUrl === app.entryUrl);
  const placed = () => options.layout().widgets ?? [];
  const added = (app: AppManifest, id: string) =>
    placed().some((w) => w.id === id && w.appId === app.id);
  function place(w: WidgetPlacement) {
    const others = placed().filter((old) => !sameWidget(w, old));
    const columns = gridColumns(innerWidth, options.layout().grid);
    const adjusted = fitWidgets([...others, w], options.apps(), columns).items.find((item) =>
      sameWidget(item.placement, w),
    );
    if (adjusted && adjusted.placement.row <= 255)
      options.update({ ...options.layout(), widgets: [...others, adjusted.placement] });
  }
  function toggle(app: AppManifest, id: string, add: boolean) {
    const def = current(app)?.widgets?.find((w) => w.id === id);
    if (!options.active() || !def || added(app, id) === add) return false;
    if (add) {
      if (placed().length >= 64) return false;
      place({
        id,
        appId: app.id,
        col: Math.max(0, gridColumns(innerWidth, options.layout().grid) - def.defaultSize.columns),
        row: 0,
        ...def.defaultSize,
      });
    } else
      options.update({
        ...options.layout(),
        widgets: placed().filter((w) => w.appId !== app.id || w.id !== id),
      });
    return added(app, id) === add;
  }
  function api(
    app: AppManifest,
    signal: AbortSignal,
    popover?: (show: boolean) => void,
  ): DesktopWidgets {
    const check = () => {
      if (signal.aborted || !options.active() || !current(app)) throw new Error("应用已失效");
    };
    async function request(id: string, add: boolean) {
      check();
      const widget = current(app)?.widgets?.find((w) => w.id === id);
      if (!widget || added(app, id) === add) return false;
      if (
        !(await options.confirm((add ? "添加到桌面" : "从桌面移除") + "「" + widget.name + "」？"))
      )
        return false;
      check();
      return toggle(app, id, add);
    }
    return {
      async list() {
        check();
        return (current(app)?.widgets ?? []).map((def) => ({
          ...structuredClone(toRaw(def)),
          added: added(app, def.id),
        }));
      },
      add: (id) => request(id, true),
      remove: (id) => request(id, false),
      async openApp(params) {
        check();
        await options.open(app, params);
      },
      async openPopover() {
        check();
        popover?.(true);
      },
      async closePopover() {
        check();
        popover?.(false);
      },
    };
  }
  function frame(item: WidgetItem, detail: boolean, popover: (show: boolean) => void) {
    const { app, definition } = item;
    const owner = options.identity()!;
    const theme = options.theme();
    const context: DesktopContext = {
      ...owner,
      pushState: options.pushState(),
      appId: app.id,
      generation: options.generation(),
      instanceId: createSnowflakeId(),
      sessionId: createSnowflakeId(),
      theme: theme.mode,
      accentColor: theme.accentColor,
      timeZone: options.timeZone?.() ?? "Asia/Shanghai",
      widget: {
        id: definition.id,
        mode: detail ? "widget-popover" : "widget",
        columns: item.placement.columns,
        rows: item.placement.rows,
        width: 0,
        height: 0,
      },
    };
    const url = new URL(app.entryUrl);
    url.hash =
      "desktop=" +
      encodeDesktopBootstrap({
        hostOrigin: location.origin,
        instanceId: context.instanceId,
        sessionId: context.sessionId,
        generation: context.generation,
      });
    let controller: AbortController | undefined;
    let host: ReturnType<typeof createDesktopHost> | undefined;
    const allowed = () =>
      options.active() &&
      options.generation() === context.generation &&
      options.identity()?.accountId === owner.accountId &&
      added(app, definition.id) &&
      !!current(app)?.widgets?.some((w) => w.id === definition.id);
    function dispose() {
      controller?.abort();
      host?.destroy("widget-unmounted");
      host = undefined;
    }
    function attach(target: Window, ready: () => void) {
      dispose();
      if (!allowed()) return;
      controller = new AbortController();
      const { signal } = controller;
      const rawStorage = createStorageService({ ...owner, appId: app.id });
      const storage = options.wrapStorage ? options.wrapStorage(app.id, rawStorage) : rawStorage;
      signal.addEventListener("abort", () => storage.dispose?.(), { once: true });
      const noop = () => undefined;
      host = createDesktopHost({
        context,
        storage,
        targetOrigin: url.origin,
        targetWindow: target,
        permissions: {
          can: (permission) =>
            allowed() &&
            /\/(read|list)$/u.test(permission) &&
            canUseModulePermission(app, current(app), options.permissions(), permission),
        },
        window: { focus: noop, close: noop, open: noop, setDirty: noop, setTitle: noop },
        widgets: api(app, signal, popover),
        appBackend:
          app.mbpkgBackend === true
            ? {
                async request(input) {
                  if (!allowed()) {
                    throw Object.assign(new Error("小组件无权访问"), {
                      code: "FORBIDDEN",
                      status: 403,
                    });
                  }
                  const relPath = input.path.startsWith("/") ? input.path : `/${input.path}`;
                  if (relPath.includes("..") || relPath.includes("\\")) {
                    throw Object.assign(new Error("无效的请求路径"), {
                      code: "INVALID_ARGUMENT",
                      status: 400,
                    });
                  }
                  const url = new URL(
                    `/api/apps/${encodeURIComponent(app.id)}${relPath}`,
                    location.origin,
                  );
                  if (input.query) {
                    for (const [k, v] of Object.entries(input.query)) {
                      if (v !== null && v !== undefined) url.searchParams.set(k, String(v));
                    }
                  }
                  const method = input.method ?? "GET";
                  const headers = new Headers(input.headers);
                  headers.set("X-MistyBerry-Shell", "1");
                  let body: BodyInit | undefined;
                  if (input.body !== undefined && method !== "GET") {
                    if (typeof input.body === "string") {
                      body = input.body;
                    } else if (input.body instanceof ArrayBuffer) {
                      if (!headers.has("Content-Type"))
                        headers.set("Content-Type", "application/octet-stream");
                      body = input.body;
                    } else if (ArrayBuffer.isView(input.body)) {
                      if (!headers.has("Content-Type"))
                        headers.set("Content-Type", "application/octet-stream");
                      const copy = new Uint8Array(input.body.byteLength);
                      copy.set(
                        new Uint8Array(
                          input.body.buffer,
                          input.body.byteOffset,
                          input.body.byteLength,
                        ),
                      );
                      body = copy;
                    } else if (typeof Blob !== "undefined" && input.body instanceof Blob) {
                      body = input.body;
                    } else {
                      if (!headers.has("Content-Type"))
                        headers.set("Content-Type", "application/json");
                      body = JSON.stringify(input.body);
                    }
                  }
                  const timeoutController =
                    typeof input.timeoutMs === "number" &&
                    Number.isFinite(input.timeoutMs) &&
                    input.timeoutMs > 0
                      ? new AbortController()
                      : undefined;
                  const timeoutId = timeoutController
                    ? setTimeout(
                        () => timeoutController.abort(new Error("后端请求超时")),
                        input.timeoutMs,
                      )
                    : undefined;
                  const onSignalAbort = timeoutController
                    ? () => timeoutController.abort(signal.reason)
                    : undefined;
                  if (timeoutController && onSignalAbort) {
                    if (signal.aborted) timeoutController.abort(signal.reason);
                    else signal.addEventListener("abort", onSignalAbort, { once: true });
                  }
                  try {
                    const response = await fetch(url.pathname + url.search, {
                      method,
                      headers,
                      body,
                      credentials: "same-origin",
                      cache: "no-store",
                      signal: timeoutController ? timeoutController.signal : signal,
                    });
                    const respHeaders: Record<string, string> = {};
                    response.headers.forEach((v, k) => {
                      respHeaders[k] = v;
                    });
                    if (input.responseType === "bytes") {
                      const bodyBytes = new Uint8Array(await response.arrayBuffer());
                      const bodyText =
                        response.status >= 200 && response.status < 300
                          ? ""
                          : new TextDecoder().decode(bodyBytes);
                      return { status: response.status, headers: respHeaders, bodyText, bodyBytes };
                    }
                    const bodyText = await response.text();
                    return { status: response.status, headers: respHeaders, bodyText };
                  } catch (error) {
                    if (timeoutController?.signal.aborted && !signal.aborted) {
                      throw Object.assign(new Error("后端请求超时"), {
                        code: "TIMEOUT",
                        status: 504,
                      });
                    }
                    throw error;
                  } finally {
                    if (timeoutId !== undefined) clearTimeout(timeoutId);
                    if (onSignalAbort) signal.removeEventListener("abort", onSignalAbort);
                  }
                },
              }
            : undefined,
        monitor: options.monitor.bind(
          context.instanceId,
          true,
          () =>
            allowed() &&
            canUseHostMonitor(app, current(app), options.permissions(), "host.monitor/read"),
          (id, frame) => host?.emitMonitor(id, frame),
          signal,
        ),
        hostMonitor:
          app.hostMonitor === true
            ? createHostMonitorBridge({
                signal,
                active: allowed,
                can: (permission) =>
                  allowed() &&
                  permission === "host.monitor/read" &&
                  canUseHostMonitor(app, current(app), options.permissions(), "host.monitor/read"),
              })
            : undefined,
        aiAdmin:
          app.aiManagement === "invocations"
            ? createAiManagementBridge({
                kind: "invocations",
                emitStream: noop,
                signal,
                active: allowed,
                can: (permission) =>
                  allowed() &&
                  /\/(read|list)$/u.test(permission) &&
                  canUseAiManagement(
                    app,
                    current(app),
                    options.permissions(),
                    "invocations",
                    permission,
                  ),
                onChanged: async () => undefined,
              })
            : undefined,
        onReady: ready,
      });
      const frame = { app, host, allowed };
      frames.add(frame);
      signal.addEventListener("abort", () => frames.delete(frame), { once: true });
    }
    return {
      src: url.href,
      attach,
      dispose,
      theme: (theme: DesktopTheme) => host?.emitTheme(theme),
      visibility: (visible: boolean) => host?.emitVisibility(visible),
      resize: (bounds: WidgetBounds) => {
        Object.assign(context.widget!, bounds);
        host?.emitWidgetResize(bounds);
      },
    };
  }
  return { place, toggle, api, frame, forEachFrame, theme: options.theme };
}
export type WidgetServices = ReturnType<typeof createWidgets>;
