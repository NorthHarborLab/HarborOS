import { encodeAppIntent, type DesktopAppIntent } from "./intents";
import type { DesktopOpenParams } from "./index";

export const DESKTOP_SNAP_SIDES = [
  "left",
  "right",
  "top-left",
  "top-right",
  "bottom-left",
  "bottom-right",
] as const;

export type DesktopSnapSide = (typeof DESKTOP_SNAP_SIDES)[number];

export const DESKTOP_CHOREOGRAPHY_SLOTS = [...DESKTOP_SNAP_SIDES, "center"] as const;

export type DesktopChoreographySlot = (typeof DESKTOP_CHOREOGRAPHY_SLOTS)[number];

export interface DesktopBounds {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface DesktopWindowTopologyItem {
  windowId: string;
  appId: string;
  title: string;
  bounds: DesktopBounds;
  minimized: boolean;
  maximized: boolean;
  snapped?: DesktopSnapSide;
  alwaysOnTop: boolean;
  zIndex: number;
  focused: boolean;
  status: "loading" | "ready" | "failed";
  dirty: boolean;
}

export interface DesktopChoreographyStep {
  appId: string;
  slot: DesktopChoreographySlot;
  intent?: DesktopAppIntent;
  params?: DesktopOpenParams;
  focus?: boolean;
  title?: string;
}

export interface DesktopChoreographyPlan {
  id?: string;
  steps: readonly DesktopChoreographyStep[];
  rollbackOnFailure?: boolean;
  fallbackToStack?: boolean;
  minimizeOthers?: boolean;
}

export interface DesktopChoreographyStepOutcome {
  appId: string;
  slot: DesktopChoreographySlot;
  status: "placed" | "stacked" | "rejected" | "failed";
  windowId?: string;
  appliedSlot?: DesktopChoreographySlot | "stack";
  reason?: string;
  intentDelivered?: boolean;
}

export interface DesktopChoreographyResult {
  ok: boolean;
  rolledBack: boolean;
  usedStackFallback: boolean;
  outcomes: DesktopChoreographyStepOutcome[];
  rejectedAppIds: string[];
  topology: DesktopWindowTopologyItem[];
  error?: string;
}

export const DESKTOP_COMPANION_STATUSES = [
  "idle",
  "listening",
  "thinking",
  "working",
  "attention",
  "quiet",
] as const;

export type DesktopCompanionStatus = (typeof DESKTOP_COMPANION_STATUSES)[number];

export interface DesktopCompanionState {
  status: DesktopCompanionStatus;
  summary?: string;
  badgeText?: string;
  appId?: string;
  updatedAt: string;
}

export const DESKTOP_PRESENCE_ACTIVITIES = ["active", "idle", "locked"] as const;

export type DesktopPresenceActivity = (typeof DESKTOP_PRESENCE_ACTIVITIES)[number];

/** Privacy-safe presence snapshot; never includes keyboard values or window content. */
export interface DesktopPresenceSnapshot {
  state: DesktopPresenceActivity;
  idleSeconds: number;
  windowFocused: boolean;
  sampledAt: string;
}

export type DesktopChoreographyMethod =
  | "window.snap"
  | "desktop.getTopology"
  | "desktop.choreograph"
  | "companion.setState";

const SNAP_SIDE_SET = new Set<string>(DESKTOP_SNAP_SIDES);
const CHOREOGRAPHY_SLOT_SET = new Set<string>(DESKTOP_CHOREOGRAPHY_SLOTS);
const COMPANION_STATUS_SET = new Set<string>(DESKTOP_COMPANION_STATUSES);
const PRESENCE_ACTIVITY_SET = new Set<string>(DESKTOP_PRESENCE_ACTIVITIES);

function isPlainRecord(value: unknown): value is Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) return false;
  const proto: unknown = Object.getPrototypeOf(value);
  return proto === null || proto === Object.prototype;
}

export function isDesktopSnapSide(value: unknown): value is DesktopSnapSide {
  return typeof value === "string" && SNAP_SIDE_SET.has(value);
}

export function isDesktopChoreographySlot(value: unknown): value is DesktopChoreographySlot {
  return typeof value === "string" && CHOREOGRAPHY_SLOT_SET.has(value);
}

export function isDesktopCompanionStatus(value: unknown): value is DesktopCompanionStatus {
  return typeof value === "string" && COMPANION_STATUS_SET.has(value);
}

function isAppId(value: unknown): value is string {
  return typeof value === "string" && /^[a-z][a-z0-9-]{0,63}$/.test(value);
}

export function isDesktopCompanionState(value: unknown): value is DesktopCompanionState {
  if (!isPlainRecord(value)) return false;
  const allowedKeys = new Set(["status", "summary", "badgeText", "appId", "updatedAt"]);
  if (Object.keys(value).some((key) => !allowedKeys.has(key))) return false;
  if (!isDesktopCompanionStatus(value.status)) return false;
  if (typeof value.updatedAt !== "string" || !value.updatedAt.trim() || value.updatedAt.length > 64)
    return false;
  if (!Number.isFinite(Date.parse(value.updatedAt))) return false;
  if (
    value.summary !== undefined &&
    (typeof value.summary !== "string" || value.summary.length > 160)
  )
    return false;
  if (
    value.badgeText !== undefined &&
    (typeof value.badgeText !== "string" || value.badgeText.length > 24)
  )
    return false;
  if (value.appId !== undefined && !isAppId(value.appId)) return false;
  return true;
}

export function isDesktopPresenceSnapshot(value: unknown): value is DesktopPresenceSnapshot {
  if (!isPlainRecord(value)) return false;
  const allowedKeys = new Set(["state", "idleSeconds", "windowFocused", "sampledAt"]);
  if (Object.keys(value).some((key) => !allowedKeys.has(key))) return false;
  if (typeof value.state !== "string" || !PRESENCE_ACTIVITY_SET.has(value.state)) return false;
  if (
    typeof value.idleSeconds !== "number" ||
    !Number.isFinite(value.idleSeconds) ||
    value.idleSeconds < 0
  )
    return false;
  if (typeof value.windowFocused !== "boolean") return false;
  if (typeof value.sampledAt !== "string" || !Number.isFinite(Date.parse(value.sampledAt)))
    return false;
  return true;
}

export function isDesktopChoreographyPlan(value: unknown): value is DesktopChoreographyPlan {
  if (!isPlainRecord(value)) return false;
  const allowedPlanKeys = new Set([
    "id",
    "steps",
    "rollbackOnFailure",
    "fallbackToStack",
    "minimizeOthers",
  ]);
  if (Object.keys(value).some((key) => !allowedPlanKeys.has(key))) return false;
  if (value.id !== undefined && (typeof value.id !== "string" || value.id.length > 64))
    return false;
  if (value.rollbackOnFailure !== undefined && typeof value.rollbackOnFailure !== "boolean")
    return false;
  if (value.fallbackToStack !== undefined && typeof value.fallbackToStack !== "boolean")
    return false;
  if (value.minimizeOthers !== undefined && typeof value.minimizeOthers !== "boolean") return false;
  if (!Array.isArray(value.steps) || value.steps.length === 0 || value.steps.length > 12)
    return false;

  const allowedStepKeys = new Set(["appId", "slot", "intent", "params", "focus", "title"]);
  const appIds = new Set<string>();
  for (const step of value.steps) {
    if (!isPlainRecord(step)) return false;
    if (Object.keys(step).some((key) => !allowedStepKeys.has(key))) return false;
    if (!isAppId(step.appId) || appIds.has(step.appId)) return false;
    appIds.add(step.appId);
    if (!isDesktopChoreographySlot(step.slot)) return false;
    if (step.focus !== undefined && typeof step.focus !== "boolean") return false;
    if (step.title !== undefined && (typeof step.title !== "string" || step.title.length > 120))
      return false;
    let encoded: DesktopOpenParams | undefined;
    if (step.intent !== undefined) {
      if (!isPlainRecord(step.intent)) return false;
      try {
        encoded = encodeAppIntent(step.intent as unknown as DesktopAppIntent);
      } catch {
        return false;
      }
      for (const key of Object.keys(step.intent)) {
        if (!Object.hasOwn(encoded, key)) return false;
      }
    }
    if (step.params !== undefined) {
      if (!isPlainRecord(step.params)) return false;
      const entries = Object.entries(step.params);
      if (entries.length > 16 || Object.keys({ ...step.params, ...encoded }).length > 16)
        return false;
      if (
        entries.some(
          ([key, item]) =>
            key === "__proto__" ||
            key === "intent" ||
            key.length > 64 ||
            (item !== null &&
              typeof item !== "string" &&
              typeof item !== "boolean" &&
              typeof item !== "number") ||
            (typeof item === "string" && item.length > 2048) ||
            (typeof item === "number" && !Number.isFinite(item)),
        )
      )
        return false;
    }
  }
  return true;
}
