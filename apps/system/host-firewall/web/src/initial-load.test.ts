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
import App from "./host-firewall/HostFirewallApp.vue";

const state = vi.fn(async () => ({
  available: true,
  protectedPorts: [],
  pendingRollback: { active: false },
  chains: [
    {
      name: "INPUT",
      rules: [
        {
          id: "INPUT-1",
          chain: "INPUT",
          target: "ACCEPT",
          connectionStates: [],
          humanSummary: "Loopback",
        },
      ],
    },
  ],
}));
const reported = vi.fn();
const permissions = vi.fn();
const visible = ref(false);
const queries = vi.fn();
const rendered: string[] = [];

vi.mock("./host-firewall/components/FirewallTraffic.vue", () => ({ default: () => null }));
vi.mock("./host-firewall/components/FirewallRuleEditorModal.vue", () => ({ default: () => null }));
vi.mock("./host-firewall/components/FirewallPreviewDiffModal.vue", () => ({ default: () => null }));
vi.mock("./host-firewall/components/FirewallRollbackCountdownModal.vue", () => ({
  default: () => null,
}));
vi.mock("@mistyberry/desktop-sdk", async () => ({
  ...(await import("@mistyberry/desktop-sdk/ui/useAppLoading")),
  createTranslator: () => String,
  parseAppIntent: () => undefined,
  AppLoadingOverlay: () => null,
  EmptyState: () => null,
  FormModal: () => null,
  AppSidebarLayout: defineComponent(
    (_, { slots }) => {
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
      hostFirewall: { state },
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
          rows.value.map((row) => slots.summary?.({ row })),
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
      allow && resource === "host.firewall" && action === "read",
  );
  vi.stubGlobal("window", {
    matchMedia: () => Object.assign(new EventTarget(), { matches: false }),
    clearTimeout,
  });
  vi.stubGlobal("document", Object.assign(new EventTarget(), { hidden: true }));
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

it("renders the first authorized firewall page exactly once when the grid mounts", async () => {
  const app = mount(true);
  try {
    await setImmediate();
    expect(queries).not.toHaveBeenCalled();
    visible.value = true;
    await setImmediate();
    expect(queries).toHaveBeenCalledTimes(1);
    expect(state).toHaveBeenCalledTimes(1);
    expect(rendered).toContain("Loopback");
  } finally {
    app.unmount();
  }
});

it("does not request firewall without read permission", async () => {
  visible.value = true;
  const app = mount(false);
  try {
    await setImmediate();
    expect(permissions).toHaveBeenCalledWith("host.firewall", "read");
    expect(state).not.toHaveBeenCalled();
    expect(queries).not.toHaveBeenCalled();
  } finally {
    app.unmount();
  }
});

it("reports a failed initial firewall request without retrying", async () => {
  state.mockRejectedValueOnce(new Error("offline"));
  visible.value = true;
  const app = mount(true);
  try {
    await setImmediate();
    expect(state).toHaveBeenCalledTimes(1);
    expect(reported).toHaveBeenCalledTimes(1);
    expect(rendered).not.toContain("Loopback");
  } finally {
    app.unmount();
  }
});
