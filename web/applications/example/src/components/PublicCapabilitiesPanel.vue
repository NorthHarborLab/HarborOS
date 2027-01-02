<script setup lang="ts">
import type { DesktopTask } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { useFormDraft } from "@mistyberry/desktop-sdk/ui/useFormDraft";
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from "vue";
import type { DesktopClient, RecordResult } from "../definitions/types";

interface MiniRow {
  id: number;
  capability: string;
  state: string;
}

interface DraftSample {
  title: string;
  note: string;
  localOnlySecret: string;
}

const props = defineProps<{ client: DesktopClient; record: RecordResult }>();
const task = ref<DesktopTask>();
const taskBusy = ref(false);
const commandBusy = ref(false);
const commandRegistered = ref(false);
const commandIds = ["laboratory.public.hello", "laboratory.public.tasks"];
const stopCommandExecution = props.client.commands.onExecute(({ id }) => {
  if (commandIds.includes(id)) props.record("public.commands.execute", "event", { id });
});

const draftOpen = ref(false);
const draft = ref<DraftSample>({ title: "", note: "", localOnlySecret: "" });
const draftInitial: DraftSample = {
  title: "公共能力草稿",
  note: "取消后重新打开以测试恢复提示。",
  localOnlySecret: "此字段故意不进入持久化草稿",
};
const draftState = useFormDraft<DraftSample, Pick<DraftSample, "title" | "note">>({
  open: draftOpen,
  value: draft,
  identity: computed(() => ({
    app: "desktop-example",
    form: "public-capabilities",
    entity: "sample",
  })),
  schemaVersion: 1,
  select: (value) => ({ title: value.title, note: value.note }),
  validate: (value) => {
    if (!value || typeof value !== "object" || Array.isArray(value)) return;
    const candidate = value as Record<string, unknown>;
    return typeof candidate.title === "string" && typeof candidate.note === "string"
      ? { title: candidate.title, note: candidate.note }
      : undefined;
  },
  fingerprint: (value) => value,
  restore: (value) => (draft.value = { ...draft.value, ...value }),
});

const miniRows: MiniRow[] = [
  { id: 1, capability: "后台任务", state: "可创建并跟踪" },
  { id: 2, capability: "命令面板", state: "模块实例范围" },
  { id: 3, capability: "表单草稿", state: "显式安全字段" },
  { id: 4, capability: "表格视图", state: "自动持久化" },
];
const [MiniGrid, miniGrid] = useVbenVxeGrid<MiniRow>({
  tableTitle: "公共能力迷你表格",
  persistenceKey: "laboratory-public-capabilities",
  gridOptions: {
    columns: [
      { field: "id", title: "序号", width: 90 },
      { field: "capability", title: "能力", minWidth: 160 },
      { field: "state", title: "说明", minWidth: 220 },
    ],
    height: "100%",
    rowConfig: { keyField: "id" },
    pagerConfig: { enabled: true, pageSize: 10, pageSizes: [10, 20] },
    toolbarConfig: { custom: true },
    proxyConfig: {
      ajax: {
        query: async () => ({ page: { total: miniRows.length }, result: miniRows }),
      },
    },
  },
});

onMounted(async () => {
  await nextTick();
  if (miniGrid.isMounted) await miniGrid.query();
});

onBeforeUnmount(() => {
  stopCommandExecution();
  if (commandRegistered.value)
    void props.client.commands.unregister(commandIds).catch(() => undefined);
});

async function createTask(): Promise<void> {
  await withTask(async () => {
    task.value = await props.client.tasks.create({
      title: "实验室公共任务",
      detail: "用于验证 SDK 公共任务生命周期",
      retryable: true,
    });
    props.record("public.tasks.create", "passed", task.value);
  });
}

async function updateTask(): Promise<void> {
  if (!task.value) return;
  await withTask(async () => {
    task.value = await props.client.tasks.update(task.value!.id, {
      detail: "进度已由实验室更新",
      progress: 55,
    });
    props.record("public.tasks.update", "passed", task.value);
  });
}

async function completeTask(): Promise<void> {
  if (!task.value) return;
  await withTask(async () => {
    const bytes = new TextEncoder().encode("MistyBerry desktop task sample\n");
    task.value = await props.client.tasks.complete(task.value!.id, {
      fileName: "desktop-task-sample.txt",
      mediaType: "text/plain",
      bytes,
    });
    props.record("public.tasks.complete", "passed", task.value);
  });
}

async function failTask(): Promise<void> {
  await withTask(async () => {
    const created = await props.client.tasks.create({
      title: "实验室失败任务",
      detail: "用于验证失败和重试标记",
      retryable: true,
    });
    task.value = await props.client.tasks.fail(created.id, "实验室预期失败", true);
    props.record("public.tasks.fail", "passed", task.value);
  });
}

async function openTaskResult(): Promise<void> {
  if (!task.value?.result?.available) return;
  await withTask(async () => {
    await props.client.tasks.open(task.value!.id);
    props.record("public.tasks.open", "passed", { id: task.value!.id });
  });
}

async function withTask(action: () => Promise<void>): Promise<void> {
  if (taskBusy.value) return;
  taskBusy.value = true;
  try {
    await action();
  } catch (error) {
    props.record("public.tasks", "failed", error);
  } finally {
    taskBusy.value = false;
  }
}

async function registerCommands(): Promise<void> {
  if (commandBusy.value) return;
  commandBusy.value = true;
  try {
    await props.client.commands.register([
      { id: commandIds[0]!, title: "实验室：记录问候", keywords: ["laboratory", "hello"] },
      { id: commandIds[1]!, title: "实验室：查看任务", keywords: ["laboratory", "task"] },
    ]);
    commandRegistered.value = true;
    props.record("public.commands.register", "passed", { ids: commandIds });
  } catch (error) {
    props.record("public.commands.register", "failed", error);
  } finally {
    commandBusy.value = false;
  }
}

async function unregisterCommands(): Promise<void> {
  if (commandBusy.value || !commandRegistered.value) return;
  commandBusy.value = true;
  try {
    await props.client.commands.unregister(commandIds);
    commandRegistered.value = false;
    props.record("public.commands.unregister", "passed", { ids: commandIds });
  } catch (error) {
    props.record("public.commands.unregister", "failed", error);
  } finally {
    commandBusy.value = false;
  }
}

async function openCommands(): Promise<void> {
  try {
    await props.client.commands.open("实验室");
    props.record("public.commands.open", "passed", { query: "实验室" });
  } catch (error) {
    props.record("public.commands.open", "failed", error);
  }
}

function openDraft(): void {
  draft.value = { ...draftInitial };
  draftOpen.value = true;
}

async function cancelDraft(): Promise<void> {
  await draftState.flush();
  draftOpen.value = false;
}

async function saveDraft(): Promise<void> {
  props.record("public.draft.save", "passed", {
    title: draft.value.title,
    note: draft.value.note,
    excludedLocalSecret: true,
  });
  await draftState.clearAfterSuccessfulSave();
  draftOpen.value = false;
}
</script>

<template>
  <section class="panel public-capabilities">
    <h2>公共能力契约</h2>
    <p class="muted">验证 SDK 1.0.18 的后台任务、命令、表单草稿与表格视图公共契约。</p>

    <div class="capability-grid">
      <article class="sample-box">
        <h3>后台任务</h3>
        <div class="actions">
          <button
            data-testid="public-task-create"
            type="button"
            :disabled="taskBusy"
            @click="createTask"
          >
            创建
          </button>
          <button type="button" :disabled="taskBusy || !task" @click="updateTask">更新 55%</button>
          <button type="button" :disabled="taskBusy || !task" @click="completeTask">
            完成并生成样例
          </button>
          <button type="button" :disabled="taskBusy" @click="failTask">创建失败样例</button>
          <button
            type="button"
            data-testid="public-task-download"
            :disabled="taskBusy || !task?.result?.available"
            @click="openTaskResult"
          >
            下载样例
          </button>
        </div>
        <code v-if="task">{{ task.id }} · {{ task.status }} · {{ task.progress ?? "—" }}%</code>
      </article>

      <article class="sample-box">
        <h3>命令面板</h3>
        <div class="actions">
          <button
            data-testid="public-command-register"
            type="button"
            :disabled="commandBusy"
            @click="registerCommands"
          >
            注册
          </button>
          <button type="button" :disabled="commandBusy || !commandRegistered" @click="openCommands">
            打开并执行
          </button>
          <button
            type="button"
            :disabled="commandBusy || !commandRegistered"
            @click="unregisterCommands"
          >
            注销本面板命令
          </button>
        </div>
        <p class="muted">只注销 laboratory.public.* 两个本面板命令；执行结果进入右侧记录。</p>
      </article>

      <article class="sample-box">
        <h3>类型化表单草稿</h3>
        <button data-testid="public-draft-open" type="button" @click="openDraft">
          打开草稿样例
        </button>
        <p class="muted">标题与说明可恢复；本地秘密字段明确排除。</p>
      </article>
    </div>

    <div class="public-grid" data-testid="public-views-grid">
      <MiniGrid />
    </div>

    <FormModal
      :open="draftOpen"
      title="公共草稿样例"
      :confirm-disabled="!draft.title.trim()"
      :draft-dirty="draftState.dirty.value"
      :draft-recoverable="draftState.recoverable.value"
      :draft-recovery-at="draftState.recovery.value?.savedAt"
      :draft-error="draftState.error.value"
      @cancel="cancelDraft"
      @confirm="saveDraft"
      @reset="draft = { ...draftInitial }"
      @restore-draft="draftState.restoreRecovery"
      @discard-draft="draftState.discardRecovery"
    >
      <label class="field">
        <span>标题</span>
        <input v-model="draft.title" maxlength="100" required />
      </label>
      <label class="field">
        <span>说明</span>
        <textarea v-model="draft.note" maxlength="500" />
      </label>
      <label class="field">
        <span>本地秘密（不会进入草稿存储）</span>
        <input v-model="draft.localOnlySecret" type="password" autocomplete="off" />
      </label>
    </FormModal>
  </section>
</template>

<style scoped>
.capability-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(280px, 100%), 1fr));
  gap: 12px;
}
.public-grid {
  height: 340px;
  min-height: 0;
  margin-top: 16px;
}
</style>
