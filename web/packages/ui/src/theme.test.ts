import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { afterEach, describe, expect, it, vi } from "vitest";
import {
  accentForeground,
  applyTheme,
  bindModuleTheme,
  defaultTheme,
  resolveAccentColor,
} from "./theme";
import { DEFAULT_DESKTOP_TIME_ZONE, getDesktopTimeZone, setDesktopTimeZone } from "./dateTime";

describe("desktop theme tokens and accent adaptation", () => {
  afterEach(() => vi.unstubAllGlobals());

  it("uses Windows 11 blue as the default light accent", () => {
    expect(defaultTheme).toEqual({ mode: "light", accentColor: "#0067C0" });
  });

  it("adapts all six preset accents for dark mode", () => {
    expect(resolveAccentColor("#0067C0", "dark")).toBe("#60CDFF");
    expect(resolveAccentColor("#7c3aed", "dark")).toBe("#B492FF");
    expect(resolveAccentColor("#0f766e", "dark")).toBe("#4CD4C8");
    expect(resolveAccentColor("#be185d", "dark")).toBe("#FF85B3");
    expect(resolveAccentColor("#c2410c", "dark")).toBe("#FFA36C");
    expect(resolveAccentColor("#475569", "dark")).toBe("#A3B1C2");
  });

  it("preserves custom accents and falls back when invalid", () => {
    expect(resolveAccentColor("#123456", "dark")).toBe("#123456");
    expect(resolveAccentColor("invalid", "light")).toBe("#0067C0");
    expect(resolveAccentColor("invalid", "dark")).toBe("#60CDFF");
  });

  it("uses white text for light-mode blues and presets, and black text for dark presets", () => {
    for (const light of [
      "#0067C0",
      "#2674df",
      "#1677ff",
      "#0078d4",
      "#7c3aed",
      "#0f766e",
      "#be185d",
      "#c2410c",
      "#475569",
    ]) {
      expect(accentForeground(light), light).toBe("#ffffff");
    }
    for (const dark of ["#60CDFF", "#B492FF", "#4CD4C8", "#FF85B3", "#FFA36C", "#A3B1C2"]) {
      expect(accentForeground(dark), dark).toBe("#000000");
    }
  });

  it("applies paired foreground and shade variables for light and dark themes", () => {
    const props = new Map<string, string>();
    const root = {
      dataset: {} as Record<string, string>,
      style: { setProperty: (key: string, value: string) => props.set(key, value) },
    };
    vi.stubGlobal("document", { documentElement: root });

    applyTheme({ mode: "light", accentColor: "#0067C0" });
    expect(root.dataset.theme).toBe("light");
    expect(props.get("--accent")).toBe("#0067C0");
    expect(props.get("--on-accent")).toBe("#ffffff");
    expect(props.get("--accent-shade")).toBe("#000000");

    applyTheme({ mode: "dark", accentColor: "#0067C0" });
    expect(root.dataset.theme).toBe("dark");
    expect(props.get("--accent")).toBe("#60CDFF");
    expect(props.get("--on-accent")).toBe("#000000");
    expect(props.get("--accent-shade")).toBe("#ffffff");
  });

  it("defines visible control hover/active tokens and prevents stretched checkboxes", () => {
    const css = readFileSync(resolve(import.meta.dirname, "theme.css"), "utf8");
    expect(css).toContain("--control-hover: #ececec;");
    expect(css).toContain("--control-active: #e0e0e0;");
    expect(css).toContain("--control-hover: rgb(255 255 255 / 10%);");
    expect(css).toContain("--control-active: rgb(255 255 255 / 6%);");
    expect(css).toMatch(
      /input\[type="checkbox"\],\s*input\[type="radio"\]\s*\{[^}]*width:\s*auto;/,
    );
  });

  it("initializes, updates, and resets display timezone via bindModuleTheme", () => {
    const props = new Map<string, string>();
    const root = {
      dataset: {} as Record<string, string>,
      style: { setProperty: (key: string, value: string) => props.set(key, value) },
    };
    vi.stubGlobal("document", { documentElement: root });
    setDesktopTimeZone(DEFAULT_DESKTOP_TIME_ZONE);

    let onTimeZone: ((zone: string) => void) | undefined;
    let onSessionEnded: (() => void) | undefined;
    const stopTheme = vi.fn();
    const stopTimeZone = vi.fn();
    const stopEnded = vi.fn();
    const fakeClient = {
      theme: { subscribe: () => stopTheme },
      timeZone: {
        subscribe: (listener: (zone: string) => void) => {
          onTimeZone = listener;
          return stopTimeZone;
        },
      },
      on: (event: string, listener: () => void) => {
        if (event === "session-ended") onSessionEnded = listener;
        return stopEnded;
      },
    } as unknown as Parameters<typeof bindModuleTheme>[0];

    const binding = bindModuleTheme(fakeClient);
    binding.initialize({
      accountId: "acc-1",
      environmentId: "dev",
      appId: "app-1",
      instanceId: "i1",
      sessionId: "s1",
      generation: 1,
      timeZone: "UTC",
    });
    expect(getDesktopTimeZone()).toBe("UTC");

    onTimeZone?.("America/New_York");
    expect(getDesktopTimeZone()).toBe("America/New_York");

    // Older handshake must not overwrite a newer live event.
    binding.initialize({
      accountId: "acc-1",
      environmentId: "dev",
      appId: "app-1",
      instanceId: "i1",
      sessionId: "s1",
      generation: 1,
      timeZone: "Asia/Tokyo",
    });
    expect(getDesktopTimeZone()).toBe("America/New_York");

    onSessionEnded?.();
    expect(getDesktopTimeZone()).toBe(DEFAULT_DESKTOP_TIME_ZONE);
    expect(stopTheme).toHaveBeenCalledTimes(1);
    expect(stopTimeZone).toHaveBeenCalledTimes(1);
    expect(stopEnded).toHaveBeenCalledTimes(1);
  });
});
