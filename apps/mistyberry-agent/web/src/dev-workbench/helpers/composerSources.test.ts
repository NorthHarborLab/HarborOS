import type { DesktopDevExtensionCatalog, DesktopDevEngineCatalog } from "@mistyberry/desktop-sdk";
import { insertMention, mentions } from "./mentions";
import { describe, it, expect } from "vitest";
import { ref } from "vue";
import { useScopedDrafts } from "../usePromptDrafts";
import {
  checkSourceLimit,
  commandOptions,
  composerToken,
  eventSources,
  sourceLabel,
  type DraftSource,
} from "./composerSources";
const catalog: DesktopDevEngineCatalog = {
  engine: "codex",
  protocol: "app-server",
  accountType: null,
  models: [],
  modes: [],
  commands: [{ name: "review", description: "Review", scope: "local" }],
  quotas: [],
  capturedAt: "",
  warnings: [],
};
const draft: DraftSource = {
  reference: {
    path: "src/test.txt",
    kind: "file",
    revision: "A".repeat(64),
    startLine: 2,
    endLine: 8,
  },
  size: 5,
};
describe("指令补全及工作区引用", () => {
  it("仅识别光标所在独立词，支持 Git 筛选及单行或多行", () => {
    const text = "检查 @git:src/test.txt:L2-L8 这部分";
    const pos = composerToken(text, text.indexOf(" 这"))!;
    expect(pos).toMatchObject({
      marker: "@",
      changedOnly: true,
      start: 3,
      query: "src/test.txt",
      lines: { startLine: 2, endLine: 8 },
    });
    expect(text.slice(pos.caret)).toBe(" 这部分");
    expect(composerToken("@a:7", 4)?.lines).toEqual({ startLine: 7, endLine: 7 });
    expect(composerToken("@abc", 2)).toBeUndefined();
    for (const input of ["mail@host", "https://abc", "例子 /swarm", "中间 $review"])
      expect(composerToken(input, input.length)).toBeUndefined();
  });
  it("根据目录生成原生命令，并限制压缩入口", () => {
    const slash = composerToken("/", 1)!;
    const skill = composerToken("$rev", 4)!;
    expect(commandOptions(skill, catalog, false).map((i) => i.label)).toEqual(["$review"]);
    expect(commandOptions(slash, catalog, true).map((i) => i.label)).toEqual([
      "/compact",
      "$review",
    ]);
    expect(commandOptions(composerToken("/ 说明", 1)!, catalog, true).some((i) => i.compact)).toBe(
      false,
    );
    const agy: DesktopDevEngineCatalog = {
      ...catalog,
      engine: "agy",
      protocol: "acp",
      commands: ["swarm", "compact"].map((name) => ({ name, scope: "", description: "" })),
    };
    expect(commandOptions(skill, agy, true)).toEqual([]);
    expect(commandOptions(slash, agy, false).map((i) => i.label)).toEqual(["/swarm"]);
  });
  it("限制重复范围、数量和总字符，事件仅显示合法标签", () => {
    const next = { reference: { ...draft.reference, path: "other" }, size: 31995 };
    expect(checkSourceLimit([draft], next)).toBe("");
    expect(checkSourceLimit([draft], { ...next, size: 31996 })).toContain("32000");
    expect(
      checkSourceLimit([draft], {
        ...draft,
        reference: { ...draft.reference, revision: "B".repeat(64) },
      }),
    ).toContain("移除");
    expect(checkSourceLimit(Array<DraftSource>(8).fill(draft), next)).toContain("8 项");
    expect(
      eventSources([null, "bad", { path: "dir", kind: "directory" }, draft.reference]),
    ).toEqual(["@dir/", "@src/test.txt:L2-L8"]);
    expect(sourceLabel(draft.reference)).toBe("@src/test.txt:L2-L8");
  });
  it("不同工作区和会话引用独立，撤权立即清空全部", () => {
    const workspace = ref("a"),
      session = ref<string | null>(null),
      allowed = ref(true);
    const items = useScopedDrafts<DraftSource[]>(workspace, session, allowed, []);
    items.value = [draft];
    workspace.value = "b";
    expect(items.value).toEqual([]);
    workspace.value = "a";
    session.value = "1";
    expect(items.value).toEqual([]);
    items.value = [draft];
    session.value = null;
    expect(items.value).toEqual([draft]);
    allowed.value = false;
    allowed.value = true;
    expect(items.value).toEqual([]);
    session.value = "1";
    expect(items.value).toEqual([]);
  });
});

describe("Codex @ 插件与技能", () => {
  const plugin = {
    name: "product-design@openai-curated-remote",
    transport: "plugin",
    enabled: true,
  } as const;
  const plugins: DesktopDevExtensionCatalog = {
    workspaceId: "w",
    kind: "plugin",
    engine: "codex",
    items: [plugin],
  };
  const skills = {
    ...catalog,
    commands: [
      ...catalog.commands,
      { name: "product-design:index", scope: "plugin", description: "设计" },
    ],
  };
  const pos = (text: string) => composerToken(text, text.length)!;
  it("允许 @ 后空格、大小写和简写，保留正文并将引用放在开头", () => {
    for (const query of ["@ productiondesign", "@ProductDesign", "@product-design"]) {
      const token = pos("检查 " + query);
      const hit = mentions(token, skills, plugins)[0]!;
      expect(hit.label).toBe("@Product Design");
      const next = insertMention(token, hit);
      expect(next.text).toBe(
        "[@Product Design](plugin://product-design@openai-curated-remote) 检查 ",
      );
      expect(next.caret).toBe(next.text.length);
    }
  });
  it("没有技能映射时只插入插件引用，不构造未发现的技能", () => {
    const token = pos("@product");
    expect(insertMention(token, mentions(token, catalog, plugins)[0]!).text).toMatch(
      /^\[@Product Design\]/u,
    );
    expect(mentions(token, catalog)).toEqual([]);
  });
  it("跳过已停用、未安装、不匹配的目录和路径范围", () => {
    const token = pos("@product");
    expect(
      mentions(token, catalog, {
        ...plugins,
        items: [
          { ...plugin, enabled: false },
          { ...plugin, lifecycle: "install" },
        ],
      }),
    ).toEqual([]);
    expect(mentions(token, { ...catalog, engine: "agy" }, plugins)).toEqual([]);
    expect(mentions(token, catalog, { ...plugins, engine: "agy" })).toEqual([]);
    for (const query of ["@git:product", "@product:2", "/product", "$product"])
      expect(mentions(pos(query), skills, plugins)).toEqual([]);
  });
  it("草稿左侧的技能去重，保留光标后的文本", () => {
    const text = "$review 检查 @review 下一段";
    const token = composerToken(text, text.indexOf(" 下一段"))!;
    const result = insertMention(token, mentions(token, catalog)[0]!);
    expect(result.text.match(/\$review/gu)).toHaveLength(1);
    expect(result.text.slice(result.caret)).toBe(" 下一段");
  });
});
