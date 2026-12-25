import type {
  DesktopHostLadder,
  LadderState,
  LadderRuntime,
  LadderConnection,
  LadderEvaluation,
  LadderRefreshSchedule,
} from "@harbor/desktop-sdk";
import { computed, ref, shallowRef, onMounted, onBeforeUnmount } from "vue";
import type { Client, Page, Point } from "./definitions/types";
import { applications, exits, sample } from "./telemetry";

async function callJson<T>(
  client: Client,
  method: "GET" | "POST" | "PUT" | "DELETE",
  path: string,
  body?: unknown,
): Promise<T> {
  const res = await client.appBackend.request({ method, path, body });
  const parsed = res.bodyText ? (JSON.parse(res.bodyText) as Record<string, unknown>) : {};
  if (res.status < 200 || res.status >= 300) {
    throw Object.assign(
      new Error(typeof parsed.message === "string" ? parsed.message : `HTTP ${res.status}`),
      {
        code: typeof parsed.code === "string" ? parsed.code : `http_${res.status}`,
        status: res.status,
      },
    );
  }
  return parsed as T;
}

function createLadderBackendApi(client: Client): DesktopHostLadder {
  return {
    state: () => callJson<LadderState>(client, "GET", "/state"),
    snapshot: () => callJson<LadderRuntime>(client, "GET", "/snapshot"),
    connections: () => callJson<LadderConnection[]>(client, "GET", "/connections"),
    logs: () => callJson<string[]>(client, "GET", "/logs"),
    refreshSchedule: () => callJson<LadderRefreshSchedule>(client, "GET", "/refresh-schedule"),
    updateRefreshSchedule: (input) =>
      callJson<LadderRefreshSchedule>(client, "PUT", "/refresh-schedule", input),
    save: (input) => callJson<LadderState>(client, "PUT", "/policy", input),
    importNodes: (input) => callJson<LadderState>(client, "POST", "/import-nodes", input),
    remove: (input) => callJson<LadderState>(client, "POST", "/remove", input),
    preview: (version) => callJson<string[]>(client, "POST", "/preview", { version }),
    evaluate: (input) => callJson<LadderEvaluation>(client, "POST", "/evaluate", input),
    validate: (input) => callJson<LadderEvaluation>(client, "POST", "/validate", input),
    importSet: (input) => callJson<LadderState>(client, "POST", "/rule-sets", input),
    refreshSet: (input) => callJson<LadderState>(client, "POST", "/rule-sets/refresh", input),
    dnsPreview: (input) => callJson<{ description: string }>(client, "POST", "/dns/preview", input),
    dnsTest: (input) =>
      callJson<{ description: string; elapsed: number; addresses: string[] }>(
        client,
        "POST",
        "/dns/test",
        input,
      ),
    control: (input) => callJson<LadderRuntime>(client, "POST", "/control", input),
    disconnect: (id) => callJson<void>(client, "POST", "/connections/disconnect", { id }),
    test: (id) => callJson<number>(client, "POST", "/nodes/test", { id }),
  };
}

export function useLadder(client: Client) {
  const api = createLadderBackendApi(client);
  const page = ref<Page>("概览"),
    state = shallowRef<LadderState>(),
    busy = ref(false),
    error = ref(""),
    info = ref(""),
    clock = ref(Date.now());
  const access = ref({ read: true, manage: true, network: true, inspect: true });
  const logs = ref<string[]>([]),
    connections = ref<LadderConnection[]>([]);
  const history = new Map<string, number[]>(),
    points = ref<Point[]>([]);
  let last = performance.now(),
    timer: number,
    fetching = false,
    disposed = false;
  const choices = computed(() => (state.value ? exits(state.value) : []));
  const apps = computed(() => (state.value ? applications(state.value, history) : []));
  const remaining = computed(() =>
    Math.max(0, Math.ceil((Date.parse(state.value?.runtime.pending || "") - clock.value) / 1000)),
  );
  const label = (id: string) => choices.value.find((x) => x.value === id)?.label ?? id;
  function failure(e: unknown) {
    error.value = e instanceof Error ? e.message : "操作失败，请刷新重试";
  }
  function accept(next: LadderState) {
    state.value = next;
    last = performance.now();
  }
  async function reload() {
    const next = await api.state();
    accept(next);
    error.value = "";
  }
  function update(runtime: LadderRuntime) {
    const old = state.value;
    if (!old) return;
    const now = performance.now();
    if (
      runtime.running &&
      old.runtime.running &&
      runtime.activeVersion === old.runtime.activeVersion
    ) {
      points.value = [
        ...points.value,
        sample(old.runtime, runtime, Math.max(0.1, (now - last) / 1000), history),
      ].slice(-60);
    } else {
      history.clear();
      points.value = [];
    }
    last = now;
    state.value = {
      ...old,
      runtime: {
        ...runtime,
        apps: runtime.apps.length ? runtime.apps : old.runtime.apps,
        delays: { ...old.runtime.delays, ...runtime.delays },
      },
    };
  }
  async function tick() {
    clock.value = Date.now();
    if (busy.value || fetching || disposed || !state.value) return;
    fetching = true;
    try {
      const version = state.value.version;
      const next = await api.snapshot();
      if (busy.value || state.value.version !== version) return;
      update(next);
      if (page.value === "实时连接" && access.value.inspect)
        connections.value = await api.connections();
      if (page.value === "日志" && access.value.inspect) logs.value = await api.logs();
    } catch (e) {
      failure(e);
      connections.value = [];
      logs.value = [];
    } finally {
      fetching = false;
    }
  }
  async function execute(action: () => Promise<void>) {
    if (busy.value) return false;
    error.value = "";
    info.value = "";
    busy.value = true;
    try {
      await action();
      return true;
    } catch (e) {
      failure(e);
      return false;
    } finally {
      busy.value = false;
    }
  }
  async function elevated<T>(action: () => Promise<T>) {
    try {
      return await action();
    } catch (e) {
      if (e && typeof e === "object" && "code" in e && e.code === "sudo_elevation_required") {
        const result = await client.sudo.requestElevation("更改主机代理与网络配置");
        if (result.elevated) return action();
      }
      throw e;
    }
  }
  async function control(action: "apply" | "stop" | "confirm" | "rollback") {
    const s = state.value;
    if (!s) return;
    const runtime = await elevated(() =>
      api.control({ version: s.version, action, pending: s.runtime.pending }),
    );
    update(runtime);
    await reload();
  }
  onMounted(async () => {
    await execute(async () => {
      access.value = { read: true, manage: true, network: true, inspect: true };
      await reload();
    });
    if (!disposed) timer = window.setInterval(() => void tick(), 1000);
  });
  onBeforeUnmount(() => {
    disposed = true;
    clearInterval(timer);
  });
  return {
    state,
    page,
    busy,
    error,
    info,
    access,
    logs,
    connections,
    choices,
    label,
    apps,
    remaining,
    points,
    api,
    execute,
    control,
    accept,
    elevated,
    reload,
    tick,
  };
}
