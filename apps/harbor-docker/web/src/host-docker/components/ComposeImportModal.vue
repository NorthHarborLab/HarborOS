<script setup lang="ts">
import { t } from "../i18n";
import { feedback } from "../desktop";
import type { DesktopHostDockerStackSummary } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { ref } from "vue";
import type { HostDockerModuleApi } from "../api";
import { previewCompose, readComposeFile } from "../composeImport";
import { errorMessage, isUserCancelledError } from "../helpers";

const props = defineProps<{ stack: DesktopHostDockerStackSummary; api: HostDockerModuleApi }>();
const emit = defineEmits<{ cancel: []; imported: [name: string] }>();
const active = ref<"compose" | "env">("compose");
const content = ref({ compose: "", env: "" });
const preview = ref<ReturnType<typeof previewCompose>>();
const fileInput = ref<HTMLInputElement>();
const filenames = ref({ compose: "", env: "" });
const reading = ref(false);
const saving = ref(false);
const confirmed = ref(false);

function edit() {
  preview.value = undefined;
  confirmed.value = false;
}

function reset() {
  edit();
  active.value = "compose";
  content.value = { compose: "", env: "" };
  filenames.value = { compose: "", env: "" };
}

async function chooseFile(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  if (!file) return;
  input.value = "";
  const kind = active.value;
  reading.value = true;
  try {
    content.value[kind] = await readComposeFile(file, kind);
    filenames.value[kind] = file.name;
  } catch (e) {
    await feedback.tip.error(
      errorMessage(e, t("读取文件失败，请重新选择。")) + t(" 编辑区内容未变。"),
    );
  } finally {
    reading.value = false;
  }
}

async function submit() {
  if (saving.value || reading.value) return;
  try {
    if (!preview.value) {
      preview.value = previewCompose(content.value.compose, content.value.env);
      active.value = "compose";
      if (preview.value.declared && preview.value.declared !== props.stack.name) {
        await feedback.tip.warning(
          `${t("文件声明的项目名为")} ${preview.value.declared}${t("，部署将使用")} ${props.stack.name}${t("。请确认文件归属。")}`,
        );
      }
      return;
    }
    if (!confirmed.value) return;
    saving.value = true;
    await props.api.importStack(props.stack, preview.value.input);
    emit("imported", props.stack.name);
  } catch (e) {
    if (!isUserCancelledError(e)) {
      await feedback.notifyError(e, t("导入未完成，请刷新并核对项目状态。"));
    }
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <FormModal
    open
    :title="t('导入纳管 · {0}', stack.name)"
    class="hd-large-modal"
    :busy="saving || reading"
    :busy-text="reading ? t('正在读取…') : t('正在保存…')"
    :show-reset="!preview"
    :confirm-disabled="preview ? !confirmed : !content.compose.trim()"
    :confirm-text="preview ? t('确认纳管') : t('预览导入')"
    @reset="reset"
    @confirm="submit"
    @cancel="emit('cancel')"
  >
    <div class="hd-import">
      <div class="hd-import-target">
        <span>
          {{ t("保存到") }} <code class="hd-inline-code">{{ stack.directory }}/compose.yaml</code>
        </span>
        <span v-if="preview">
          {{ preview.count }} {{ t("个服务 ·") }}
          {{ preview.input.envContent ? t("同时保存 .env") : t("不写入 .env") }}
        </span>
      </div>
      <p class="hd-field-hint" style="margin: 0">
        <template v-if="preview?.declared && preview.declared !== stack.name">
          {{ t("文件声明的项目名为") }} {{ preview.declared }}{{ t("，部署将使用") }} {{ stack.name
          }}{{ t("。请确认文件归属。") }}
        </template>
        {{
          t(
            "仅保存副本，不会部署或重启容器。相对路径将从新目录解析，请核对挂载、构建目录和引用文件。具有查看权限的用户可读取已保存的内容。",
          )
        }}
      </p>
      <div class="hd-editor-toolbar">
        <button
          v-for="kind in ['compose', 'env'] as const"
          :key="kind"
          type="button"
          class="hd-pill"
          :class="{ active: active === kind }"
          :aria-pressed="active === kind"
          :disabled="reading || saving"
          @click="active = kind"
        >
          {{ kind === "compose" ? t("Compose 文件") : t(".env（可选）") }}
        </button>
        <template v-if="!preview">
          <button type="button" class="button" :disabled="reading" @click="fileInput?.click()">
            {{ active === "compose" ? t("选择 Compose 文件") : t("选择 .env 文件") }}
          </button>
          <input
            ref="fileInput"
            hidden
            type="file"
            :accept="active === 'compose' ? '.yaml,.yml' : undefined"
            :disabled="reading"
            @change="chooseFile"
          />
        </template>
        <button v-else type="button" class="button" :disabled="saving" @click="edit">
          {{ t("返回修改") }}
        </button>
        <span v-if="filenames[active]" class="hd-truncate hd-muted">{{ filenames[active] }}</span>
      </div>
      <textarea
        v-model="content[active]"
        class="hd-code-textarea"
        :readonly="Boolean(preview) || reading || saving"
        spellcheck="false"
        autocomplete="off"
        :aria-label="active === 'compose' ? t('Compose 编排内容') : t('.env 内容')"
        :placeholder="
          active === 'compose'
            ? t('选择本地 YAML 文件，或粘贴原 Compose 内容…')
            : t('如有需要，可单独选择或粘贴 .env 内容。')
        "
        @input="filenames[active] = ''"
      />
      <label v-if="preview" class="square-switch-row">
        <input v-model="confirmed" type="checkbox" class="square-switch-input" :disabled="saving" />
        <strong>{{ t("我已核对文件和保存目录，确认仅纳管项目") }} {{ stack.name }}</strong>
      </label>
    </div>
  </FormModal>
</template>

<style scoped>
.hd-import {
  display: flex;
  flex-direction: column;
  flex: 1;
  gap: 12px;
  font-size: 13px;
  line-height: 20px;
}
.hd-import-target {
  display: flex;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;
  overflow-wrap: anywhere;
}
code {
  font-family: var(--font-mono);
}
.hd-import .hd-code-textarea {
  min-height: 136px;
}
</style>
