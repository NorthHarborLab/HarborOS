<script setup lang="ts">
import { isEntityId } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { nextTick, onMounted, ref, watch } from "vue";
import { errorMessage } from "../api";

const props = defineProps<{
  open: boolean;
  restore: (taskId: string) => Promise<void>;
}>();

const emit = defineEmits<{ close: [] }>();
const root = ref<HTMLElement>();
const taskId = ref("");
const busy = ref(false);
const feedback = ref("");

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    taskId.value = "";
    feedback.value = "";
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
  return isEntityId(value.trim()) ? "" : "请输入有效的媒体任务 ID";
}

async function confirm(): Promise<void> {
  const issue = taskIdIssue(taskId.value);
  if (issue) {
    feedback.value = issue;
    return;
  }
  busy.value = true;
  feedback.value = "";
  try {
    await props.restore(taskId.value.trim());
    emit("close");
  } catch (reason) {
    feedback.value = errorMessage(reason);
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
      title="恢复已有媒体任务"
      confirm-text="加载任务"
      @cancel="emit('close')"
      @reset="
        taskId = '';
        feedback = '';
      "
      @confirm="confirm"
    >
      <div v-if="feedback" class="restore-feedback" role="alert">{{ feedback }}</div>
      <label class="control-field">
        <span>媒体任务 ID</span>
        <input
          v-model="taskId"
          name="taskId"
          data-testid="media-restore-id"
          autocomplete="off"
          placeholder="请输入任务 ID（Snowflake ID）"
          @keydown.enter.prevent="confirm"
        />
        <small>只能加载当前账号有权查看的图片、视频或 3D 测试任务</small>
      </label>
    </FormModal>
  </div>
</template>
