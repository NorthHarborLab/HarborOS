// @vitest-environment grid
import { setImmediate } from "node:timers/promises";
import { afterEach, expect, it, vi } from "vitest";
import {
  createRenderer,
  defineComponent,
  h,
  onBeforeUnmount,
  onMounted,
  ref,
  shallowRef,
} from "vue";
import App from "./host-packages/HostPackagesApp.vue";

const installed = vi.fn(async () => ({ items: [{ name: "libc6" }], total: 1 }));
const reported = vi.fn();
const permissions = vi.fn();
const visible = ref(false);
const queries = vi.fn();
const rendered: string[] = [];
const upgradable = vi.fn(async () => ({
  items: [{ name: "openssl" }],
  total: 1,
  securityCount: 0,
}));
let selectTab: (id: string) => void;
vi.mock("./host-packages/HostPackageTerminalDrawer.vue", () => ({ default: () => null }));
vi.mock("./host-packages/HostPackageDetailDrawer.vue", () => ({ default: () => null }));
vi.mock("./host-packages/HostPackageConfirmModal.vue", () => ({ default: () => null }));
vi.mock("@mistyberry/desktop-sdk", async () => ({
  ...(await import("@mistyberry/desktop-sdk/ui/useAppLoading")),
  createTranslator: () => String,
  AppLoadingOverlay: () => null,
  EmptyState: () => null,
  FormModal: () => null,
  AppSidebarLayout: defineComponent(
    (_, { slots, emit }) => {
      selectTab = (id) => emit("update:modelValue", id);
      return () => (visible.value ? h("section", slots.default?.()) : null);
    },
    { inheritAttrs: false },
  ),
  useMistyBerryDesktop: () => ({
    readyPromise: Promise.resolve({}),
    client: {
      on: vi.fn(),
      permissions: { can: permissions },
      sudo: { status: async () => ({ elevated: false, allowSudo: false }) },
      hostPackages: {
        installed,
        upgradable,
        overview: async () => ({ available: true, backend: "dnf" }),
      },
    },
    feedback: { notifyError: reported, tip: { error: reported } },
  }),
}));

interface GridOptions {
  gridOptions: {
    proxyConfig: { ajax: { query: (input: object) => Promise<{ result: object[] }> } };
  };
}

// The SDK grid only mounts the proxy. The application must request the first page.
vi.mock("@mistyberry/desktop-sdk/ui/grid", () => ({
  useVbenVxeGrid({ gridOptions }: GridOptions) {
    const rows = shallowRef<object[]>([]);
    async function load() {
      queries();
      rows.value = (await gridOptions.proxyConfig.ajax.query({})).result;
    }
    const api = { isMounted: false, reload: load, query: load };
    const Grid = defineComponent((_, { slots }) => {
      onMounted(() => {
        api.isMounted = true;
      });
      onBeforeUnmount(() => {
        api.isMounted = false;
      });
      return () =>
        h(
          "table",
          rows.value.map((row) => slots.name?.({ row })),
        );
    });
    return [Grid, api];
  },
}));

// Mount the real app and row slots without a DOM, and delay the sidebar page like an out-in transition.
const renderer = createRenderer<object, object>({
  createElement: () => ({ addEventListener: vi.fn() }),
  createText: () => ({}),
  createComment: () => ({}),
  insert() {},
  remove() {},
  patchProp() {},
  setText() {},
  setElementText(_, text) {
    rendered.push(text);
  },
  parentNode: () => null,
  nextSibling: () => null,
});

function mount(allow: boolean) {
  permissions.mockImplementation(
    async (resource: string, action: string) =>
      allow && resource === "host.package" && action === "read",
  );

  const app = renderer.createApp(App);
  app.mount({});
  return app;
}

afterEach(() => {
  visible.value = false;
  rendered.length = 0;
  vi.clearAllMocks();
  vi.unstubAllGlobals();
});

it("renders the first authorized package page exactly once when the grid mounts", async () => {
  const app = mount(true);
  try {
    await setImmediate();
    expect(queries).not.toHaveBeenCalled();
    visible.value = true;
    await setImmediate();
    expect(queries).toHaveBeenCalledTimes(1);
    expect(installed).toHaveBeenCalledTimes(1);
    expect(rendered).toContain("libc6");
    selectTab("upgradable");
    await setImmediate();
    expect(upgradable).toHaveBeenCalledTimes(1);
    expect(rendered).toContain("openssl");
    selectTab("installed");
    await setImmediate();
    expect(installed).toHaveBeenCalledTimes(2);
  } finally {
    app.unmount();
  }
});

it("does not request package without read permission", async () => {
  visible.value = true;
  const app = mount(false);
  try {
    await setImmediate();
    expect(permissions).toHaveBeenCalledWith("host.package", "read");
    expect(installed).not.toHaveBeenCalled();
    expect(queries).not.toHaveBeenCalled();
  } finally {
    app.unmount();
  }
});

it("reports a failed initial package request without retrying", async () => {
  installed.mockRejectedValueOnce(new Error("offline"));
  visible.value = true;
  const app = mount(true);
  try {
    await setImmediate();
    expect(installed).toHaveBeenCalledTimes(1);
    expect(reported).toHaveBeenCalledTimes(1);
    expect(rendered).not.toContain("libc6");
  } finally {
    app.unmount();
  }
});
