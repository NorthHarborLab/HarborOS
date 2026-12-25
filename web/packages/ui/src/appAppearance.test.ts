import { describe, expect, it } from "vitest";
import { appIconStyle, domainIconPalettes } from "./appAppearance";

describe("application icon appearance", () => {
  it("uses an explicit validated background for both gradient stops", () => {
    expect(appIconStyle("lucide:box", "#184A72")).toEqual({
      "--app-start": "#184A72",
      "--app-end": "#184A72",
    });
  });

  it("keeps automatic coloring when the configured value is absent or invalid", () => {
    expect(appIconStyle("lucide:box", undefined)).toEqual(appIconStyle("lucide:box", "invalid"));
  });

  it("maps icons to the nine business-domain gradient palettes", () => {
    expect(domainIconPalettes).toHaveLength(9);
    expect(appIconStyle("lucide:calculator")).toEqual({
      "--app-start": "#60B7FF",
      "--app-end": "#0067C0",
    });
    expect(appIconStyle("lucide:users")).toEqual({
      "--app-start": "#4CC9C0",
      "--app-end": "#0F766E",
    });
    expect(appIconStyle("lucide:shield-ban")).toEqual({
      "--app-start": "#9B9EFF",
      "--app-end": "#5B4CE0",
    });
    expect(appIconStyle("lucide:sliders-horizontal")).toEqual({
      "--app-start": "#8EA4B8",
      "--app-end": "#475569",
    });
    expect(appIconStyle("lucide:radio-tower")).toEqual({
      "--app-start": "#5CC6FF",
      "--app-end": "#1978C8",
    });
    expect(appIconStyle("lucide:user-round-search")).toEqual({
      "--app-start": "#FFBE6B",
      "--app-end": "#C86D14",
    });
    expect(appIconStyle("lucide:brain-circuit")).toEqual({
      "--app-start": "#C084FC",
      "--app-end": "#7C3AED",
    });
    expect(appIconStyle("lucide:hard-drive")).toEqual({
      "--app-start": "#52D1B8",
      "--app-end": "#118A7E",
    });
    expect(appIconStyle("lucide:monitor-cog")).toEqual({
      "--app-start": "#F28EB0",
      "--app-end": "#BE346E",
    });
  });
});
