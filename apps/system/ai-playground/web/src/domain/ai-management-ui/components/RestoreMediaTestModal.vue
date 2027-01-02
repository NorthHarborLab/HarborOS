<script setup lang="ts">
import { isEntityId, type AppFeedbackController } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { nextTick, onMounted, ref, watch } from "vue";
import { t } from "../i18n";

const props = defineProps<{
  feedback: AppFeedbackController;
  open: boolean;
  restore: (taskId: string) => Promise<void>;
}>();

const emit = defineEmits<{ close: [] }>();
const root = ref<HTMLElement>();
const taskId = ref("");
const busy = ref(false);

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    taskId.value = "";
    void nextTick(markSubmitButton);
  },
);

function markSubmitButton(): void {
  root.value
    ?.querySelector<HTMLButtonElement>('button[type="submit"]')
    ?.setAttribute("data-testid", "media-restore-submit");
}

onMounted(markSubmitButton);

function taskIdIssue(value: string): string {
  return isEntityId(value.trim()) ? "" : t("restore.invalidTaskId");
}

async function confirm(): Promise<void> {
  const issue = taskIdIssue(taskId.value);
  if (issue) {
    await props.feedback.tip.warning(issue);
    return;
  }
  busy.value = true;
  try {
    await props.restore(taskId.value.trim());
    await props.feedback.tip.success(t("restore.succeeded"));
    emit("close");
  } catch {
    // Error toast is emitted by restoreMediaTest via feedback.notifyError.
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <div ref="root" class="restore-modal-host">
    <FormModal
      :open="open"
      :busy="busy"
      :maximizable="false"
      :title="t('restore.title')"
      :confirm-text="t('restore.confirmText')"
      :busy-text="t('restore.busyText')"
      @cancel="emit('close')"
      @reset="taskId = ''"
      @confirm="confirm"
    >
      <label class="control-field">
        <span>{{ t("restore.fieldLabel") }}</span>
        <input
          v-model="taskId"
          name="taskId"
          data-testid="media-restore-id"
          autocomplete="off"
          :placeholder="t('restore.placeholder')"
          @keydown.enter.prevent="confirm"
        />
        <small>{{ t("restore.hint") }}</small>
      </label>
    </FormModal>
  </div>
</template>
