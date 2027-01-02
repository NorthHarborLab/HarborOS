import { t } from "./i18n";
import type { DesktopTerminalClientFrame, DesktopTerminalServerFrame } from "@mistyberry/desktop-sdk";
import type { ITheme } from "@xterm/xterm";

export const TERMINAL_DARK_THEME: Readonly<ITheme> = {
  background: "#1C1C1C",
  foreground: "#E6E6E6",
  cursor: "#60CDFF",
  cursorAccent: "#1C1C1C",
  selectionBackground: "rgba(96, 205, 255, 0.24)",
  black: "#202020",
  red: "#FF99A4",
  green: "#6CCB5F",
  yellow: "#FCE100",
  blue: "#60CDFF",
  magenta: "#B492FF",
  cyan: "#4CD4C8",
  white: "#E6E6E6",
  brightBlack: "#8D8D8D",
  brightRed: "#FFB3BC",
  brightGreen: "#8FE084",
  brightYellow: "#FFF066",
  brightBlue: "#8ADAFF",
  brightMagenta: "#CEB5FF",
  brightCyan: "#7AE5DC",
  brightWhite: "#FFFFFF",
};

export const TERMINAL_LIGHT_THEME: Readonly<ITheme> = {
  background: "#F9F9F9",
  foreground: "#1B1B1B",
  cursor: "#0067C0",
  cursorAccent: "#FFFFFF",
  selectionBackground: "rgba(0, 103, 192, 0.18)",
  black: "#1B1B1B",
  red: "#C42B1C",
  green: "#0F7B0F",
  yellow: "#9D5D00",
  blue: "#0067C0",
  magenta: "#7C3AED",
  cyan: "#0F766E",
  white: "#606060",
  brightBlack: "#606060",
  brightRed: "#D13426",
  brightGreen: "#138D13",
  brightYellow: "#B56E00",
  brightBlue: "#0078D4",
  brightMagenta: "#8B5CF6",
  brightCyan: "#118A7E",
  brightWhite: "#323232",
};

export function getXtermTheme(mode: "light" | "dark"): ITheme {
  return mode === "dark" ? { ...TERMINAL_DARK_THEME } : { ...TERMINAL_LIGHT_THEME };
}

export function clampTerminalCols(cols: number): number {
  if (!Number.isFinite(cols)) return 120;
  return Math.min(1000, Math.max(10, Math.trunc(cols)));
}

export function clampTerminalRows(rows: number): number {
  if (!Number.isFinite(rows)) return 32;
  return Math.min(500, Math.max(4, Math.trunc(rows)));
}

export function encodeTerminalInputFrame(data: string): string {
  const frame: DesktopTerminalClientFrame = { type: "input", data };
  return JSON.stringify(frame);
}

export function encodeTerminalResizeFrame(cols: number, rows: number): string {
  const frame: DesktopTerminalClientFrame = {
    type: "resize",
    cols: clampTerminalCols(cols),
    rows: clampTerminalRows(rows),
  };
  return JSON.stringify(frame);
}

export function encodeTerminalPingFrame(timestamp = Date.now()): string {
  const frame: DesktopTerminalClientFrame = { type: "ping", timestamp };
  return JSON.stringify(frame);
}

export function parseTerminalServerFrame(raw: string): DesktopTerminalServerFrame | null {
  if (!raw || typeof raw !== "string") return null;
  let parsed: unknown;
  try {
    parsed = JSON.parse(raw);
  } catch {
    return null;
  }
  if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) return null;
  const record = parsed as Record<string, unknown>;
  const type = record.type;
  if (typeof type !== "string") return null;

  switch (type) {
    case "ready":
      return {
        type: "ready",
        ...(typeof record.cols === "number" ? { cols: record.cols } : {}),
        ...(typeof record.rows === "number" ? { rows: record.rows } : {}),
        ...(typeof record.shell === "string" ? { shell: record.shell } : {}),
        ...(typeof record.title === "string" ? { title: record.title } : {}),
      };
    case "output":
      if (typeof record.data !== "string") return null;
      return { type: "output", data: record.data };
    case "exit":
      return {
        type: "exit",
        exitCode: typeof record.exitCode === "number" ? record.exitCode : null,
        ...(typeof record.signal === "string" || record.signal === null
          ? { signal: record.signal }
          : {}),
      };
    case "error":
      return {
        type: "error",
        message:
          typeof record.message === "string" && record.message.trim()
            ? record.message
            : t("终端会话出现错误"),
        ...(typeof record.code === "string" ? { code: record.code } : {}),
      };
    case "pong":
      return {
        type: "pong",
        ...(typeof record.timestamp === "number" ? { timestamp: record.timestamp } : {}),
      };
    default:
      return null;
  }
}
