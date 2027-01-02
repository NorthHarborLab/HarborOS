import { readFileSync } from "node:fs";
import type { AppManifest } from "@desktop/core";
import { parse } from "vue/compiler-sfc";
import { describe, expect, it } from "vitest";
import { getGovernanceLabels } from "../../governance/i18n";
import { mistyberryMindMediaPolicy } from "../api";

const hudSource = readFileSync(
  new URL("../../../components/CompanionVoiceHud.vue", import.meta.url),
  "utf8",
);
const overlaySource = readFileSync(
  new URL("../../../components/MicaOverlayHost.vue", import.meta.url),
  "utf8",
);

const mindManifest: AppManifest = {
  id: "mistyberry-mind",
  name: "MistyBerry Mind",
  description: "Silicon Symbiosis Mastermind",
  icon: "mistyberry:mistyberry-mind",
  version: "0.1.0",
  entryUrl: "http://10.99.0.5:82/packages/mistyberry-mind/0.1.0/index.html",
  protocolVersion: 1,
  permissions: ["pkg.mistyberry-mind/use"],
  mbpkgBackend: true,
  defaultSize: { width: 1340, height: 840 },
  minSize: { width: 760, height: 520 },
};

describe("MistyBerry Mind Scheme C Shell Spatial Companion & Media Policy", () => {
  it("grants microphone, autoplay and speech recognition exclusively to authorized installed mistyberry-mind origin", () => {
    const granted = ["pkg.mistyberry-mind/use"];
    const deniedPolicy = "microphone 'none'; autoplay 'none'; on-device-speech-recognition 'none'";

    expect(mistyberryMindMediaPolicy(mindManifest, mindManifest, granted)).toBe(
      "microphone 'src'; autoplay 'src'; on-device-speech-recognition 'src'",
    );
    expect(mistyberryMindMediaPolicy(mindManifest, mindManifest, [])).toBe(deniedPolicy);
    expect(mistyberryMindMediaPolicy(mindManifest, undefined, granted)).toBe(deniedPolicy);
    expect(
      mistyberryMindMediaPolicy(
        mindManifest,
        { ...mindManifest, entryUrl: "https://evil.example/index.html" },
        granted,
      ),
    ).toBe(deniedPolicy);
    expect(
      mistyberryMindMediaPolicy(mindManifest, { ...mindManifest, mbpkgBackend: false }, granted),
    ).toBe(deniedPolicy);
    expect(
      mistyberryMindMediaPolicy({ ...mindManifest, id: "mistyberry-board" }, mindManifest, granted),
    ).toBeUndefined();
  });

  it("compiles CompanionVoiceHud and MicaOverlayHost with zero raw Chinese, zero hex colors, and zero setInterval", () => {
    const hudParsed = parse(hudSource);
    const overlayParsed = parse(overlaySource);
    expect(hudParsed.errors).toEqual([]);
    expect(overlayParsed.errors).toEqual([]);

    const hudTemplate = hudParsed.descriptor.template?.content ?? "";
    const overlayTemplate = overlayParsed.descriptor.template?.content ?? "";
    expect(hudTemplate).not.toMatch(/[\u4e00-\u9fff]/u);
    expect(overlayTemplate).not.toMatch(/[\u4e00-\u9fff]/u);
    expect(hudTemplate).toContain('data-testid="companion-hud-input"');
    expect(hudTemplate).toContain('data-testid="companion-hud-mic"');
    expect(overlayTemplate).toContain('data-testid="overlay-mind-chat"');
    expect(overlayTemplate).toContain('data-testid="overlay-mind-input"');

    const hudStyle = hudParsed.descriptor.styles[0]?.content ?? "";
    const overlayStyle = overlayParsed.descriptor.styles[0]?.content ?? "";
    expect(hudStyle).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
    expect(overlayStyle).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
    expect(hudSource).not.toContain("setInterval");

    const zh = getGovernanceLabels("zh-CN");
    const en = getGovernanceLabels("en-US");
    expect(Object.keys(zh).sort()).toEqual(Object.keys(en).sort());
  });
});
