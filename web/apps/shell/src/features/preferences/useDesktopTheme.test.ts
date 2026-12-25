import { describe, expect, it } from "vitest";
import { defaultTheme, resolveAccentColor } from "@desktop/ui/theme";
import { readableAccent } from "./useDesktopTheme";

const gray = (value: number) => "#" + value.toString(16).padStart(2, "0").repeat(3);
describe("runtime accent contrast", () => {
  for (const mode of ["light", "dark"] as const) {
    it("preserves presets and adjusts only low-contrast shades in " + mode, () => {
      const preset = defaultTheme.accentColor;
      expect(readableAccent(preset, mode)).toBe(preset);
      for (let i = 0; i < 256; i++) {
        const original = gray(i);
        const adjusted = readableAccent(original, mode);
        const relative = ((i / 255 + 0.055) / 1.055) ** 2.4;
        const insufficient = relative <= 0.36 && 1.05 / (relative + 0.05) < 4.5;
        expect(resolveAccentColor(adjusted, mode)).toBe(insufficient ? gray(118) : original);
        expect(readableAccent(adjusted, mode)).toBe(adjusted);
      }
    });
  }
});
