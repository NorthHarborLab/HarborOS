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
import App from "./host-monitor/HostMonitorApp.vue";

function sample(name: string) {
  return {
    sampledAtUtc: "2026-12-29T00:00:00Z",
    cpu: { cores: [] },
    memory: {},
    disks: [],
    networks: [],
    users: [],
    totalProcesses: 1,
    processes: [{ name, commandLine: name, pid: 1 }],
  };
}

const snapshot = vi.fn(async () => sample("first-process"));
const reported = vi.fn();
const queries = vi.fn();
const rendered: string[] = [];
const visible = ref(true);
type Frame =
  | { kind: "snapshot"; sample: ReturnType<typeof sample> }
  | { kind: "status"; state: "forbidden" };
let receive: (frame: Frame) => void;
let permissionChanged: () => void;
let read = true;
const subscribe = vi.fn(async (_: object, listener: typeof receive) => {
  receive = listener;
  return vi.fn();
});

vi.mock("./host-monitor/components/ProcessDetailDrawer.vue", () => ({ default: () => null }));
vi.mock("./host-monitor/components/ProcessTerminateModal.vue", () => ({ default: () => null }));
vi.mock("./host-monitor/components/ProcessPriorityModal.vue", () => ({ default: () => null }));
vi.mock("./host-monitor/components/PerformanceWorkspace.vue", () => ({ default: () => null }));
vi.mock("./host-monitor/components/MonitorTopToolbar.vue", () => ({ default: () => null }));
vi.mock("@mistyberry/desktop-sdk", async () => ({
  ...(await import("@mistyberry/desktop-sdk/ui/useAppLoading")),
  createTranslator: () => String,
  desktopLocale: ref("en-US"),
  EmptyState: () => null,
  AppSinglePageLayout: () => null,
  AppSidebarLayout: defineComponent(
    (_, { slots }) =>
      () =>
        visible.value ? h("section", slots.default?.()) : null,
    { inheritAttrs: false },
  ),
  useAppFeedback: () => ({ notifyError: reported, tip: { error: reported } }),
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

function mount() {
  vi.stubGlobal("window", new EventTarget());
  const client = {
    on: (_event: string, handler: () => void) => {
      permissionChanged = handler;
    },
    sudo: { status: async () => ({ elevated: false, allowSudo: false }) },
    permissions: {
      can: async (resource: string, action: string) =>
        read && resource === "host.monitor" && action === "read",
    },
    window: { onOpened: vi.fn() },
    dataLinks: { subscribe: vi.fn() },
    hostMonitor: { snapshot, subscribe },
  };
  const app = renderer.createApp(App, { client });
  app.mount({});
  return app;
}

afterEach(() => {
  visible.value = true;
  rendered.length = 0;
  read = true;
  vi.clearAllMocks();
  vi.unstubAllGlobals();
});

it("renders a first snapshot even when the stream has not emitted and the page mounts late", async () => {
  visible.value = false;
  const app = mount();
  try {
    await setImmediate();
    expect(subscribe).toHaveBeenCalledTimes(1);
    expect(snapshot).toHaveBeenCalledTimes(1);
    expect(snapshot).toHaveBeenCalledWith({ sortBy: "cpu", sortOrder: "desc", limit: 300 });
    visible.value = true;
    await setImmediate();
    expect(rendered).toContain("first-process");
    expect(snapshot).toHaveBeenCalledTimes(1);
  } finally {
    app.unmount();
  }
});

it("does not read until granted and ignores a snapshot returned after revocation", async () => {
  read = false;
  let finish!: (value: ReturnType<typeof sample>) => void;
  snapshot.mockImplementationOnce(
    () =>
      new Promise((resolve) => {
        finish = resolve;
      }),
  );
  const app = mount();
  try {
    await setImmediate();
    expect(subscribe).not.toHaveBeenCalled();
    expect(snapshot).not.toHaveBeenCalled();
    read = true;
    permissionChanged();
    await setImmediate();
    expect(snapshot).toHaveBeenCalledTimes(1);
    read = false;
    permissionChanged();
    await setImmediate();
    finish(sample("revoked-process"));
    await setImmediate();
    expect(rendered).not.toContain("revoked-process");
  } finally {
    app.unmount();
  }
});

it("never overwrites a live frame with a late first response", async () => {
  let finish!: (value: ReturnType<typeof sample>) => void;
  snapshot.mockImplementationOnce(
    () =>
      new Promise((resolve) => {
        finish = resolve;
      }),
  );
  const app = mount();
  try {
    await setImmediate();
    expect(snapshot).toHaveBeenCalledTimes(1);
    receive({ kind: "snapshot", sample: sample("live-process") });
    await setImmediate();
    finish(sample("stale-process"));
    await setImmediate();
    expect(rendered).toContain("live-process");
    expect(rendered).not.toContain("stale-process");
  } finally {
    app.unmount();
  }
});

it("surfaces initial snapshot failure and keeps listening for recovery", async () => {
  snapshot.mockRejectedValueOnce(new Error("offline"));
  const app = mount();
  try {
    await setImmediate();
    expect(reported).toHaveBeenCalledTimes(1);
    receive({ kind: "snapshot", sample: sample("recovered-process") });
    await setImmediate();
    expect(rendered).toContain("recovered-process");
    expect(snapshot).toHaveBeenCalledTimes(1);
  } finally {
    app.unmount();
  }
});

it("uses a synchronous stream sample without requesting a duplicate snapshot", async () => {
  subscribe.mockImplementationOnce(async (_, listener) => {
    listener({ kind: "snapshot", sample: sample("immediate-process") });
    return vi.fn();
  });
  const app = mount();
  try {
    await setImmediate();
    expect(rendered).toContain("immediate-process");
    expect(snapshot).not.toHaveBeenCalled();
  } finally {
    app.unmount();
  }
});

it("renders a first response on a grid that was already visible", async () => {
  const app = mount();
  try {
    await setImmediate();
    expect(rendered).toContain("first-process");
    expect(snapshot).toHaveBeenCalledTimes(1);
    expect(queries).toHaveBeenCalledTimes(1);
  } finally {
    app.unmount();
  }
});
