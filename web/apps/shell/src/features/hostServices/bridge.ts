import type { DesktopHostServices } from "@desktop/contracts";
import {
  nativeClient,
  serviceItem,
  pageItems,
  required,
  ensureSuccess,
  unavailable,
  type ActionResult,
  type ServiceList,
} from "./native";
import { canOpenApp, type AppManifest } from "@desktop/core";
import { canUseModulePermission } from "../desktop/moduleAccess";
export function canUseHostServices(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.hostServices === true &&
    installed.hostServices === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "host.service/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

export function createHostServicesBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
}): DesktopHostServices {
  const api = nativeClient(options, "host.service");
  const root = "/api/system/host/services";
  const favorites = new Set<string>();
  async function services(search?: string) {
    const { items, agentConnected } = await api.get<ServiceList>(root, { search });
    return {
      hostAgentConnected: agentConnected,
      items: items.map((s) => ({
        ...serviceItem(s),
        favorite: favorites.has(s.unit),
        canControl: agentConnected && api.can("control"),
      })),
    };
  }
  async function find(unit: string) {
    return required((await services(unit)).items.find((s) => s.unitName === unit));
  }
  return {
    async list(q = {}) {
      const { items, hostAgentConnected } = await services(q.search);
      const running = items.filter((i) => i.activeState === "active"),
        failed = items.filter((i) => i.activeState === "failed"),
        enabled = items.filter((i) => i.unitFileState === "enabled"),
        starred = items.filter((i) => i.favorite);
      const filtered = {
        all: items,
        running,
        failed,
        enabled,
        favorites: starred,
        inactive: items.filter((i) => i.activeState === "inactive"),
      }[q.state ?? "all"];
      const key = q.sortBy === "cpu" || q.sortBy === "memory" ? "unitName" : q.sortBy;
      if (key)
        filtered.sort(
          (a, b) =>
            String(a[key]).localeCompare(String(b[key])) * (q.sortOrder === "desc" ? -1 : 1),
        );
      return {
        hostAgentConnected,
        summary: {
          total: items.length,
          running: running.length,
          failed: failed.length,
          enabled: enabled.length,
          favorites: starred.length,
        },
        ...pageItems(filtered, q.page, q.pageSize),
      };
    },
    async detail(unit) {
      return {
        service: await find(unit),
        fragmentPath: null,
        execMainStatus: null,
        cpuTimeMs: null,
        unitFileContent: "",
      };
    },
    async logs(unit, q = {}) {
      const result = await api.get<{ unit: string; lines: string[]; collectedAtMs: number }>(
        root + "/" + encodeURIComponent(unit) + "/logs",
        { lines: q.lines },
      );
      return {
        unitName: result.unit,
        notice: null,
        items: result.lines
          .filter((line) => !q.search || line.includes(q.search))
          .map((message) => ({
            message,
            priority: "",
            timestamp: new Date(result.collectedAtMs).toISOString(),
            pid: null,
          })),
      };
    },
    async control(unit, action) {
      api.check("control");
      if (action === "reload") return unavailable();
      ensureSuccess(
        await api.write<ActionResult>(
          root + "/" + encodeURIComponent(unit) + "/action",
          { action },
          "control",
        ),
      );
      return find(unit);
    },
    daemonReload: unavailable,
    async setFavorite(unitName, favorite) {
      api.check();
      if (favorite) favorites.add(unitName);
      else favorites.delete(unitName);
      return { unitName, favorite };
    },
  };
}
