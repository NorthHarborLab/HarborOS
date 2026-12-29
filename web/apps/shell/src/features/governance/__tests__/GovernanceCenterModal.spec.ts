import { readFileSync } from "node:fs";
import { parse } from "vue/compiler-sfc";
import { describe, expect, it } from "vitest";
import { getGovernanceLabels } from "../i18n";

const modalSource = readFileSync(
  new URL("../GovernanceCenterModal.vue", import.meta.url),
  "utf8",
);
const overlaySource = readFileSync(
  new URL("../../../components/MicaOverlayHost.vue", import.meta.url),
  "utf8",
);
const desktopViewSource = readFileSync(
  new URL("../../../views/DesktopView.vue", import.meta.url),
  "utf8",
);
const useDesktopSource = readFileSync(
  new URL("../../desktop/useDesktop.ts", import.meta.url),
  "utf8",
);

describe("GovernanceCenterModal & Companion Proposals", () => {
  it("compiles GovernanceCenterModal and MicaOverlayHost SFCs with zero syntax errors", () => {
    const modalParsed = parse(modalSource);
    const overlayParsed = parse(overlaySource);
    expect(modalParsed.errors).toEqual([]);
    expect(overlayParsed.errors).toEqual([]);
    expect(modalParsed.descriptor.template?.content).toBeTruthy();
    expect(overlayParsed.descriptor.template?.content).toBeTruthy();
  });

  it("provides complete bilingual zh-CN and en-US labels with zero raw Chinese in modal template", () => {
    const zh = getGovernanceLabels("zh-CN");
    const en = getGovernanceLabels("en-US");
    expect(zh.title).toBeTruthy();
    expect(en.title).toBeTruthy();
    expect(zh.title).not.toEqual(en.title);
    expect(Object.keys(zh).sort()).toEqual(Object.keys(en).sort());
    expect(Object.keys(zh.statusMap).sort()).toEqual(Object.keys(en.statusMap).sort());
    const template = parse(modalSource).descriptor.template?.content ?? "";
    expect(template).not.toMatch(/[\u4e00-\u9fff]/u);
  });

  it("uses Fluent CSS tokens without hardcoded hex colors in GovernanceCenterModal styles", () => {
    const style = parse(modalSource).descriptor.styles[0]?.content ?? "";
    expect(style).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
    expect(style).toContain("var(--surface");
    expect(style).toContain("var(--border)");
    expect(style).toContain("var(--font-mono)");
    expect(style).toContain("tabular-nums");
    expect(style).toContain("var(--on-accent)");
  });

  it("wires sudo elevation, proxy SHA-256 validation, manual takeover, and delegations", () => {
    expect(modalSource).toContain("sudo.requestElevation");
    expect(modalSource).toContain("/^[a-fA-F0-9]{64}$/");
    expect(modalSource).toContain("governance.resolveProxy");
    expect(modalSource).toContain("governance.manualTakeover");
    expect(modalSource).toContain("governance.saveDelegation");
    expect(modalSource).toContain("governance.revokeDelegation");
    expect(modalSource).toContain("governance.runAuditVerify");
    expect(modalSource).not.toContain("<h1");
  });

  it("wires MicaOverlayHost proposal actions, governance shortcut, and persistent daemon state", () => {
    expect(overlaySource).toContain('data-testid="overlay-governance-shortcut"');
    expect(overlaySource).toContain('data-testid="overlay-proposals"');
    expect(overlaySource).toContain("emit('decide-proposal', proposal.proposalId, 'accept')");
    expect(overlaySource).toContain("emit('decide-proposal', proposal.proposalId, 'ground')");
    expect(overlaySource).toContain("emit('arrange-proposal', proposal)");
    expect(desktopViewSource).toContain("<GovernanceCenterModal");
    expect(desktopViewSource).toMatch(/@contextmenu\.prevent="[^"]*governance\.openCenter\(\)"/);
    expect(desktopViewSource).toContain('data-testid="governance-taskbar-badge"');
    expect(desktopViewSource).toContain('id: "desktop:governance"');
    expect(useDesktopSource).toContain("companionStateServerBacked");
    expect(useDesktopSource).toContain("reportDesktopPresence");
    expect(useDesktopSource).toContain("refreshCompanionSnapshot");
  });
});
