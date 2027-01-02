// @vitest-environment grid
import { setImmediate as flush } from "node:timers/promises";
import { afterEach, expect, it, vi } from "vitest";
import { createRenderer, defineComponent, h, onBeforeUnmount, onMounted, ref } from "vue";
import App from "./App.vue";

const displayed = vi.fn();
const visible = ref(true);
const notifyError = vi.fn();
let selectGroup: (id: string) => void;

let permissionsChanged: () => Promise<void>;
let refresh: () => Promise<void>;
const hosts = [
  { id: "a", tags: ["alpha"] },
  { id: "b", tags: ["beta"] },
];
const remoteHosts = vi.fn(async () => ({ items: hosts }));
const can = vi.fn(async (_resource: string, action: string) => action === "read");

vi.mock("./api", () => ({
  client: {
    ready: async () => ({ theme: "light" }),
    theme: { subscribe() {} },
    storage: { get() {} },
    sudo: { status: async () => ({ elevated: false }) },
    hostTerminal: { remoteHosts: () => remoteHosts() },
    permissions: { can: (resource: string, action: string) => can(resource, action) },
    on(_event: string, listener: () => Promise<void>) {
      permissionsChanged = listener;
    },
    onWindowOpened() {},
    destroy() {},
  },
}));
vi.mock("@mistyberry/desktop-sdk", async (importOriginal) => ({
  ...(await importOriginal<object>()),
  AppLoadingOverlay: () => null,
  EmptyState: () => null,
  AppPageTransition: defineComponent({
    props: { pageKey: String },
    setup(props, { slots }) {
      return () => h("div", { key: props.pageKey }, visible.value ? slots.default?.() : []);
    },
  }),
  useAppFeedback: () => ({ notifyError }),
  useAppLoading: () => ({
    visible: ref(false),
    text: ref(""),
    withLoading: (work: () => Promise<unknown>) => work(),
    stop() {},
    reset() {},
  }),
}));
vi.mock("@mistyberry/desktop-sdk/ui/theme", () => ({
  bindModuleTheme: () => ({ initialize() {}, stop() {} }),
}));
vi.mock("./components/HostSidebar.vue", () => ({
  default: defineComponent({
    setup(_, { emit }) {
      selectGroup = (group) => emit("update:selectedGroup", group);
      return () => h("div");
    },
  }),
}));
vi.mock("./components/ProbeResultModal.vue", () => ({ default: () => null }));
vi.mock("./components/RemoteHostFormModal.vue", () => ({ default: () => null }));
vi.mock("./components/TerminalTabPane.vue", () => ({ default: () => null }));
vi.mock("./components/TofuFingerprintModal.vue", () => ({ default: () => null }));
vi.mock("./sftp/TerminalSftpDock.vue", () => ({ default: () => null }));

// SDK 1.2 仅在挂载后提供表格实例，代理查询必须由应用显式触发。
vi.mock("@mistyberry/desktop-sdk/ui/grid", () => ({
  useVbenVxeGrid({
    gridOptions,
  }: {
    gridOptions: {
      proxyConfig: { ajax: { query: (params: object) => Promise<{ result: unknown[] }> } };
    };
  }) {
    const query = async () => {
      expect(api.isMounted).toBe(true);
      displayed((await gridOptions.proxyConfig.ajax.query({})).result);
    };
    const api = { isMounted: false, query, reload: query };
    const Grid = defineComponent({
      setup() {
        onMounted(() => {
          api.isMounted = true;
        });
        onBeforeUnmount(() => {
          api.isMounted = false;
        });
        return () => h("div");
      },
    });
    return [Grid, api];
  },
}));

function mount() {
  class Observer {
    observe() {}
    disconnect() {}
  }
  vi.stubGlobal("MutationObserver", Observer);
  vi.stubGlobal("ResizeObserver", Observer);
  vi.stubGlobal("document", { documentElement: { dataset: {} } });
  let refreshButton: object | undefined;
  const parents = new WeakMap<object, object>();
  const app = createRenderer<object, object>({
    createElement: () => ({ style: {}, addEventListener() {} }),
    createText: () => ({}),
    createComment: () => ({}),
    insert(child, parent) {
      parents.set(child, parent);
    },
    remove(child) {
      parents.delete(child);
    },
    parentNode: (child) => parents.get(child) ?? null,
    nextSibling: () => null,
    patchProp(element, key, _prior, value) {
      if (key === "aria-label" && value === "刷新主机") refreshButton = element;
      if (element === refreshButton && key === "onClick") refresh = value;
    },
    setText() {},
    setElementText() {},
  }).createApp(App);
  app.mount({});
  return () => app.unmount();
}

afterEach(() => {
  visible.value = true;
  vi.unstubAllGlobals();
  vi.clearAllMocks();
});

it("总览首屏和分组重挂载显示缓存的主机，请求只发一次", async ({ onTestFinished }) => {
  onTestFinished(mount());
  await flush();
  expect(remoteHosts).toHaveBeenCalledTimes(1);
  expect(notifyError).not.toHaveBeenCalled();
  expect(displayed).toHaveBeenCalledExactlyOnceWith(hosts);
  selectGroup("alpha");
  await flush();
  expect(displayed).toHaveBeenLastCalledWith([hosts[0]]);
  expect(displayed).toHaveBeenCalledTimes(2);
  expect(remoteHosts).toHaveBeenCalledTimes(1);
});

it("未获读取权限时不预取，获权后读取并展示一次", async ({ onTestFinished }) => {
  can.mockResolvedValueOnce(false);
  onTestFinished(mount());
  await flush();
  expect(remoteHosts).not.toHaveBeenCalled();
  expect(displayed).not.toHaveBeenCalled();
  await permissionsChanged();
  await flush();
  expect(remoteHosts).toHaveBeenCalledTimes(1);
  expect(displayed).toHaveBeenCalledExactlyOnceWith(hosts);
});

it("获权后表格在目录返回前挂载，返回后仍展示一次", async ({ onTestFinished }) => {
  visible.value = false;
  can.mockResolvedValueOnce(false);
  onTestFinished(mount());
  await flush();
  let finish!: () => void;
  remoteHosts.mockImplementationOnce(
    () =>
      new Promise((resolve) => {
        finish = () => resolve({ items: hosts });
      }),
  );
  const loading = permissionsChanged();
  await flush();
  visible.value = true;
  await flush();
  expect(displayed).not.toHaveBeenCalled();
  finish();
  await loading;
  await flush();
  expect(remoteHosts).toHaveBeenCalledTimes(1);
  expect(displayed).toHaveBeenCalledExactlyOnceWith(hosts);
});

it("首次读取失败只报告一次，点击刷新后可以恢复", async ({ onTestFinished }) => {
  remoteHosts.mockRejectedValueOnce(new Error("unavailable"));
  onTestFinished(mount());
  await flush();
  expect(notifyError).toHaveBeenCalledTimes(1);
  expect(remoteHosts).toHaveBeenCalledTimes(1);
  await refresh();
  await flush();
  expect(remoteHosts).toHaveBeenCalledTimes(2);
  expect(displayed).toHaveBeenLastCalledWith(hosts);
});
