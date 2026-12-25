import type { ScheduledTaskConfiguration, ScheduledTaskRecord } from "@harbor/desktop-sdk";
export type TaskRow = ScheduledTaskRecord;
export type TaskDraft = Partial<ScheduledTaskConfiguration> & { revision?: string };
