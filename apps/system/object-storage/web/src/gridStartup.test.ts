// @vitest-environment grid
import { setImmediate as flush } from "node:timers/promises";
import { afterEach, expect, it, vi } from "vitest";
import { createRenderer, defineComponent, h, onBeforeUnmount, onMounted, ref } from "vue";
import App from "./App.vue";

const visible = ref(false);
const displayed = vi.fn();
const notifyError = vi.fn();
let selectTab: (id: string) => void;

const can = vi.fn(async (_resource: string, action: string) => action === "read");
const buckets = vi.fn(async () => ({ items: [{ id: "bucket" }], total: 1 }));
const providers = vi.fn(async () => ({ items: [{ id: "provider" }], total: 1 }));

vi.mock("@mistyberry/desktop-sdk", async (importOriginal) => ({
  ...(await importOriginal<object>()),
  createDesktopClient: () => ({ permissions: { can }, storageAdmin: { buckets, providers } }),
  useMistyBerryDesktop: () => ({ readyPromise: Promise.resolve() }),
  useNavigationHistory: () => ({ reset() {} }),
  AppSinglePageLayout: () => null,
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
vi.mock("@mistyberry/desktop-sdk/ui/useWindowSettings", () => ({ useWindowSettings() {} }));
vi.mock("@mistyberry/desktop-sdk/ui/EnumTag.vue", () => ({ default: () => null }));
vi.mock("./components/BucketEditorModal.vue", () => ({ default: () => null }));
vi.mock("./components/BucketPermissionsModal.vue", () => ({ default: () => null }));
vi.mock("./components/ProviderEditorModal.vue", () => ({ default: () => null }));
vi.mock("./components/StorageSettingsModal.vue", () => ({ default: () => null }));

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
  can.mockReset();
  vi.clearAllMocks();
});

it("侧栏延迟渲染时，逻辑桶和供应商在实际挂载后各加载一次", async ({ onTestFinished }) => {
  onTestFinished(mount());
  await flush();
  expect(can).toHaveBeenCalledWith("storage.bucket", "read");
  expect(buckets).not.toHaveBeenCalled();
  visible.value = true;
  await flush();
  expect(buckets).toHaveBeenCalledExactlyOnceWith({ page: 1, pageSize: 20, search: undefined });
  expect(providers).not.toHaveBeenCalled();
  selectTab("providers");
  await flush();
  expect(displayed).toHaveBeenNthCalledWith(1, [{ id: "bucket" }]);
  expect(displayed).toHaveBeenNthCalledWith(2, [{ id: "provider" }]);
  expect(providers).toHaveBeenCalledTimes(1);
  expect(notifyError).not.toHaveBeenCalled();
});

it("首次读取逻辑桶失败只报告一次，切回后重试成功", async ({ onTestFinished }) => {
  buckets.mockRejectedValueOnce(new Error("unavailable"));
  visible.value = true;
  onTestFinished(mount());
  await flush();
  expect(notifyError).toHaveBeenCalledTimes(1);
  expect(displayed).toHaveBeenCalledExactlyOnceWith([]);
  selectTab("providers");
  await flush();
  selectTab("buckets");
  await flush();
  expect(buckets).toHaveBeenCalledTimes(2);
  expect(displayed).toHaveBeenLastCalledWith([{ id: "bucket" }]);
});

it("只有供应商读取权限时首屏不会访问逻辑桶或重复查询供应商", async ({ onTestFinished }) => {
  can.mockImplementation(
    async (resource, action) => resource === "storage.provider" && action === "read",
  );
  visible.value = true;
  onTestFinished(mount());
  await flush();
  expect(buckets).not.toHaveBeenCalled();
  expect(providers).toHaveBeenCalledTimes(1);
  expect(displayed).toHaveBeenCalledExactlyOnceWith([{ id: "provider" }]);
});
