<script setup lang="ts">
import { AppIcon, FormModal, useAppFeedback, type createDesktopClient } from "@mistyberry/desktop-sdk";
import { onBeforeUnmount, ref } from "vue";
import { t } from "../i18n";

const props = defineProps<{
  client: ReturnType<typeof createDesktopClient>;
  request: string;
  sessionId: string;
  multiple: boolean;
}>();
const emit = defineEmits<{ completed: [] }>();
const feedback = useAppFeedback(props.client);
const device = ref<HTMLInputElement>();
const busy = ref(false);
const base =
  "/sessions/" +
  encodeURIComponent(props.sessionId) +
  "/picker/" +
  encodeURIComponent(props.request);
let live = true;
onBeforeUnmount(() => {
  live = false;
});

interface Staged {
  sandboxPath: string;
}
async function finish(keys: string[]) {
  if (!live) return;
  await props.client.appBackend.postJson(base + "/finish", { keys });
  emit("completed");
}

async function choose(origin: "mistyberry" | "device" | "cancel") {
  if (busy.value || !live) return;
  busy.value = true;
  try {
    if (origin === "cancel") {
      await finish([]);
      return;
    }
    const selected: (File | { grantToken?: string | null })[] = [];
    if (origin === "mistyberry") {
      const options = { title: t("chooseUpload") };
      if (props.multiple) selected.push(...(await props.client.dialogs.openFiles(options)));
      else {
        const file = await props.client.dialogs.openFile(options);
        if (file) selected.push(file);
      }
    } else {
      selected.push(...Array.from(device.value?.files ?? []));
      if (device.value) device.value.value = "";
    }
    if (!live || !selected.length) return;
    if (
      selected.length > 16 ||
      selected.some((f) => f instanceof File && f.size > 128 * 1024 * 1024)
    ) {
      await feedback.tip.warning(t("selectionLimit"));
      return;
    }
    const keys: string[] = [];
    for (const file of selected) {
      if (!live) return;
      let result: Staged;
      if (file instanceof File) {
        const chunk = 8 * 1024 * 1024;
        let offset = 0;
        let key = "";
        do {
          if (!live) return;
          const raw = await props.client.appBackend.requestBytes(base + "/device", {
            method: "POST",
            query: {
              name: file.name,
              total: String(file.size),
              offset: String(offset),
              ...(key ? { key } : {}),
            },
            body: file.slice(offset, offset + chunk),
            headers: { "Content-Type": "application/octet-stream" },
            timeoutMs: 120000,
          });
          result = JSON.parse(new TextDecoder().decode(raw)) as Staged;
          key = result.sandboxPath;
          offset += chunk;
        } while (offset < file.size);
      } else {
        if (!file.grantToken) throw new Error("file_grant_required");
        result = await props.client.appBackend.postJson<Staged>(
          base + "/grant",
          { fileGrantToken: file.grantToken },
          { timeoutMs: 120000 },
        );
      }
      keys.push(result.sandboxPath);
    }
    await finish(keys);
  } catch (error) {
    if (live) await feedback.notifyError(error, t("uploadFailedTip"));
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <FormModal
    :open="true"
    :busy="busy"
    :title="t('chooseUpload')"
    :busy-text="t('workingBusy')"
    :confirm-text="t('fromMistyBerry')"
    :show-reset="false"
    :maximizable="false"
    initial-focus="cancel"
    @cancel="choose('cancel')"
    @confirm="choose('mistyberry')"
  >
    <p class="field-hint">{{ t(multiple ? "uploadMany" : "uploadOne") }}</p>
    <input
      ref="device"
      type="file"
      hidden
      :multiple="multiple"
      :aria-label="t('fromDevice')"
      @change="choose('device')"
    />
    <template #footer-actions>
      <button type="button" class="button secondary" :disabled="busy" @click="device?.click()">
        <AppIcon name="lucide:monitor" :size="16" />{{ t("fromDevice") }}
      </button>
    </template>
  </FormModal>
</template>
