<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from "vue";
import { Images } from "lucide-vue-next";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { agentClient, openPhotoResults } from "../../agentBackendClient";
import { tAgent } from "../agentLocale";
import { preventComposingSubmit } from "../helpers/keyboard";

const title = computed(() => tAgent("搜索相册", "Search Photos"));
const open = ref(false);
const busy = ref(false);
const failed = ref(false);
const query = ref("");
const lifetime = new AbortController();
onBeforeUnmount(() => lifetime.abort());

function close() {
  open.value = false;
  query.value = "";
  failed.value = false;
}

async function submit() {
  if (busy.value || !query.value.trim()) return;
  busy.value = true;
  failed.value = false;
  try {
    await openPhotoResults(agentClient, query.value, lifetime.signal);
    close();
  } catch {
    failed.value = true;
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <button
    type="button"
    class="button dw-toolbar-btn"
    :title="title"
    :aria-label="title"
    data-testid="intent-search-photos"
    @click="open = true"
  >
    <Images :size="14" /><span>{{ title }}</span>
  </button>
  <FormModal
    class="dw-compact-modal"
    :open="open"
    :title="title"
    :busy="busy"
    :show-reset="false"
    :maximizable="false"
    :confirm-disabled="!query.trim()"
    :confirm-text="tAgent('在相册中打开', 'Open in Photos')"
    @confirm="submit"
    @cancel="close"
  >
    <div class="dw-single-form-stack">
      <label class="dw-field">
        <span class="dw-field-label">{{ tAgent("搜索词", "Search terms") }}</span>
        <input
          v-model="query"
          type="search"
          maxlength="120"
          autocomplete="off"
          :spellcheck="false"
          :disabled="busy"
          :placeholder="tAgent('文件名、人物、标签或地点', 'File name, person, tag or place')"
          @keydown="preventComposingSubmit"
          @input="failed = false"
        />
      </label>
      <p class="dw-modal-lead">
        {{
          tAgent(
            "仅检索当前账号的相册。搜索词和结果不会写入会话或发送给模型。",
            "Searches only your Photos library. The query and results stay out of chats and model requests.",
          )
        }}
      </p>
      <p v-if="failed" class="dw-field-error" role="alert">
        {{
          tAgent(
            "无法打开结果。请检查相册是否已启用，以及当前账号和 Harbor Agent 的检索权限。",
            "Could not open results. Check that Photos is enabled and both your account and Harbor Agent have access.",
          )
        }}
      </p>
    </div>
  </FormModal>
</template>
