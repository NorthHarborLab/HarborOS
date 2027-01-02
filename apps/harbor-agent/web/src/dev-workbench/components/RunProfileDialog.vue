<script setup lang="ts">
import { onMounted, ref, watch } from "vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { agentFeedback } from "../agentFeedback";
import {
  emptyProfiles,
  launchLine,
  purposes,
  readProfiles,
  saveProfiles,
  type Purpose,
  type RunStorage,
  type Launch,
} from "../helpers/runProfiles";
import type { TerminalTarget } from "../helpers/workspaceTerminal";

const props = defineProps<{ target: TerminalTarget; storage: RunStorage }>();
const emit = defineEmits<{ close: []; preview: [value: Launch] }>();
const purpose = ref<Purpose>("start");
const profiles = ref(emptyProfiles());
const env = ref({ prepare: "", start: "", test: "" });
let initial = emptyProfiles();
let revision: number | null = null;
const busy = ref(false);
const ready = ref(false);
const error = ref("");
watch(error, (val) => {
  if (val) void agentFeedback.tip.error(val);
});

function reset() {
  if (busy.value || !ready.value) return;
  purpose.value = "start";
  profiles.value = structuredClone(initial);
  env.value = { prepare: "", start: "", test: "" };
  error.value = "";
}
onMounted(async () => {
  try {
    const saved = await readProfiles(props.storage, props.target);
    initial = saved.profiles;
    revision = saved.revision;
    ready.value = true;
    reset();
  } catch (reason) {
    error.value = reason instanceof Error ? reason.message : "无法加载运行配置";
  }
});
function preview() {
  if (busy.value || !ready.value) return;
  try {
    const line = launchLine(
      props.target.root,
      profiles.value[purpose.value],
      env.value[purpose.value],
    );
    emit("preview", {
      purpose: purpose.value,
      line,
      port: Number(profiles.value[purpose.value].port) || undefined,
    });
  } catch (reason) {
    error.value = reason instanceof Error ? reason.message : "请核对配置";
  }
}
async function save() {
  if (busy.value || !ready.value) return;
  busy.value = true;
  try {
    await saveProfiles(props.storage, props.target, profiles.value, revision);
    emit("close");
  } catch (reason) {
    error.value = reason instanceof Error ? reason.message : "未能保存运行配置";
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <FormModal
    open
    title="工作区运行配置"
    :busy="busy"
    :confirm-disabled="!ready"
    confirm-text="保存全部配置"
    @confirm="save"
    @reset="reset"
    @cancel="emit('close')"
  >
    <div class="dw-single-form-stack dw-run-form" data-testid="run-form">
      <strong class="dw-mono">{{ target.root }}</strong>
      <p class="dw-modal-lead">
        按工作区保存三组命令和端口，清空对应两项后保存即可移除。配置会写入桌面存储，命令可能保留在终端历史中。不要填写秘密。
      </p>
      <template v-if="ready">
        <label class="dw-field"
          ><span class="dw-field-label">用途</span>
          <select v-model="purpose" :disabled="busy" @change="error = ''">
            <option v-for="(name, id) in purposes" :key="id" :value="id">{{ name }}</option>
          </select>
        </label>
        <label class="dw-field"
          ><span class="dw-field-label">单行命令 · /bin/sh</span>
          <input
            class="dw-mono"
            v-model="profiles[purpose].command"
            :disabled="busy"
            maxlength="1000"
            autocomplete="off"
            spellcheck="false"
            :placeholder="
              purpose === 'start'
                ? '例如 corepack pnpm dev'
                : purpose === 'test'
                  ? '例如 dotnet test'
                  : '例如 corepack pnpm install --frozen-lockfile'
            "
          />
        </label>
        <label class="dw-field"
          ><span class="dw-field-label">端口 · 仅设置 PORT 环境变量</span>
          <input
            v-model="profiles[purpose].port"
            :disabled="busy"
            maxlength="5"
            inputmode="numeric"
            placeholder="可选，应用需自行读取 PORT"
          />
        </label>
        <label class="dw-field"
          ><span class="dw-field-label">本次环境变量 · 每行一个，关闭后清空</span>
          <textarea
            v-model="env[purpose]"
            class="dw-textarea dw-mono"
            :disabled="busy"
            maxlength="1500"
            rows="3"
            spellcheck="false"
            placeholder="NODE_ENV=development"
          />
        </label>
        <p class="dw-modal-lead">
          预览会打开新的本机终端，需再次确认才会执行当前命令。预览不保存表单修改。
        </p>
      </template>
      <p v-else-if="!error" role="status">正在读取配置…</p>
    </div>
    <template #footer-actions>
      <button
        type="button"
        class="button"
        data-testid="preview-run"
        :disabled="busy || !ready"
        @click="preview"
      >
        预览运行
      </button>
    </template>
  </FormModal>
</template>
<style scoped>
.dw-run-form strong {
  overflow-wrap: anywhere;
  font-size: 13px;
}
.dw-run-form textarea {
  resize: vertical;
}
</style>
