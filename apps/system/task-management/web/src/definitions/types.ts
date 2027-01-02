import type { ScheduledTaskConfiguration, ScheduledTaskRecord } from "@mistyberry/desktop-sdk";
export type TaskRow = ScheduledTaskRecord;
export type TaskDraft = Partial<ScheduledTaskConfiguration> & { revision?: string };
