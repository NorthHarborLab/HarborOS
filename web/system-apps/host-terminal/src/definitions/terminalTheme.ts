import type { ITheme } from "@xterm/xterm";
import type { ResolvedThemeMode } from "./types";

export const TERMINAL_FONT_FAMILY =
  '"Cascadia Code", "JetBrains Mono", Consolas, "SFMono-Regular", ui-monospace, monospace';

/**
 * Windows 11 Fluent Light terminal ANSI 16-color palette for xterm Canvas/DOM renderer.
 */
export const FLUENT_LIGHT_TERMINAL_THEME: Readonly<ITheme> = {
  background: "#f9f9f9",
  foreground: "#1b1b1b",
  cursor: "#0067c0",
  cursorAccent: "#ffffff",
  selectionBackground: "rgba(0, 103, 192, 0.22)",
  selectionInactiveBackground: "rgba(0, 103, 192, 0.12)",
  black: "#1b1b1b",
  red: "#c42b1c",
  green: "#0f7b0f",
  yellow: "#9d5d00",
  blue: "#0067c0",
  magenta: "#881798",
  cyan: "#038387",
  white: "#606060",
  brightBlack: "#767676",
  brightRed: "#d13438",
  brightGreen: "#13a10e",
  brightYellow: "#c19c00",
  brightBlue: "#0078d4",
  brightMagenta: "#b4009e",
  brightCyan: "#0099bc",
  brightWhite: "#323232",
};

/**
 * Windows 11 Neutral Charcoal Dark terminal ANSI 16-color palette for xterm Canvas/DOM renderer.
 */
export const CHARCOAL_DARK_TERMINAL_THEME: Readonly<ITheme> = {
  background: "#1c1c1c",
  foreground: "#e6e6e6",
  cursor: "#60cdff",
  cursorAccent: "#1c1c1c",
  selectionBackground: "rgba(96, 205, 255, 0.26)",
  selectionInactiveBackground: "rgba(96, 205, 255, 0.14)",
  black: "#202020",
  red: "#ff99a4",
  green: "#6ccb5f",
  yellow: "#fce100",
  blue: "#60cdff",
  magenta: "#d8a0df",
  cyan: "#4cd4c8",
  white: "#c5c5c5",
  brightBlack: "#8d8d8d",
  brightRed: "#ffb3bc",
  brightGreen: "#8be07e",
  brightYellow: "#fff066",
  brightBlue: "#82d8ff",
  brightMagenta: "#e8bcf0",
  brightCyan: "#7be5db",
  brightWhite: "#ffffff",
};

export function resolveDocumentThemeMode(root?: HTMLElement | null): ResolvedThemeMode {
  const element = root ?? (typeof document !== "undefined" ? document.documentElement : null);
  return element?.dataset.theme === "dark" ? "dark" : "light";
}

export function getTerminalTheme(mode: ResolvedThemeMode): ITheme {
  return mode === "dark" ? { ...CHARCOAL_DARK_TERMINAL_THEME } : { ...FLUENT_LIGHT_TERMINAL_THEME };
}
