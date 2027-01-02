<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref } from "vue";
import type { LabAction } from "../definitions/types";
const props = defineProps<{
  title: string;
  description: string;
  actions: LabAction[];
  busy: boolean;
  run: (action: LabAction, values?: Record<string, string>) => Promise<boolean>;
}>();
const selected = ref<LabAction>();
const draft = ref<Record<string, string>>({});
const snapshot = ref<Record<string, string>>({});
const error = ref("");
const valid = computed(
  () => !selected.value?.fields?.some((field) => field.required && !draft.value[field.key]?.trim()),
);
function choose(action: LabAction) {
  if (action.fields || action.confirmation) {
    selected.value = action;
    snapshot.value = Object.fromEntries(
      action.fields?.map((field) => [field.key, field.initial]) ?? [],
    );
    reset();
  } else void props.run(action);
}
function reset() {
  draft.value = { ...snapshot.value };
  error.value = "";
}
async function submit() {
  if (!selected.value || !valid.value) return;
  error.value = "";
  if (await props.run(selected.value, draft.value)) selected.value = undefined;
  else error.value = "操作失败，详情见运行记录；可修改输入后重试。";
}
</script>
<template>
  <section class="panel">
    <h2>{{ title }}</h2>
    <p class="muted">{{ description }}</p>
    <div class="action-grid">
      <article v-for="action in actions" :key="action.id" class="action-card">
        <h3>{{ action.label }}</h3>
        <p>{{ action.description }}</p>
        <code>{{ action.apis.join(" · ") }}</code>
        <button
          class="primary"
          type="button"
          :data-testid="action.id"
          :disabled="busy"
          @click="choose(action)"
        >
          {{ action.label }}
        </button>
      </article>
    </div>
    <slot />
    <FormModal
      :open="Boolean(selected)"
      :title="selected?.label ?? ''"
      :busy="busy"
      :confirm-disabled="!valid"
      confirm-text="执行"
      :show-reset="Boolean(selected?.fields?.length)"
      @cancel="selected = undefined"
      @reset="reset"
      @confirm="submit"
    >
      <p v-if="selected?.confirmation" class="notice">{{ selected.confirmation }}</p>
      <p class="muted">{{ selected?.description }}</p>
      <label v-for="field in selected?.fields" :key="field.key" class="field">
        <span>{{ field.label }}</span>
        <textarea
          v-if="field.multiline"
          v-model="draft[field.key]"
          :required="field.required"
          rows="5"
          spellcheck="false"
        />
        <input v-else v-model="draft[field.key]" :required="field.required" />
      </label>
      <p v-if="error" class="error" role="alert">{{ error }}</p>
    </FormModal>
  </section>
</template>
