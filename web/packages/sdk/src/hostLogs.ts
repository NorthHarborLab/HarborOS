import type {
  DesktopHostLogs,
  DesktopHostLogsMethod,
  DesktopHostLogQuery,
} from "@desktop/contracts";
import { fields, invalid, positive, text, requireHost } from "./hostParams";
export function createHostLogsClient(
  call: <T>(method: DesktopHostLogsMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopHostLogs {
  return {
    backup: () => call("hostLogs.backup", {}, 125000),
    cleanup: (input) => call("hostLogs.cleanup", input, 35000),
    schedule: () => call("hostLogs.schedule", {}),
    updateSchedule: (input) => call("hostLogs.updateSchedule", { input }),
    sources: () => call("hostLogs.sources", {}),
    query: (query) => call("hostLogs.query", { query: query ?? {} }),
    toolchains: () => call("hostLogs.toolchains", {}, 30000),
  };
}
export async function dispatchHostLogs(
  method: DesktopHostLogsMethod,
  raw: unknown,
  service?: DesktopHostLogs,
) {
  requireHost(service);
  switch (method) {
    case "hostLogs.backup":
      fields(raw);
      return service.backup();
    case "hostLogs.cleanup": {
      const { retainDays, confirmed } = fields(raw, "retainDays", "confirmed");
      if (confirmed !== true) invalid();
      return service.cleanup({ retainDays: positive(retainDays, 3650), confirmed });
    }
    case "hostLogs.schedule":
      fields(raw);
      return service.schedule();
    case "hostLogs.updateSchedule": {
      const p = fields(
        fields(raw, "input").input,
        "logCleanupEnabled",
        "retainDays",
        "backupBeforeCleanup",
        "logScheduleKind",
        "logIntervalSeconds",
        "logCronExpression",
        "partitionsEnabled",
        "deliveryHistoryRetentionDays",
        "partitionScheduleKind",
        "partitionIntervalSeconds",
        "partitionCronExpression",
        "timeZoneId",
        "revision",
      );
      if (
        typeof p.logCleanupEnabled !== "boolean" ||
        typeof p.backupBeforeCleanup !== "boolean" ||
        typeof p.partitionsEnabled !== "boolean"
      )
        invalid();
      if (p.logScheduleKind !== "interval" && p.logScheduleKind !== "cron") invalid();
      if (p.partitionScheduleKind !== "interval" && p.partitionScheduleKind !== "cron") invalid();
      return service.updateSchedule({
        logCleanupEnabled: p.logCleanupEnabled,
        retainDays: positive(p.retainDays, 3650),
        backupBeforeCleanup: p.backupBeforeCleanup,
        logScheduleKind: p.logScheduleKind,
        logIntervalSeconds: positive(p.logIntervalSeconds, 31_536_000),
        logCronExpression:
          p.logCronExpression === null || p.logCronExpression === ""
            ? null
            : text(p.logCronExpression),
        partitionsEnabled: p.partitionsEnabled,
        deliveryHistoryRetentionDays: positive(p.deliveryHistoryRetentionDays, 3650),
        partitionScheduleKind: p.partitionScheduleKind,
        partitionIntervalSeconds: positive(p.partitionIntervalSeconds, 31_536_000),
        partitionCronExpression:
          p.partitionCronExpression === null || p.partitionCronExpression === ""
            ? null
            : text(p.partitionCronExpression),
        timeZoneId: text(p.timeZoneId),
        revision: p.revision == null || p.revision === "" ? null : text(p.revision),
      });
    }
    case "hostLogs.sources":
      fields(raw);
      return service.sources();
    case "hostLogs.toolchains":
      fields(raw);
      return service.toolchains();
    case "hostLogs.query": {
      const { query } = fields(raw, "query");
      const q = fields(
        query === undefined ? {} : query,
        "unit",
        "priority",
        "sinceMinutes",
        "search",
        "limit",
      );
      const input: DesktopHostLogQuery = {};
      if (q.unit !== undefined) input.unit = text(q.unit, /^[\w][\w@.:-]*$/);
      if (q.search !== undefined && q.search !== "") input.search = text(q.search);
      if (q.priority !== undefined) {
        if (
          q.priority !== "all" &&
          q.priority !== "err" &&
          q.priority !== "warning" &&
          q.priority !== "info" &&
          q.priority !== "debug"
        )
          invalid();
        input.priority = q.priority;
      }
      if (q.sinceMinutes !== undefined) input.sinceMinutes = positive(q.sinceMinutes, 10080);
      if (q.limit !== undefined) input.limit = positive(q.limit, 1000);
      return service.query(input);
    }
    default:
      return invalid();
  }
}
