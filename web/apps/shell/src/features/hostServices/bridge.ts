import type { DesktopHostServices } from "@desktop/contracts";
import {
  nativeClient,
  serviceItem,
  pageItems,
  required,
  ensureSuccess,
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
  let favorites = new Set<string>();
  async function loadFavorites() {
    const result = await api.get<{ units: string[] }>(root + "/favorites");
    favorites = new Set(Array.isArray(result.units) ? result.units : []);
    return favorites;
  }
  async function services(search?: string) {
    const [{ items, agentConnected, totalMemoryBytes }, favs] = await Promise.all([
      api.get<ServiceList>(root, { search }),
      loadFavorites(),
    ]);
    const mapped = items.map((s) => ({
      ...serviceItem(s),
      favorite: favs.has(s.unit),
      canControl: agentConnected && api.can("control"),
    }));
    const computedMemory = mapped.reduce(
      (sum, item) => sum + (item.memoryCurrentBytes !== null && item.memoryCurrentBytes > 0 ? item.memoryCurrentBytes : 0),
      0,
    );
    return {
      hostAgentConnected: agentConnected,
      totalMemoryBytes:
        typeof totalMemoryBytes === "number" && Number.isFinite(totalMemoryBytes) && totalMemoryBytes > 0
          ? totalMemoryBytes
          : computedMemory,
      items: mapped,
    };
  }
  async function find(unit: string) {
    return required((await services(unit)).items.find((s) => s.unitName === unit));
  }
  return {
    async list(q = {}) {
      const { items, hostAgentConnected, totalMemoryBytes } = await services();
      const isRunning = (state: string) => state === "active" || state === "reloading";
      const running = items.filter((i) => isRunning(i.activeState));
      const failed = items.filter((i) => i.activeState === "failed");
      const enabled = items.filter((i) => /^enabled/i.test(i.unitFileState));
      const starred = items.filter((i) => i.favorite);
      const stateFiltered = {
        all: items,
        running,
        failed,
        enabled,
        favorites: starred,
        inactive: items.filter((i) => !isRunning(i.activeState) && i.activeState !== "failed"),
      }[q.state ?? "all"];
      const needle = (q.search ?? "").trim().toLowerCase();
      const filtered = needle
        ? stateFiltered.filter(
            (item) =>
              item.unitName.toLowerCase().includes(needle) ||
              item.displayName.toLowerCase().includes(needle) ||
              item.description.toLowerCase().includes(needle),
          )
        : [...stateFiltered];
      const descending = q.sortOrder === "desc";
      const sortBy = q.sortBy ?? "favorite";
      filtered.sort((a, b) => {
        if (sortBy === "memory") {
          const left = a.memoryCurrentBytes;
          const right = b.memoryCurrentBytes;
          if (left === null && right === null) return a.unitName.localeCompare(b.unitName);
          if (left === null) return 1;
          if (right === null) return -1;
          return left !== right
            ? (left - right) * (descending ? -1 : 1)
            : a.unitName.localeCompare(b.unitName);
        }
        if (sortBy === "cpu") {
          const left = a.cpuUsagePercent;
          const right = b.cpuUsagePercent;
          if (left === null && right === null) return a.unitName.localeCompare(b.unitName);
          if (left === null) return 1;
          if (right === null) return -1;
          return left !== right
            ? (left - right) * (descending ? -1 : 1)
            : a.unitName.localeCompare(b.unitName);
        }
        if (sortBy === "favorite") {
          const diff = Number(a.favorite) - Number(b.favorite);
          return diff !== 0
            ? diff * (descending ? -1 : 1)
            : a.unitName.localeCompare(b.unitName);
        }
        if (sortBy === "unitFileState") {
          const diff = Number(/^enabled/i.test(a.unitFileState)) - Number(/^enabled/i.test(b.unitFileState));
          if (diff !== 0) return diff * (descending ? -1 : 1);
          const stateDiff = a.unitFileState.localeCompare(b.unitFileState);
          return stateDiff !== 0 ? stateDiff : a.unitName.localeCompare(b.unitName);
        }
        const cmp = String(a[sortBy]).localeCompare(String(b[sortBy]));
        return cmp !== 0 ? cmp * (descending ? -1 : 1) : a.unitName.localeCompare(b.unitName);
      });
      return {
        hostAgentConnected,
        summary: {
          total: items.length,
          running: running.length,
          failed: failed.length,
          enabled: enabled.length,
          favorites: starred.length,
          totalMemoryBytes,
        },
        ...pageItems(filtered, q.page, q.pageSize),
      };
    },
    async detail(unit) {
      const response = await api.get<{
        service: ServiceList["items"][number];
        fragmentPath: string | null;
        execMainStatus: number | null;
        cpuTimeMs: number | null;
        unitFileContent: string;
      }>(root + "/" + encodeURIComponent(unit) + "/detail");
      const mapped = serviceItem(response.service);
      return {
        service: {
          ...mapped,
          favorite: favorites.has(mapped.unitName),
          canControl: api.can("control"),
        },
        fragmentPath: response.fragmentPath ?? null,
        execMainStatus: response.execMainStatus ?? null,
        cpuTimeMs: response.cpuTimeMs ?? null,
        unitFileContent: response.unitFileContent ?? "",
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
      ensureSuccess(
        await api.write<ActionResult>(
          root + "/" + encodeURIComponent(unit) + "/action",
          { action },
          "control",
        ),
      );
      return find(unit);
    },
    async daemonReload() {
      api.check("control");
      ensureSuccess(await api.write<ActionResult>(root + "/daemon-reload", {}, "control"));
      return { reloaded: true };
    },
    async setFavorite(unitName, favorite) {
      api.check();
      const result = await api.write<{ unitName: string; favorite: boolean }>(
        root + "/" + encodeURIComponent(unitName) + "/favorite",
        { favorite },
        "read",
        "PUT",
        false,
      );
      if (result.favorite) favorites.add(result.unitName);
      else favorites.delete(result.unitName);
      return result;
    },
  };
}
