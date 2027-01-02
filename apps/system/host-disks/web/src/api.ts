import { t as tr } from "./text";
import {
  computed,
  inject,
  onMounted,
  onBeforeUnmount,
  reactive,
  ref,
  shallowRef,
  type InjectionKey,
} from "vue";
import {
  useAppFeedback,
  useAppLoading,
  type DesktopHostDiskTopology,
  type DesktopHostDiskOperationRecord as RecordItem,
  type DesktopHostDiskSubmitInput,
  type DesktopHostDisks,
  type DesktopHostSmartDictionaryQuery,
} from "@mistyberry/desktop-sdk";
import { labels, pending, reconcile, message, uncertain } from "./rules";
import { operations } from "./definitions/constants";
import type { Client, Action } from "./definitions/types";

export async function dictionaryPage(
  api: Pick<DesktopHostDisks, "listSmartDictionary">,
  query: DesktopHostSmartDictionaryQuery,
) {
  const { items, total } = await api.listSmartDictionary(query);
  return { page: { total }, result: items };
}

export function submitDisk(api: DesktopHostDisks, input: DesktopHostDiskSubmitInput) {
  return api[operations[input.kind][1]](input);
}

export async function locateOperation(
  api: Pick<DesktopHostDisks, "listOperations">,
  key: string,
  active: RecordItem[],
) {
  return reconcile(key, active) ?? reconcile(key, await api.listOperations());
}

export async function sendOnce(send: () => Promise<RecordItem>) {
  try {
    return await send();
  } catch (error) {
    if (!uncertain(error)) throw error;
    return null;
  }
}

export function createWorkspace(client: Client) {
  const api = client.hostDisks;
  const feedback = useAppFeedback(
    client.tip && client.message ? { tip: client.tip, message: client.message } : undefined,
  );
  const initialLoading = useAppLoading({ delayMs: 100 });
  const topology = shallowRef<DesktopHostDiskTopology>();
  const action = shallowRef<Action>();
  const busy = ref(false);
  const loading = ref(false);
  const offline = ref("");
  const missing = ref("");
  const unlocking = ref("");
  const revision = ref(0);
  const records = reactive(new Map<string, RecordItem>());
  let lastIncompleteReason = "";

  const locked = computed(
    () =>
      !!offline.value ||
      !topology.value?.hostAgentConnected ||
      !topology.value.topologyComplete ||
      !!missing.value ||
      !!unlocking.value ||
      records.size > 0,
  );

  function track(record: RecordItem) {
    if (pending(record.status)) {
      records.set(record.id, record);
    } else {
      records.delete(record.id);
      const summary = [
        tr(labels[record.status]),
        record.errorMessage,
        record.recoveryGuidance,
        record.createdDeviceOrPath,
      ]
        .filter(Boolean)
        .join(" · ");
      if (record.status === "Succeeded") {
        void feedback.tip.success(summary);
      } else {
        void feedback.tip.error(summary);
      }
    }
  }

  let generation = 0;
  let disposed = false;

  async function doRefresh(manual = true) {
    const current = ++generation;
    loading.value = true;
    try {
      const t = await api.getTopology();
      if (current !== generation) return;
      topology.value = t;
      offline.value = "";
      if (!t.topologyComplete && t.incompleteReason) {
        if (lastIncompleteReason !== t.incompleteReason) {
          lastIncompleteReason = t.incompleteReason;
          void feedback.tip.warning(`${t.incompleteReason} · ${tr("写操作已暂停，正在自动核对")}`);
        }
      } else {
        lastIncompleteReason = "";
      }
      if (manual) revision.value++;
      for (const op of t.activeOperations) {
        if (pending(op.status)) records.set(op.id, op);
      }
      if (
        unlocking.value &&
        t.luksVolumes.some((v) => v.luksUuid === unlocking.value && v.isUnlocked)
      ) {
        unlocking.value = "";
        void feedback.tip.success(tr("已核实加密卷处于解锁状态"));
        revision.value++;
      }
      if (missing.value) {
        const found = await locateOperation(api, missing.value, t.activeOperations);
        if (current !== generation) return;
        if (found) {
          missing.value = "";
          track(found);
        }
      }
      await Promise.all(
        [...records.keys()].map(async (id) => {
          const updated = await api.getOperation(id);
          if (current === generation) {
            track(updated);
            if (!pending(updated.status)) revision.value++;
          }
        }),
      );
    } catch (e) {
      if (current === generation) {
        const msg = message(e);
        const changed = offline.value !== msg;
        offline.value = msg;
        if (manual || changed) {
          void feedback.notifyError(e, msg);
        }
      }
    } finally {
      if (current === generation) loading.value = false;
    }
  }

  async function refresh(manual = true) {
    if (!topology.value) {
      return initialLoading.withLoading(() => doRefresh(manual), tr("正在连接工作台…"));
    }
    return doRefresh(manual);
  }

  async function elevate() {
    let s = await client.sudo.status();
    if (!s.elevated) s = await client.sudo.requestElevation(tr("管理主机磁盘与存储设备"));
    if (!s.elevated) throw new Error(tr("请先完成 Sudo 提权"));
    if (topology.value) topology.value = { ...topology.value, sudoElevated: true };
  }

  async function run(work: () => Promise<void>, sudo = true) {
    if (busy.value) throw new Error(tr("有请求正在处理"));
    busy.value = true;
    try {
      if (sudo) {
        if (locked.value) throw new Error(tr("请先核对连接、拓扑和后台操作"));
        await elevate();
        if (disposed || locked.value) throw new Error(tr("当前无法安全提交"));
      }
      await work();
    } finally {
      busy.value = false;
    }
  }

  async function execute(
    identity: { key: string } | { luksUuid: string },
    send: () => Promise<RecordItem>,
  ) {
    const record = await sendOnce(send);
    if (record) track(record);
    else if ("key" in identity) missing.value = identity.key;
    else unlocking.value = identity.luksUuid;
    if (!disposed) void refresh();
  }

  async function report(work: () => Promise<void>) {
    try {
      await work();
    } catch (e) {
      void feedback.notifyError(e, message(e));
    }
  }

  let timer: number | undefined;
  onMounted(() => {
    void refresh();
    timer = window.setInterval(() => {
      if (
        !loading.value &&
        !busy.value &&
        (locked.value ||
          topology.value?.raidArrays.some((a) => a.syncAction !== "idle" || a.isDegraded))
      ) {
        void refresh(false);
      }
    }, 5000);
  });

  onBeforeUnmount(() => {
    disposed = true;
    generation++;
    if (timer !== undefined) clearInterval(timer);
  });

  return reactive({
    api,
    feedback,
    initialLoading,
    topology,
    action,
    busy,
    locked,
    loading,
    records,
    missing,
    unlocking,
    offline,
    revision,
    refresh,
    run,
    execute,
    report,
    elevate,
  });
}

// 热更新只重载子组件时，沿用父组件提供的注入键。
export const workspaceKey: InjectionKey<ReturnType<typeof createWorkspace>> = Symbol.for(
  "mistyberry.host-disks.workspace",
);

export function useWorkspace() {
  const w = inject(workspaceKey);
  if (!w) throw new Error(tr("缺少磁盘工作区"));
  return w;
}
