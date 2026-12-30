import { readFileSync } from "node:fs";
import { parse } from "vue/compiler-sfc";
import { describe, expect, it } from "vitest";
import { rawMessages } from "../i18n";
import { createMindPreviewBackend } from "../previewMock";
import { parseOverviewResponse, parseStreamFrame } from "../types";

const appVueSource = readFileSync(new URL("../App.vue", import.meta.url), "utf8");
const orbVueSource = readFileSync(
  new URL("../components/CoronaOrbCanvas.vue", import.meta.url),
  "utf8",
);

describe("Harbor Mind Phase 1 Silicon Corona Studio", () => {
  it("compiles App.vue and CoronaOrbCanvas.vue with zero template Chinese literals or inline alerts", () => {
    const appParsed = parse(appVueSource);
    const orbParsed = parse(orbVueSource);
    expect(appParsed.errors).toEqual([]);
    expect(orbParsed.errors).toEqual([]);

    const appTemplate = appParsed.descriptor.template?.content ?? "";
    const orbTemplate = orbParsed.descriptor.template?.content ?? "";
    expect(appTemplate).not.toMatch(/[\u4e00-\u9fff]/u);
    expect(orbTemplate).not.toMatch(/[\u4e00-\u9fff]/u);
    expect(appTemplate).not.toContain("<h1");
    expect(appVueSource).not.toContain("setInterval");
  });

  it("maintains strict bilingual zh-CN and en-US message key parity", () => {
    const zhKeys = Object.keys(rawMessages["zh-CN"]).sort();
    const enKeys = Object.keys(rawMessages["en-US"]).sort();
    expect(zhKeys).toEqual(enKeys);
    expect(zhKeys.length).toBeGreaterThan(80);
  });

  it("parses overview payloads, SSE stream frames, and preview text + voice turns", async () => {
    const mock = createMindPreviewBackend();
    const requestHandler = mock.handlers["appBackend.request"];
    expect(requestHandler).toBeTypeOf("function");

    const overviewResp = (await requestHandler!({
      method: "GET",
      path: "/overview?localHour=14",
    })) as { status: number; bodyText: string };
    expect(overviewResp.status).toBe(200);
    const overview = parseOverviewResponse(JSON.parse(overviewResp.bodyText));
    expect(overview.persona.brainCoreMode).toBe("hybrid");
    expect(overview.modulators.some((m) => m.key === "VitalFlux")).toBe(true);

    const textTurnResp = (await requestHandler!({
      method: "POST",
      path: "/turns",
      body: JSON.stringify({ text: "检查当前系统体征", inputModality: "text" }),
    })) as { status: number; bodyText: string };
    expect(textTurnResp.status).toBe(200);
    const parsedTurn = JSON.parse(textTurnResp.bodyText) as {
      userTurn: { inputModality: string; content: string };
      assistantTurn: { spokenBrief: string };
    };
    expect(parsedTurn.userTurn.inputModality).toBe("text");
    expect(parsedTurn.userTurn.content).toBe("检查当前系统体征");
    expect(parsedTurn.assistantTurn.spokenBrief).toBeTruthy();

    const deltaFrame = parseStreamFrame({ type: "delta", deltaText: "你好，伙伴" });
    expect(deltaFrame?.type).toBe("delta");
    expect(deltaFrame?.deltaText).toBe("你好，伙伴");
  });
});
