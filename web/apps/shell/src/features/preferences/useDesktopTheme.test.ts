import { describe, expect, it } from "vitest";
import { accentForeground, defaultTheme, resolveAccentColor } from "@desktop/ui/theme";
import { readableAccent } from "./useDesktopTheme";

const gray = (value: number) => "#" + value.toString(16).padStart(2, "0").repeat(3);
describe("runtime accent contrast", () => {
  for (const mode of ["light", "dark"] as const) {
    it("preserves all gray shades and meets the contrast threshold in " + mode, () => {
      const preset = defaultTheme.accentColor;
      expect(readableAccent(preset, mode)).toBe(preset);
      for (let i = 0; i < 256; i++) {
        const original = gray(i);
        const adjusted = readableAccent(original, mode);
        const relative = i / 255 <= 0.04045 ? i / 255 / 12.92 : ((i / 255 + 0.055) / 1.055) ** 2.4;
        const fg = accentForeground(resolveAccentColor(adjusted, mode));
        const ratio = fg === "#ffffff" ? 1.05 / (relative + 0.05) : (relative + 0.05) / 0.05;
        expect(ratio).toBeGreaterThanOrEqual(4.5);
        expect(adjusted).toBe(original);
        expect(readableAccent(adjusted, mode)).toBe(adjusted);
      }
    });
  }
});
