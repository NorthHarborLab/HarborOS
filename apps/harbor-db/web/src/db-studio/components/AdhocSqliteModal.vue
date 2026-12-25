<script setup lang="ts">
import { t } from "../locale";
import { watch } from "vue";
import type { DbStudioApi } from "../api";
import { extractErrorMessage } from "../helpers/writeConfirmation";

const props = defineProps<{ api: DbStudioApi; open: boolean }>();
const emit = defineEmits<{
  cancel: [];
  submit: [grantToken: string, name: string];
  error: [message: string];
}>();

watch(
  () => props.open,
  async (open) => {
    if (!open) return;
    try {
      const file = await props.api.pickSqlite();
      if (file?.grantToken) emit("submit", file.grantToken, file.name);
      else emit("cancel");
    } catch (error) {
      emit("error", extractErrorMessage(error, t("无法访问系统文件选择器")));
      emit("cancel");
    }
  },
);
</script>

<template>
  <span hidden />
</template>
