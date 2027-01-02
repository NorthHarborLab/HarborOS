import { afterEach, beforeEach, describe, it, expect, vi } from "vitest";
import { createSSRApp, h, nextTick } from "vue";
import { renderToString } from "vue/server-renderer";
import PanelControls from "../workspace/PanelControls.vue";
import { Files } from "lucide-vue-next";
import {
  resetFallbackLayoutStorage,
  seedFallbackLayoutStorage,
  useWorkspace,
  type WorkspaceView,
} from "../workspace/layout";

const views: WorkspaceView[] = [
  { id: "files", icon: Files, label: "文件", edge: "left", initial: true },
  { id: "git", icon: Files, label: "Git", edge: "right", initial: true },
  { id: "terminal", icon: Files, label: "终端", edge: "bottom", transient: true },
];
describe("独立工作区布局", () => {
  beforeEach(() => {
    resetFallbackLayoutStorage();
  });
  afterEach(() => vi.unstubAllGlobals());
  it.each(views)("面板标题栏仅保留收起操作（$edge）", async (view) => {
    const html = await renderToString(createSSRApp({ render: () => h(PanelControls, { view }) }));
    expect(html.match(/<button\b/g)).toHaveLength(1);
    expect(html).toContain(`aria-label="收起${view.label}"`);
  });
  it("移位只替换目标区并保留被替换视图的入口", async () => {
    const dock = useWorkspace("agent", views);
    dock.move("git", "left");
    expect(dock.visible("files")).toBe(false);
    expect(dock.active.value).toEqual({ left: "git", right: "", bottom: "" });
    dock.toggle("files");
    dock.move("git", "bottom");
    await nextTick();
    expect(useWorkspace("agent", views).active.value).toEqual({
      left: "files",
      right: "",
      bottom: "git",
    });
    expect(useWorkspace("code", views).active.value.right).toBe("git");
  });
  it("设置在应用后生效，关闭的视图不能通过快捷键重开", async () => {
    const dock = useWorkspace("code", views);
    dock.openSettings();
    dock.settings.value!.views.files!.enabled = false;
    dock.settings.value!.views.git!.edge = "bottom";
    expect(dock.visible("files")).toBe(true);
    dock.saveSettings();
    dock.show("files");
    await nextTick();
    expect(dock.visible("files")).toBe(false);
    expect(useWorkspace("code", views).active.value.bottom).toBe("git");
    expect(dock.rails.value.bottom.map((item) => item.id)).toEqual(["git", "terminal"]);
  });
  it("应用设置后能再次打开并独立编辑新草稿", () => {
    const dock = useWorkspace("code", views);
    dock.openSettings();
    dock.settings.value!.views.files!.enabled = false;
    dock.saveSettings();
    dock.openSettings();
    expect(dock.settings.value!.views.files!.enabled).toBe(false);
    dock.settings.value!.views.files!.enabled = true;
    expect(dock.enabled("files")).toBe(false);
    dock.saveSettings();
    dock.openSettings();
    expect(dock.enabled("files")).toBe(true);
    expect(dock.settings.value!.views.files!.enabled).toBe(true);
  });
  it("窄窗优先显示最近操作的侧栏，恢复宽度后两侧复原", () => {
    const dock = useWorkspace("agent", views);
    dock.width.value = 800;
    dock.show("git");
    expect(dock.visible("files")).toBe(false);
    dock.width.value = 1200;
    expect(dock.visible("files")).toBe(true);
    dock.resize("left", 2000);
    expect(dock.sizes.value.left + dock.sizes.value.right).toBeLessThanOrEqual(774);
  });
  it("恢复布局不会自动启动终端", async () => {
    const dock = useWorkspace("agent", views);
    dock.show("terminal");
    await nextTick();
    expect(useWorkspace("agent", views).visible("terminal")).toBe(false);
  });
  it("同栏排序不切换当前视图，隐藏入口不参与键盘排序", async () => {
    const items: WorkspaceView[] = [
      ...views,
      ...["search", "tabs", "tools"].map((id) => ({
        id,
        label: id,
        icon: Files,
        edge: "left" as const,
      })),
    ];
    const dock = useWorkspace("code", items);
    dock.openSettings();
    dock.settings.value!.views.tabs!.enabled = false;
    dock.saveSettings();
    dock.reorder("search", 1);
    expect(dock.rails.value.left.map((view) => view.id)).toEqual(["files", "tools", "search"]);
    dock.move("search", "left", "files");
    dock.reorder("files", -1);
    expect(dock.active.value.left).toBe("files");
    await nextTick();
    const restored = useWorkspace("code", items);
    expect(restored.rails.value.left.map((view) => view.id)).toEqual(["files", "search", "tools"]);
    expect(restored.enabled("tabs")).toBe(false);
  });
  it("跨栏插入图标后可独立开关两侧，底部入口不会重复", async () => {
    const dock = useWorkspace("agent", views);
    dock.move("terminal", "right", "git");
    expect(dock.rails.value.right.map((view) => view.id)).toEqual(["terminal", "git"]);
    expect(dock.rails.value.bottom).toHaveLength(0);
    dock.toggle("terminal");
    expect(dock.active.value).toEqual({ left: "files", right: "", bottom: "" });
    dock.move("git", "bottom");
    dock.show("terminal");
    dock.toggle("files");
    expect(dock.active.value).toEqual({ left: "", right: "terminal", bottom: "git" });
    await nextTick();
    const restored = useWorkspace("agent", views);
    expect(restored.rails.value.right.map((view) => view.id)).toEqual(["terminal"]);
    expect(restored.active.value).toEqual({ left: "", right: "", bottom: "git" });
  });
  it("过滤重复及退役视图并补入默认新视图", () => {
    const key = "mistyberry.workspace.code.v1";
    const old = { views: { git: { edge: "left", enabled: true } }, active: { left: "git" } };
    seedFallbackLayoutStorage(key, JSON.stringify(old));
    expect(useWorkspace("code", views).rails.value.left.map((view) => view.id)).toEqual([
      "files",
      "git",
    ]);
    seedFallbackLayoutStorage(key, JSON.stringify({ ...old, order: ["gone", "git", "git"] }));
    const dock = useWorkspace("code", views);
    expect(dock.rails.value.left.map((view) => view.id)).toEqual(["git", "files"]);
    expect(dock.active.value.left).toBe("git");
    expect(dock.rails.value.bottom).toHaveLength(1);
  });
  it("损坏的本地布局不影响使用", () => {
    seedFallbackLayoutStorage("mistyberry.workspace.agent.v1", "{");
    expect(useWorkspace("agent", views).visible("files")).toBe(true);
  });
});
it("宿主存储在 localStorage 被禁用时恢复位置、尺寸、开关、窄屏焦点和提示词", async () => {
  const saved = new Map<string, string>();
  const store = {
    async get<T>(key: string) {
      const json = saved.get(key);
      return json ? { value: JSON.parse(json) as T, revision: 1, expiresAt: null } : null;
    },
    async set(key: string, value: unknown) {
      saved.set(key, JSON.stringify(value));
      return { revision: 1 };
    },
  };
  const first = useWorkspace("code", views, store);
  await first.restored;
  first.openSettings();
  first.settings.value!.views.terminal!.enabled = false;
  first.settings.value!.commit = { engine: "agy", prompt: "说明业务影响" };
  first.saveSettings();
  first.layout.value.gitTab = "branches";
  first.layout.value.commitHeight = 174;
  first.layout.value.explorer = { showIgnored: true, gitColors: false };
  first.resize("right", 413);
  first.show("git");
  await nextTick();
  await Promise.resolve();
  const next = useWorkspace("code", views, store);
  await next.restored;
  expect(next.layout.value.gitTab).toBe("branches");
  expect(next.layout.value.commitHeight).toBe(174);
  expect(next.layout.value.explorer).toEqual({ showIgnored: true, gitColors: false });
  expect(next.sizes.value.right).toBe(413);
  next.width.value = 800;
  expect(next.visible("git")).toBe(true);
  expect(next.enabled("terminal")).toBe(false);
  expect(next.layout.value.commit).toEqual({ engine: "agy", prompt: "说明业务影响" });
  const agent = useWorkspace("agent", views, store);
  await agent.restored;
  expect(agent.enabled("terminal")).toBe(true);
});
