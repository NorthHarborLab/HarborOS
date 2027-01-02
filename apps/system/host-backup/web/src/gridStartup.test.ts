// @vitest-environment grid
import { setImmediate as flush } from "node:timers/promises";
import { afterEach, expect, it, vi } from "vitest";
import { createRenderer, defineComponent, h, onBeforeUnmount, onMounted, ref } from "vue";
import App from "./App.vue";

const visible = ref(false);
const displayed = vi.fn();
const notifyError = vi.fn();
let selectTab: (id: string) => void;

const list = vi.fn(async () => ({ items: [{ id: "backup" }], total: 1, totalSizeBytes: 10 }));
const listPlans = vi.fn(async () => [{ id: "plan" }]);
const listTargets = vi.fn(async () => ({ blockDevices: [], ossBuckets: [], sftpHosts: [] }));
const can = vi.fn(async (_resource: string, action: string) => action === "read");

vi.mock("@mistyberry/desktop-sdk", async (importOriginal) => ({
  ...(await importOriginal<object>()),
  createDesktopClient: () => ({
    permissions: { can, subscribe() {} },
    hostBackup: { list, listPlans, listTargets },
  }),
  useMistyBerryDesktop: ({
    client,
    onReady,
  }: {
    client: object;
    onReady: (context: object) => Promise<void>;
  }) => ({
    client,
    readyPromise: Promise.resolve().then(() => onReady({})),
  }),
  AppLoadingOverlay: () => null,
  AppIcon: () => null,
  EmptyState: () => null,
  useAppFeedback: () => ({ notifyError }),
  useAppLoading: () => ({
    visible: ref(false),
    text: ref(""),
    withLoading: (work: () => Promise<unknown>) => work(),
    stop() {},
    reset() {},
  }),
  AppSidebarLayout: defineComponent({
    inheritAttrs: false,
    setup(_, { slots, emit }) {
      selectTab = (id) => emit("update:modelValue", id);
      return () => (visible.value ? h("div", slots.default?.()) : null);
    },
  }),
}));
vi.mock("./components/BackupPlanModal.vue", () => ({ default: () => null }));
vi.mock("./components/CreateBackupModal.vue", () => ({ default: () => null }));
vi.mock("./components/PackageDetailModal.vue", () => ({ default: () => null }));
vi.mock("./components/PackageSecretModal.vue", () => ({ default: () => null }));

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
  const parents = new WeakMap<object, object>();
  const app = createRenderer<object, object>({
    createElement: () => ({}),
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
    patchProp() {},
    setText() {},
    setElementText() {},
  }).createApp(App);
  app.mount({});
  return () => app.unmount();
}

afterEach(() => {
  visible.value = false;
  vi.clearAllMocks();
});

it("首次打开备份和计划时，各表在挂载后读取自己的列表一次", async ({ onTestFinished }) => {
  onTestFinished(mount());
  await flush();
  expect(listTargets).toHaveBeenCalledTimes(1);
  expect(list).not.toHaveBeenCalled();
  visible.value = true;
  await flush();
  expect(list).toHaveBeenCalledTimes(1);
  expect(listPlans).not.toHaveBeenCalled();
  selectTab("plans");
  await flush();
  expect(listPlans).toHaveBeenCalledTimes(1);
  expect(displayed).toHaveBeenNthCalledWith(1, [{ id: "backup" }]);
  expect(displayed).toHaveBeenNthCalledWith(2, [{ id: "plan" }]);
  expect(notifyError).not.toHaveBeenCalled();
});

it("首次读取备份失败只报告一次，切回备份时重新加载", async ({ onTestFinished }) => {
  list.mockRejectedValueOnce(new Error("unavailable"));
  visible.value = true;
  onTestFinished(mount());
  await flush();
  expect(notifyError).toHaveBeenCalledTimes(1);
  expect(displayed).toHaveBeenCalledExactlyOnceWith([]);
  selectTab("plans");
  await flush();
  selectTab("packages");
  await flush();
  expect(list).toHaveBeenCalledTimes(2);
  expect(displayed).toHaveBeenLastCalledWith([{ id: "backup" }]);
});

it("拒绝读取时不请求备份、计划或目标", async ({ onTestFinished }) => {
  can.mockResolvedValueOnce(false);
  visible.value = true;
  onTestFinished(mount());
  await flush();
  expect(can).toHaveBeenCalledWith("host.backup", "read");
  expect(list).not.toHaveBeenCalled();
  expect(listTargets).not.toHaveBeenCalled();
  expect(listPlans).not.toHaveBeenCalled();
});
