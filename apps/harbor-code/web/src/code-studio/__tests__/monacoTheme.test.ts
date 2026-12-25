import { describe, expect, it } from "vitest";
import {
  buildMonacoThemeData,
  formatMonacoHex,
  parseCssColorToRgba,
  readHostSemanticPalette,
} from "@harbor/dev-editor/helpers/monacoTheme";

describe("code-studio CSS semantic token to Monaco theme converter", () => {
  it("parses legacy comma rgb/rgba, modern CSS Color 4 space/slash rgb and hex tokens", () => {
    expect(parseCssColorToRgba("rgb(39, 39, 39)")).toEqual({ r: 39, g: 39, b: 39, a: 1 });
    expect(parseCssColorToRgba("rgb(255 255 255 / 8%)")).toEqual({
      r: 255,
      g: 255,
      b: 255,
      a: 0.08,
    });
    expect(parseCssColorToRgba("#60cdff")).toEqual({ r: 96, g: 205, b: 255, a: 1 });

    const hexWithAlpha = formatMonacoHex({ r: 96, g: 205, b: 255, a: 0.25 }, true);
    expect(hexWithAlpha).toBe("#60cdff40");
  });

  it("constructs valid Monaco standalone theme data matching host semantic palette", () => {
    const palette = readHostSemanticPalette();
    const lightTheme = buildMonacoThemeData({ ...palette, mode: "light" });
    expect(lightTheme.base).toBe("vs");
    for (const token of [
      "selectedForeground",
      "selectedIconForeground",
      "focusHighlightForeground",
    ]) {
      expect(lightTheme.colors["editorSuggestWidget." + token]).toBe(
        formatMonacoHex(palette.textStrong, false),
      );
    }
    expect(lightTheme.colors["editor.background"]).toMatch(/^#[0-9a-f]{6}$/);

    const darkTheme = buildMonacoThemeData({
      ...palette,
      mode: "dark",
      surface: { r: 39, g: 39, b: 39, a: 1 },
    });
    expect(darkTheme.base).toBe("vs-dark");
    expect(darkTheme.colors["editor.background"]).toBe("#272727");
  });
});
