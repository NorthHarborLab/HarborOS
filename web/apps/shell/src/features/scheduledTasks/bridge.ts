import type {
  DesktopScheduledTasks,
  ScheduledTaskConfiguration,
  ScheduledTaskExecution,
  ScheduledTaskQuery,
  ScheduledTaskRecord,
  ScheduledTaskState,
} from "@desktop/contracts";
import {
  appAccess,
  kernelClient,
  pageOf,
  required,
  unsupported,
} from "../identityAdministration/kernel";

export const canUseScheduledTaskManagement = appAccess(
  (app) => app.scheduledTaskManagement === true,
);
const path = "/api/system/tasks";
const target = (id: string) => path + "/" + encodeURIComponent(id);
interface JobInput {
  name: string;
  cronExpression: string;
  targetEndpoint: string;
  payloadJson: string | null;
  enabled: boolean;
}
interface Job extends JobInput {
  id: string;
  ownerAppId: string;
  nextRunMs: number | null;
  lastStatus: string | null;
  updatedAtMs: number;
}
interface Run {
  id: string;
  jobId: string;
  triggerKind: "manual" | "scheduled";
  status: string;
  outputSummary: string;
  startedAtMs: number;
  durationMs: number;
}
type Input = Partial<ScheduledTaskConfiguration> &
  Partial<Pick<JobInput, "targetEndpoint" | "payloadJson">>;
interface TaskBridge extends DesktopScheduledTasks {
  create(input: Input): ReturnType<DesktopScheduledTasks["create"]>;
  update(
    id: string,
    input: Input & { revision?: string },
  ): ReturnType<DesktopScheduledTasks["update"]>;
  run(
    id: string,
    revision?: string,
  ): Promise<{ executionId: string; taskId: string; status: "queued"; run: Run }>;
}
const state = (status: string): ScheduledTaskState =>
  status === "success" ? "succeeded" : "failed";
function record(row: Job): ScheduledTaskRecord {
  return {
    id: row.id,
    ownerAppId: row.ownerAppId,
    managementMode: row.ownerAppId === "system" ? "user" : "app",
    name: row.name,
    enabled: row.enabled,
    scheduleKind: "cron",
    cronExpression: row.cronExpression,
    timeZoneId: "UTC",
    targetService: row.targetEndpoint,
    executorKey: row.targetEndpoint,
    parametersJson: row.payloadJson ?? "",
    lastStatus: row.lastStatus ? state(row.lastStatus) : null,
    nextRunAt: row.nextRunMs == null ? null : new Date(row.nextRunMs).toISOString(),
    updatedAt: new Date(row.updatedAtMs).toISOString(),
    revision: String(row.updatedAtMs),
  };
}
function page<T>(items: T[], query: ScheduledTaskQuery) {
  return { ...pageOf(items, query), page: query.page, pageSize: query.pageSize };
}
function matches(query: ScheduledTaskQuery, ...values: string[]) {
  const term = query.query?.toLowerCase();
  return !term || values.some((value) => value.toLowerCase().includes(term));
}
export function createScheduledTaskManagementBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
}): TaskBridge {
  const { send, write, ensure } = kernelClient(options, () => options.can("task.schedule/read"));
  const rows = async () => (await send<{ items: Job[] }>(path)).items;
  const find = async (id: string) => required((await rows()).find((row) => row.id === id));
  const save = (input: Input, id?: string) =>
    write(async () => {
      if (input.scheduleKind && input.scheduleKind !== "cron") return unsupported();
      const old = id ? await find(id) : undefined;
      const endpoint =
        input.targetEndpoint ??
        (input.executorKey?.includes("://")
          ? input.executorKey
          : (input.targetService ?? input.executorKey));
      const payload = input.payloadJson === undefined ? input.parametersJson : input.payloadJson;
      const body: JobInput = {
        name: input.name ?? old?.name ?? "",
        cronExpression: input.cronExpression ?? old?.cronExpression ?? "",
        targetEndpoint: endpoint ?? old?.targetEndpoint ?? "",
        payloadJson: payload === undefined ? (old?.payloadJson ?? null) : payload || null,
        enabled: input.enabled ?? old?.enabled ?? true,
      };
      const row = await send<Job>(id ? target(id) : path, id ? "PUT" : "POST", body);
      return { id: row.id, revision: String(row.updatedAtMs) };
    });
  const access = async () => {
    ensure();
    return {
      editableFields: [
        "name",
        "cronExpression",
        "targetService",
        "executorKey",
        "parametersJson",
        "enabled",
      ],
      managementMode: "user" as const,
    };
  };
  return {
    async list(query) {
      return page(
        (await rows())
          .map(record)
          .filter(
            (row) =>
              matches(query, row.name ?? "", row.targetService ?? "") &&
              (!query.status || query.status === row.lastStatus) &&
              (!query.source || query.source === "all" || query.source === row.managementMode),
          ),
        query,
      );
    },
    get: async (id) => record(await find(id)),
    async executors(query) {
      ensure();
      return page(
        ["system://sessions.cleanup", "system://inbox.heartbeat"]
          .filter((key) => matches(query, key))
          .map((key) => ({
            serviceId: "system",
            key,
            name: key,
            description: null,
            allowManualSchedule: true,
          })),
        query,
      );
    },
    async history(id, query) {
      const { items } = await send<{ items: Run[] }>(target(id) + "/runs");
      return page(
        items
          .filter(
            (run) =>
              (!query.status || query.status === state(run.status)) &&
              matches(query, run.outputSummary),
          )
          .map(
            (run) =>
              ({
                id: run.id,
                taskId: run.jobId,
                source: run.triggerKind,
                status: state(run.status),
                attempts: 1,
                startedAt: new Date(run.startedAtMs).toISOString(),
                completedAt: new Date(run.startedAtMs + run.durationMs).toISOString(),
                errorMessage: run.status === "failed" ? run.outputSummary : null,
                outputSummary: run.outputSummary,
              }) satisfies ScheduledTaskExecution & { outputSummary: string },
          ),
        query,
      );
    },
    createAccess: access,
    editAccess: access,
    create: (input) => save(input),
    update: (id, input) => save(input, id),
    remove: (id) =>
      write(async () => {
        await send<void>(target(id), "DELETE");
        return { id, deleted: true };
      }),
    run: async (id) => {
      const run = await send<Run>(target(id) + "/run", "POST");
      if (run.status === "failed")
        throw Object.assign(new Error(run.outputSummary || "task_failed"), {
          code: "task_failed",
          run,
        });
      // The desktop acknowledgement only permits "queued". Include the synchronous result.
      return { executionId: run.id, taskId: run.jobId, status: "queued", run };
    },
    async listConfiguredExecutors() {
      ensure();
      return [];
    },
    async secretOptions() {
      ensure();
      return [];
    },
    getConfiguredExecutor: unsupported,
    createConfiguredExecutor: unsupported,
    updateConfiguredExecutor: unsupported,
    deleteConfiguredExecutor: unsupported,
  };
}
