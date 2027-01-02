import type {
  DesktopRemoteHostItem,
  DesktopRemoteHostProbeResult,
  DesktopTerminalClientFrame,
  DesktopTerminalServerFrame,
} from "@mistyberry/desktop-sdk";
import {
  DEFAULT_TERMINAL_COLS,
  DEFAULT_TERMINAL_FONT_SIZE,
  DEFAULT_TERMINAL_ROWS,
  MAX_TERMINAL_FONT_SIZE,
  MIN_TERMINAL_FONT_SIZE,
} from "./constants";
import type { TerminalConnectionStatus, TofuVerificationPrompt } from "./types";

export interface TerminalSessionMachineState {
  status: TerminalConnectionStatus;
  cols: number;
  rows: number;
  activeShell: string;
  title: string;
  exitCode: number | null;
  exitSignal: string | null;
  errorCode: string | null;
  errorMessage: string | null;
  untrustedFingerprint: string | null;
  untrustedKeyAlgorithm: string | null;
  keyMismatch: boolean;
  latencyMs: number | null;
}

export function createInitialTerminalSessionState(options?: {
  title?: string;
  cols?: number;
  rows?: number;
  shell?: string;
}): TerminalSessionMachineState {
  return {
    status: "connecting",
    cols: options?.cols ?? DEFAULT_TERMINAL_COLS,
    rows: options?.rows ?? DEFAULT_TERMINAL_ROWS,
    activeShell: options?.shell ?? "",
    title: options?.title ?? "",
    exitCode: null,
    exitSignal: null,
    errorCode: null,
    errorMessage: null,
    untrustedFingerprint: null,
    untrustedKeyAlgorithm: null,
    keyMismatch: false,
    latencyMs: null,
  };
}

export function encodeClientFrame(frame: DesktopTerminalClientFrame): string {
  if (frame.type === "input") {
    return JSON.stringify({ type: "input", data: frame.data });
  }
  if (frame.type === "resize") {
    const cols = Math.max(10, Math.min(1000, Math.trunc(frame.cols)));
    const rows = Math.max(2, Math.min(500, Math.trunc(frame.rows)));
    return JSON.stringify({ type: "resize", cols, rows });
  }
  return JSON.stringify(
    frame.timestamp === undefined
      ? { type: "ping" }
      : { type: "ping", timestamp: Math.trunc(frame.timestamp) },
  );
}

export function decodeServerFrame(raw: string): DesktopTerminalServerFrame | null {
  if (!raw || typeof raw !== "string") return null;
  let parsed: unknown;
  try {
    parsed = JSON.parse(raw);
  } catch {
    return null;
  }
  if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
    return null;
  }
  const record = parsed as Record<string, unknown>;
  const type = record.type;
  if (typeof type !== "string") return null;

  switch (type) {
    case "ready":
      return {
        type: "ready",
        ...(typeof record.cols === "number" && Number.isFinite(record.cols)
          ? { cols: Math.trunc(record.cols) }
          : {}),
        ...(typeof record.rows === "number" && Number.isFinite(record.rows)
          ? { rows: Math.trunc(record.rows) }
          : {}),
        ...(typeof record.shell === "string" ? { shell: record.shell } : {}),
        ...(typeof record.title === "string" ? { title: record.title } : {}),
      };
    case "output":
      if (typeof record.data !== "string") return null;
      return { type: "output", data: record.data };
    case "exit":
      return {
        type: "exit",
        exitCode:
          typeof record.exitCode === "number" && Number.isFinite(record.exitCode)
            ? Math.trunc(record.exitCode)
            : null,
        ...(typeof record.signal === "string" || record.signal === null
          ? { signal: record.signal }
          : {}),
      };
    case "error":
      if (typeof record.message !== "string" && typeof record.data !== "string") return null;
      return {
        type: "error",
        ...(typeof record.code === "string" ? { code: record.code } : {}),
        message: typeof record.message === "string" ? record.message : String(record.data),
      };
    case "pong":
      return {
        type: "pong",
        ...(typeof record.timestamp === "number" && Number.isFinite(record.timestamp)
          ? { timestamp: record.timestamp }
          : {}),
      };
    default:
      return null;
  }
}

export function isUntrustedHostKeyError(
  code?: string | null,
  message?: string | null,
): { untrusted: boolean; mismatch: boolean } {
  const normCode = (code ?? "").trim().toLowerCase();
  const normMsg = (message ?? "").trim().toLowerCase();

  if (
    normCode === "ssh_host_key_mismatch" ||
    normCode === "host_key_mismatch" ||
    normCode === "hostkeymismatch" ||
    normMsg.includes("公钥指纹不匹配") ||
    normMsg.includes("公钥指纹校验失败")
  ) {
    return { untrusted: true, mismatch: true };
  }

  if (
    normCode === "ssh_host_key_untrusted" ||
    normCode === "untrustedhostkey" ||
    normCode === "untrusted_host_key" ||
    normCode === "untrusted_key" ||
    normMsg.includes("尚未确认信任") ||
    normMsg.includes("核验并信任主机公钥指纹")
  ) {
    return { untrusted: true, mismatch: false };
  }

  return { untrusted: false, mismatch: false };
}

export function extractSshFingerprintFromText(text?: string | null): {
  fingerprint: string | null;
  algorithm: string | null;
} {
  if (!text) return { fingerprint: null, algorithm: null };

  const allFingerprints = Array.from(text.matchAll(/SHA256:[A-Za-z0-9+/=]{16,96}/g)).map(
    (match) => match[0],
  );
  // In mismatch messages ("期望: SHA256:old, 实际: SHA256:new"), the last SHA256 token is the actual server key.
  const fingerprint =
    allFingerprints.length > 0 ? (allFingerprints[allFingerprints.length - 1] ?? null) : null;

  const algMatch = /\((ssh-[a-z0-9-]+|ecdsa-sha2-[a-z0-9-]+)\)/i.exec(text);
  const algorithm = algMatch?.[1] ?? null;

  return { fingerprint, algorithm };
}

export function classifyProbeTofuPrompt(
  host: DesktopRemoteHostItem,
  probe: DesktopRemoteHostProbeResult,
): TofuVerificationPrompt | null {
  const errorCheck = isUntrustedHostKeyError(probe.errorCode, probe.message);
  const hasUntrustedServerKey = Boolean(
    (!probe.trustedHostKey || errorCheck.untrusted) && probe.serverFingerprint,
  );
  if (!hasUntrustedServerKey || !probe.serverFingerprint) {
    return null;
  }

  const mismatch =
    errorCheck.mismatch ||
    Boolean(probe.pinnedFingerprint && probe.pinnedFingerprint !== probe.serverFingerprint);

  return {
    source: "probe",
    host,
    serverFingerprint: probe.serverFingerprint,
    pinnedFingerprint: probe.pinnedFingerprint ?? host.pinnedFingerprint,
    hostKeyAlgorithm: probe.hostKeyAlgorithm,
    mismatch,
    message: probe.message,
  };
}

export function reduceTerminalServerFrame(
  state: TerminalSessionMachineState,
  frame: DesktopTerminalServerFrame,
  nowMs = Date.now(),
): TerminalSessionMachineState {
  switch (frame.type) {
    case "ready":
      return {
        ...state,
        status: "connected",
        cols: frame.cols && frame.cols > 0 ? frame.cols : state.cols,
        rows: frame.rows && frame.rows > 0 ? frame.rows : state.rows,
        activeShell: frame.shell || state.activeShell,
        title: frame.title || state.title,
        exitCode: null,
        exitSignal: null,
        errorCode: null,
        errorMessage: null,
        untrustedFingerprint: null,
        untrustedKeyAlgorithm: null,
        keyMismatch: false,
      };
    case "output":
      return state.status === "connecting" ? { ...state, status: "connected" } : state;
    case "exit":
      return {
        ...state,
        status: "exited",
        exitCode: frame.exitCode,
        exitSignal: frame.signal ?? null,
      };
    case "error": {
      const hostKeyState = isUntrustedHostKeyError(frame.code, frame.message);
      if (hostKeyState.untrusted) {
        const extracted = extractSshFingerprintFromText(frame.message);
        return {
          ...state,
          status: "untrusted-key",
          errorCode: frame.code ?? "ssh_host_key_untrusted",
          errorMessage: frame.message,
          untrustedFingerprint: extracted.fingerprint,
          untrustedKeyAlgorithm: extracted.algorithm,
          keyMismatch: hostKeyState.mismatch,
        };
      }
      return {
        ...state,
        status: "error",
        errorCode: frame.code ?? "terminal_error",
        errorMessage: frame.message,
      };
    }
    case "pong": {
      if (typeof frame.timestamp === "number" && Number.isFinite(frame.timestamp)) {
        const rtt = Math.max(0, Math.round(nowMs - frame.timestamp));
        return { ...state, latencyMs: rtt };
      }
      return state;
    }
  }
}

export function canSendTerminalInput(status: TerminalConnectionStatus): boolean {
  return status === "connected";
}

export function shouldSendResizeFrame(
  previous: { cols: number; rows: number },
  next: { cols: number; rows: number },
): boolean {
  if (!Number.isInteger(next.cols) || !Number.isInteger(next.rows)) return false;
  if (next.cols < 10 || next.cols > 1000 || next.rows < 2 || next.rows > 500) return false;
  return previous.cols !== next.cols || previous.rows !== next.rows;
}

export function clampTerminalFontSize(size: number): number {
  if (!Number.isFinite(size)) return DEFAULT_TERMINAL_FONT_SIZE;
  return Math.min(MAX_TERMINAL_FONT_SIZE, Math.max(MIN_TERMINAL_FONT_SIZE, Math.round(size)));
}
