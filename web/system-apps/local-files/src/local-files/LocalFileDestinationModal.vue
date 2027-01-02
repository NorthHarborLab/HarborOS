<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { ref, watch } from "vue";
import {
  expandHomeAlias,
  isWithinHome,
  OUTSIDE_HOME_SUDO_NOTICE,
  resolveDefaultScopedPath,
} from "./homeScope";

const props = defineProps<{
  open: boolean;
  mode: "copy" | "move";
  sourceCount: number;
  initialDestination: string;
  homePath: string;
  sudoMode: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [payload: { destination: string; conflictPolicy: "rename" | "overwrite" | "fail" }];
}>();

const destination = ref("");
const destinationError = ref("");
const conflictPolicy = ref<"rename" | "overwrite" | "fail">("rename");

watch(
  () => [props.open, props.initialDestination, props.homePath, props.sudoMode] as const,
  ([open, dest, home, sudo]) => {
    if (!open) return;
    destination.value = resolveDefaultScopedPath(dest, home, sudo);
    destinationError.value = "";
    conflictPolicy.value = "rename";
  },
  { immediate: true },
);

function submit(): void {
  const expanded = expandHomeAlias(destination.value, props.homePath);
  if (!expanded) return;
  if (!props.sudoMode && props.homePath && !isWithinHome(expanded, props.homePath)) {
    destinationError.value = OUTSIDE_HOME_SUDO_NOTICE;
    return;
  }
  destinationError.value = "";
  emit("confirm", {
    destination: expanded,
    conflictPolicy: conflictPolicy.value,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="mode === 'copy' ? `复制 ${sourceCount} 项到…` : `移动 ${sourceCount} 项到…`"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    :confirm-text="mode === 'copy' ? '开始复制' : '开始移动'"
    cancel-text="取消"
    @cancel="emit('cancel')"
    @confirm="submit"
  >
    <div class="lf-form-stack">
      <label class="lf-field">
        <span>目标文件夹绝对路径</span>
        <input
          v-model="destination"
          class="lf-mono"
          type="text"
          :placeholder="sudoMode ? '/opt/target' : `${homePath || '/home/user'}/target`"
          required
          @input="destinationError = ''"
        />
        <small v-if="destinationError" class="lf-field-error">{{ destinationError }}</small>
      </label>
      <label class="lf-field">
        <span>遇到同名文件或文件夹时</span>
        <select v-model="conflictPolicy">
          <option value="rename">自动重命名（生成副本）</option>
          <option value="overwrite">覆盖目标</option>
          <option value="fail">跳过并报错</option>
        </select>
      </label>
    </div>
  </FormModal>
</template>
