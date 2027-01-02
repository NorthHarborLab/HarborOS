import type {
  DesktopHostDiskOperationState,
  DesktopHostDiskPreviewResult,
  DesktopHostDiskOperationRecord,
} from "@mistyberry/desktop-sdk";
import { number, t, type Label } from "./text";
import { mountPattern } from "./definitions/constants";
import type { Device, Volume } from "./definitions/types";
export function bytes(value?: number | null) {
  if (value == null || !Number.isFinite(value) || value < 0) return "—";
  const i = value < 1 ? 0 : Math.min(5, Math.floor(Math.log2(value) / 10));
  return number(value / 1024 ** i) + " " + ["B", "KiB", "MiB", "GiB", "TiB", "PiB"][i];
}
export const validMount = (path: string) => new RegExp("^" + mountPattern + "$").test(path);
export function flatten(nodes: Device[]): Device[] {
  return nodes.flatMap((node) => [node, ...flatten(node.children)]);
}
export function sharedParent(nodes: Pick<Device, "devicePath" | "parentDevicePath">[]) {
  return new Set(nodes.map((n) => n.parentDevicePath || n.devicePath)).size !== nodes.length;
}
export function liveSlots(v: Pick<Volume, "keySlots">) {
  return v.keySlots
    .filter((s) => s.boundToDataSegment && !/disabled|inactive|invalid|unbound/i.test(s.state))
    .map((s) => s.slotIndex);
}
export function canRemove(
  v: Pick<Volume, "keySlots" | "usableKeySlotCount">,
  target?: number | null,
  survivor?: number | null,
) {
  const slots = liveSlots(v);
  return (
    v.usableKeySlotCount > 1 &&
    slots.length > 1 &&
    target != null &&
    survivor != null &&
    target !== survivor &&
    slots.includes(target) &&
    slots.includes(survivor)
  );
}
export const reconciling = "操作正在后台核对中，请勿重复提交";
export const labels: Record<DesktopHostDiskOperationState, Label> = {
  Requested: "等待执行",
  Executing: "执行中",
  PartiallyApplied: "已部分应用，请核对恢复指引",
  OutcomeUnknown: reconciling,
  RequiresRecovery: "需要人工恢复",
  Rejected: "已拒绝",
  FailedBeforeWrite: "写入前失败",
  Succeeded: "已完成",
};
export function pending(s: DesktopHostDiskOperationState) {
  return [
    "Requested",
    "Executing",
    "PartiallyApplied",
    "OutcomeUnknown",
    "RequiresRecovery",
  ].includes(s);
}
export function reconcile(key: string, records: DesktopHostDiskOperationRecord[]) {
  return records.find((r) => r.idempotencyKey === key);
}
export function confirmed(
  p: Pick<
    DesktopHostDiskPreviewResult,
    "canExecute" | "blockingReasons" | "confirmationCode" | "expiresAtUtc"
  >,
  input: string,
  now: number,
) {
  return (
    p.canExecute &&
    !p.blockingReasons.length &&
    Date.parse(p.expiresAtUtc) > now &&
    !!p.confirmationCode &&
    input === p.confirmationCode
  );
}
export function message(error: unknown) {
  if (error && typeof error === "object" && "status" in error && error.status === 409)
    return t("状态冲突，请刷新后核对最新数据。") + (error instanceof Error ? error.message : "");
  return error instanceof Error ? error.message : t("请求失败，请检查工作台连接");
}
export function uncertain(error: unknown) {
  return (
    !(
      error &&
      typeof error === "object" &&
      "status" in error &&
      typeof error.status === "number" &&
      error.status >= 400 &&
      error.status < 500 &&
      error.status !== 408
    ) || /超时|timeout|timed out|断开/i.test(message(error))
  );
}
