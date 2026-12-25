<script setup lang="ts">
import type {
  DesktopDevForgeKind,
  DesktopDevForgeRepository,
  DesktopDevWorkbench,
} from "@harbor/desktop-sdk";

import { computed, ref, onMounted } from "vue";
import ForgeWrite from "./ForgeWrite.vue";
import ForgeRecords from "./ForgeRecords.vue";
import { formatErrorMessage } from "../helpers/validationAndState";
import { forgeKinds } from "../helpers/forge";
const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "forge" | "writeForge">;
  workspaceId: string;
  writable: boolean;
  branch: string;
}>();

const repos = ref<DesktopDevForgeRepository[]>([]);
const target = ref("");
const selected = computed(() => repos.value.find((repo) => repo.id === target.value));
const allow = computed(() => props.writable && !!selected.value?.writable);
const loading = ref(false);
const message = ref("");
const error = ref("");
const kind = ref<DesktopDevForgeKind>("issue");
const records = ref<InstanceType<typeof ForgeRecords>>();
const editing = ref<{ runId?: string }>();
const revision = ref(0);
async function refresh() {
  if (selected.value) {
    await records.value?.refresh();
    return;
  }
  if (loading.value) return;
  loading.value = true;
  error.value = "";
  try {
    repos.value = (await props.api.forge(props.workspaceId, { kind: "targets" })).targets;
  } catch (reason) {
    error.value = formatErrorMessage(reason, "无法获取托管仓库");
  } finally {
    loading.value = false;
  }
}
function published(number: string) {
  message.value = forgeKinds[kind.value] + " #" + number + " 已提交。平台状态更新可能延迟。";
  editing.value = undefined;
  revision.value++;
}
function change() {
  editing.value = undefined;
  message.value = "";
}
onMounted(refresh);
</script>
<template>
  <section v-show="!editing" class="dw-docked-list">
    <div class="forge-bar" data-testid="forge-panel">
      <button class="button" type="button" @click="refresh">刷新</button
      ><select v-model="target" aria-label="托管仓库" :disabled="loading" @change="change">
        <option value="">选择仓库后连接托管平台</option>
        <option v-for="item in repos" :key="item.id" :value="item.id">
          {{ item.provider }} · {{ item.repository }}
        </option>
      </select>
      <select v-model="kind" aria-label="记录类型" @change="change">
        <option v-for="(label, key) in forgeKinds" :key="key" :value="key">{{ label }}</option>
      </select>
      <button v-if="allow && kind !== 'run'" type="button" class="button" @click="editing = {}">
        新建{{ forgeKinds[kind] }}
      </button>
      <span v-if="selected && !allow" class="dw-muted">只读</span>
    </div>
    <p v-if="message" role="status">{{ message }}</p>
    <p v-if="error" role="alert" class="dw-field-error">{{ error }}</p>
    <p v-else-if="loading" role="status">正在读取项目绑定…</p>
    <p v-else-if="!repos.length" class="dw-muted">
      项目未绑定托管仓库，请管理员在 DevAgent 中配置项目、所有者和专用仓库凭据。
    </p>
    <p v-else-if="!selected" class="dw-muted">
      使用项目绑定的服务端凭据读取指定仓库，内容不会自动发送给模型。
    </p>
    <ForgeRecords
      v-if="selected && !editing"
      ref="records"
      :key="target + kind + revision"
      :api="api"
      :kind="kind"
      :target="target"
      :workspace-id="workspaceId"
      :writable="allow"
      @retry="editing = { runId: $event }"
    />
  </section>
  <ForgeWrite
    v-if="selected && allow && editing"
    :workspace-id="workspaceId"
    :api="api"
    :repo="selected"
    :kind="kind"
    :branch="branch"
    :run-id="editing.runId"
    @cancel="editing = undefined"
    @published="published"
  />
</template>
<style scoped>
.forge-bar {
  display: flex;
  gap: 8px;
  align-items: center;
  flex-wrap: wrap;
}
.forge-bar select {
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text-strong);
  height: 32px;
  padding: 0 8px;
  min-width: 0;
}
.forge-bar select:first-child {
  flex: 1 1 240px;
}
</style>
