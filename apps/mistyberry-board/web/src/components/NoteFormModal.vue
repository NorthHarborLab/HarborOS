<script setup lang="ts">
import { AppIcon, FormModal } from "@mistyberry/desktop-sdk";
import { reactive, watch } from "vue";
import { getSectionColorLabel, t } from "../i18n";
import type { SectionColor, StickyNote, UpdateNoteInput } from "../types";

const props = defineProps<{
  open: boolean;
  busy?: boolean;
  note: StickyNote | null;
}>();

const emit = defineEmits<{
  cancel: [];
  save: [noteId: string, input: UpdateNoteInput];
  delete: [note: StickyNote];
}>();

const COLOR_OPTIONS: readonly SectionColor[] = [
  "warning",
  "info",
  "accent",
  "success",
  "neutral",
  "danger",
];

const draft = reactive<{
  text: string;
  color: SectionColor;
}>({
  text: "",
  color: "warning",
});

function populate() {
  if (props.note) {
    draft.text = props.note.text;
    draft.color = props.note.color;
  }
}

watch(
  () => [props.open, props.note] as const,
  ([open]) => {
    if (open) populate();
  },
  { immediate: true },
);

function handleSubmit() {
  if (!props.note) return;
  emit("save", props.note.noteId, {
    expectedRevision: props.note.revision,
    text: draft.text.trim(),
    color: draft.color,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="t('noteModalTitle')"
    :busy="busy"
    :busy-text="t('workingBusy')"
    :confirm-text="t('saveAction')"
    :maximizable="false"
    @cancel="emit('cancel')"
    @reset="populate"
    @confirm="handleSubmit"
  >
    <div class="board-form-grid">
      <label class="field board-form-span-all">
        <span class="field-label">{{ t("fieldNoteText") }}</span>
        <textarea
          v-model="draft.text"
          rows="4"
          maxlength="2000"
          data-modal-title-field
          :placeholder="t('notePlaceholder')"
        />
      </label>

      <label class="field board-form-span-all">
        <span class="field-label">{{ t("fieldNoteColor") }}</span>
        <select v-model="draft.color">
          <option v-for="c in COLOR_OPTIONS" :key="c" :value="c">
            {{ getSectionColorLabel(c) }}
          </option>
        </select>
      </label>
    </div>

    <template v-if="note" #footer-actions>
      <button
        type="button"
        class="button danger-soft"
        :disabled="busy"
        @click="emit('delete', note)"
      >
        <AppIcon name="lucide:trash-2" :size="14" />
        <span>{{ t("deleteAction") }}</span>
      </button>
    </template>
  </FormModal>
</template>
