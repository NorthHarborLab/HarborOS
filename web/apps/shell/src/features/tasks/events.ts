import type { ServerTaskResource } from "./models";

export const SERVER_TASK_CHANGED_EVENT = "desktop:server-task-changed";

export function notifyServerTaskChanged(resource: ServerTaskResource, taskId?: string): void {
  if (typeof window === "undefined") return;
  window.dispatchEvent(
    new CustomEvent(SERVER_TASK_CHANGED_EVENT, { detail: { resource, taskId } }),
  );
}
