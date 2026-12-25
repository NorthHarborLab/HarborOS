import type { DesktopDevLiveAction, DesktopDevLiveResult } from "@harbor/desktop-sdk";

export function browserPoint(
  x: number,
  y: number,
  rect: Pick<DOMRect, "left" | "top" | "width" | "height">,
) {
  if (
    ![rect.width, rect.height, rect.left, rect.top, x, y].every(Number.isFinite) ||
    rect.width <= 0 ||
    rect.height <= 0
  )
    return;
  const left = x - rect.left,
    top = y - rect.top;
  if (left < 0 || top < 0 || left >= rect.width || top >= rect.height) return;
  return { x: Math.floor((left * 1280) / rect.width), y: Math.floor((top * 800) / rect.height) };
}

export function verifyLiveStep(
  previous: DesktopDevLiveResult,
  current: DesktopDevLiveResult,
  action: DesktopDevLiveAction,
) {
  const before = previous.frame,
    after = current.frame;
  if (
    !before ||
    current.controlId !== previous.controlId ||
    current.sequence !== previous.sequence + 1 ||
    (before.paused && !["resume", "frame", "stop"].includes(action.kind))
  )
    throw new Error("实时预览通道已变化");
  if (action.kind === "stop" || action.kind === "finish") {
    if (after || Boolean(current.report) !== (action.kind === "finish"))
      throw new Error("未收到结束确认");
    return;
  }
  if (
    !after ||
    after.total !== before.total ||
    after.completed !== before.completed + Number(action.kind === "next") ||
    after.paused !== (action.kind === "pause" || (before.paused && action.kind !== "resume")) ||
    (after.paused ? after.image !== null : !after.image)
  )
    throw new Error("预览步骤或隐私状态与本次请求不一致");
}

export function browserLogEntry(
  action: DesktopDevLiveAction,
  completed: number,
  elapsedMs: number,
  rejected: boolean,
) {
  return { kind: action.kind, completed, elapsedMs: Math.max(0, Math.round(elapsedMs)), rejected };
}
