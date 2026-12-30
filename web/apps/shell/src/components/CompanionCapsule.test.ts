import { readFileSync } from "node:fs";
import { parse } from "vue/compiler-sfc";
import { describe, expect, it } from "vitest";
import { DESKTOP_COMPANION_STATUSES, isDesktopCompanionState } from "@desktop/contracts";

const capsuleSource = readFileSync(new URL("./CompanionCapsule.vue", import.meta.url), "utf8");
const overlaySource = readFileSync(new URL("./MicaOverlayHost.vue", import.meta.url), "utf8");
const desktopViewSource = readFileSync(
  new URL("../views/DesktopView.vue", import.meta.url),
  "utf8",
);

describe("CompanionCapsule & MicaOverlayHost", () => {
  it("compiles both Vue SFCs cleanly with zero syntax errors", () => {
    const capsuleParsed = parse(capsuleSource);
    const overlayParsed = parse(overlaySource);
    expect(capsuleParsed.errors).toEqual([]);
    expect(overlayParsed.errors).toEqual([]);
    expect(capsuleParsed.descriptor.template?.content).toBeTruthy();
    expect(overlayParsed.descriptor.template?.content).toBeTruthy();
  });

  it("supports all 6 companion states and validates contract strictly", () => {
    expect(DESKTOP_COMPANION_STATUSES).toEqual([
      "idle",
      "listening",
      "thinking",
      "working",
      "attention",
      "quiet",
    ]);
    for (const status of DESKTOP_COMPANION_STATUSES) {
      expect(capsuleSource).toContain(`${status}:`);
      expect(
        isDesktopCompanionState({
          status,
          summary: `Status ${status}`,
          badgeText: "2",
          appId: "assistant",
          updatedAt: "2026-12-26T10:00:00.000Z",
        }),
      ).toBe(true);
    }
    expect(
      isDesktopCompanionState({
        status: "unknown",
        updatedAt: "2026-12-26T10:00:00.000Z",
      }),
    ).toBe(false);
    expect(capsuleSource).toContain('state.status === "quiet"');
    expect(capsuleSource).toContain('tabindex="-1"');
    expect(capsuleSource).toContain("@pointerdown.prevent");
    expect(capsuleSource).toContain("prefers-reduced-motion: reduce");
  });

  it("uses Fluent CSS tokens without hardcoded hex colors in capsule and overlay styles", () => {
    const capsuleStyle = parse(capsuleSource).descriptor.styles[0]?.content ?? "";
    const overlayStyle = parse(overlaySource).descriptor.styles[0]?.content ?? "";
    expect(capsuleStyle).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
    expect(overlayStyle).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
    expect(overlayStyle).toContain("var(--surface-glass)");
    expect(overlayStyle).toContain("var(--shadow-elevated)");
  });

  it("supports flyout dismiss-on-blur and pinned right-sidebar dock mode with <=260ms built-in motion", () => {
    expect(overlaySource).toContain(`:data-mode="pinned ? 'dock' : 'flyout'"`);
    expect(overlaySource).toContain("is-pinned");
    expect(overlaySource).toContain("is-flyout");
    expect(overlaySource).toContain('data-testid="overlay-pin-toggle"');
    expect(overlaySource).toContain("if (!props.open || props.pinned) return;");
    expect(overlaySource).toContain("Escape");
    expect(overlaySource).toContain("useMotion()");
    expect(overlaySource).toContain("motion.reduced.value");
    expect(overlaySource).toContain("duration: 0.22");
    expect(overlaySource).toContain("duration: 0.16");
    expect(desktopViewSource).toContain("event.altKey");
    expect(desktopViewSource).toContain('event.code === "Space"');
    expect(desktopViewSource).toContain("<CompanionCapsule");
    expect(desktopViewSource).toContain("<MicaOverlayHost");
  });
});
