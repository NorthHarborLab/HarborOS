import type { DesktopHostLogs, DesktopHostRegistry } from "@desktop/contracts";
import {
  nativeClient,
  ensureSuccess,
  unavailable,
  type ActionResult,
} from "../hostServices/native";
import { hostAccess, type HostAccess } from "../hostShared/access";
const resource = "host.logs";
export const canUseHostLogs = hostAccess("hostLogs", resource);
interface JournalEntry {
  timestampMs: number;
  unit: string;
  priority: string;
  pid: number;
  message: string;
}
// The legacy SDK only passes retainDays. Journal vacuum requires a separate size decision.
const messages = {
  "zh-CN": {
    vacuum:
      "按大小清理日志会删除最旧的归档，无法保证保留指定天数。请输入要保留的日志大小上限（16–10240 MiB），或取消。",
  },
  "en-US": {
    vacuum:
      "Vacuum removes the oldest archived logs and cannot guarantee a number of days. Enter the size to keep (16–10240 MiB), or cancel.",
  },
};
function promptSize() {
  if (typeof window === "undefined" || !window.prompt) return undefined;
  const lang = window.document?.documentElement.lang || window.navigator?.language || "zh-CN";
  const t = (key: "vacuum") => messages[lang.startsWith("zh") ? "zh-CN" : "en-US"][key];
  const value = window.prompt(t("vacuum"));
  if (value === null) throw new DOMException("cancelled", "AbortError");
  return /^\d+$/.test(value.trim()) ? Number(value) : undefined;
}
export function createHostLogsBridge(options: HostAccess): DesktopHostLogs {
  const api = nativeClient(options, resource);
  const root = "/api/system/host";
  const journal = (query?: object) =>
    api.get<{ entries: JournalEntry[]; collectedAtMs: number }>(root + "/logs", query);
  return {
    async backup() {
      api.check("manage");
      return unavailable();
    },
    async cleanup(input) {
      api.check("manage");
      // A time-based policy cannot safely be converted into a size limit.
      if (input.confirmed !== true) throw new Error("confirmation_required");
      const maxSizeMb = "maxSizeMb" in input ? input.maxSizeMb : promptSize();
      if (
        typeof maxSizeMb !== "number" ||
        !Number.isInteger(maxSizeMb) ||
        maxSizeMb < 16 ||
        maxSizeMb > 10240
      )
        throw new Error("maxSizeMb_required");
      ensureSuccess(await api.write<ActionResult>(root + "/logs/vacuum", { maxSizeMb }));
      return { retainDays: input.retainDays };
    },
    async schedule() {
      api.check();
      return {
        logCleanupEnabled: false,
        retainDays: 30,
        backupBeforeCleanup: false,
        logScheduleKind: "interval",
        logIntervalSeconds: 86400,
        logCronExpression: null,
        partitionsEnabled: false,
        deliveryHistoryRetentionDays: 30,
        partitionScheduleKind: "interval",
        partitionIntervalSeconds: 86400,
        partitionCronExpression: null,
        timeZoneId: "UTC",
        revision: "",
        updatedAtUtc: "",
        synced: false,
      };
    },
    updateSchedule: unavailable,
    async sources() {
      const { entries } = await journal();
      return {
        journaldAvailable: true,
        hostAgentConnected: true,
        units: [...new Set(entries.map((e) => e.unit).filter(Boolean))].sort(),
      };
    },
    async query(q = {}) {
      const { entries, collectedAtMs } = await journal({
        unit: q.unit,
        priority: q.priority === "all" ? undefined : q.priority,
        search: q.search,
        lines: q.limit,
      });
      const items = entries
        .filter((e) => !q.sinceMinutes || e.timestampMs >= collectedAtMs - q.sinceMinutes * 60000)
        .slice(0, q.limit)
        .map((e, i) => ({
          cursor: e.timestampMs + "-" + i,
          timestamp: new Date(e.timestampMs).toISOString(),
          unit: e.unit,
          priority: e.priority,
          pid: e.pid || null,
          identifier: e.unit,
          message: e.message,
        }));
      return { journaldAvailable: true, notice: null, totalReturned: items.length, items };
    },
    async toolchains() {
      const data = await api.get<{
        osDescription: string;
        kernelVersion: string;
        architecture: string;
        registries?: DesktopHostRegistry[];
        sources?: DesktopHostRegistry[];
        aptSources?: { entry: string; filePath: string }[];
        collectedAtMs?: number;
        items: {
          name: string;
          category: string;
          installed: boolean;
          binaryPath: string;
          version: string;
        }[];
      }>(root + "/toolchain");
      const { items } = data;
      const toolchains = items.map((t) => ({
        id: t.name,
        name: t.name,
        category: t.category,
        installed: t.installed,
        version: t.version || null,
        executablePath: t.binaryPath || null,
        hint: null,
      }));
      return {
        osDescription: data.osDescription,
        kernelVersion: data.kernelVersion,
        architecture: data.architecture,
        capturedAt: new Date(data.collectedAtMs ?? Date.now()).toISOString(),
        installedCount: items.filter((t) => t.installed).length,
        totalProbed: items.length,
        toolchains,
        registries:
          data.registries ??
          data.sources ??
          data.aptSources?.map(({ entry, filePath }) => ({
            ecosystem: "apt",
            source: entry,
            configPath: filePath,
          })) ??
          [],
      };
    },
  };
}
