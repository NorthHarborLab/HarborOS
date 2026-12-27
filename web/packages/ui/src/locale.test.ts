import { describe, it, expect, afterEach } from "vitest";
import { computed } from "vue";
import { createTranslator, setDesktopLocale } from "./locale";

describe("desktop messages", () => {
  afterEach(() => setDesktopLocale());
  it("updates live labels and defaults to Chinese", () => {
    const t = createTranslator({ save: { "zh-CN": "保存", "en-US": "Save" } });
    const label = computed(() => t("save"));
    expect(label.value).toBe("保存");
    setDesktopLocale("en-US");
    expect(label.value).toBe("Save");
    setDesktopLocale("unsupported");
    expect(label.value).toBe("保存");
  });
});
