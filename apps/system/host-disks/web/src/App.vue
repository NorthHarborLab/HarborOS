<script setup lang="ts">
import {
  AppLoadingOverlay,
  EmptyState,
  useAppLoading,
  useMistyBerryDesktop,
} from "@mistyberry/desktop-sdk";
import { onBeforeUnmount, onMounted, ref } from "vue";
import DiskWorkspace from "./components/DiskWorkspace.vue";
import { message } from "./rules";
import { t } from "./text";

const { client, feedback, readyPromise } = useMistyBerryDesktop();
const bootLoading = useAppLoading({ delayMs: 100 });
const access = ref(false);
const checked = ref(false);
const status = ref("");
let stop: (() => void) | undefined;
let epoch = 0;

async function check(notifyOnFailure = false) {
  const token = ++epoch;
  try {
    const allowed = await client.permissions.can("host.disk", "read");
    if (token === epoch) {
      access.value = allowed;
      checked.value = true;
      status.value = allowed ? "" : t("当前账号没有磁盘查看权限");
    }
  } catch (e) {
    if (token === epoch) {
      access.value = false;
      checked.value = true;
      status.value = message(e);
      if (notifyOnFailure) void feedback.notifyError(e, status.value);
    }
  }
}

onMounted(async () => {
  const release = bootLoading.start(t("正在连接工作台…"));
  try {
    await readyPromise;
    stop = client.permissions.subscribe(() => {
      void check(false);
    });
    await check(true);
  } catch (e) {
    checked.value = true;
    status.value = message(e);
    void feedback.notifyError(e, status.value);
  } finally {
    release();
  }
});

onBeforeUnmount(() => {
  epoch++;
  stop?.();
});
</script>

<template>
  <div class="app-root">
    <DiskWorkspace v-if="access" :client="client" />
    <div v-else-if="checked" class="denied-stage">
      <EmptyState icon="lucide:hard-drive" :title="status || t('当前账号没有磁盘查看权限')" />
    </div>
    <AppLoadingOverlay
      v-if="!access"
      :visible="bootLoading.visible.value"
      :text="t('正在连接工作台…')"
    />
  </div>
</template>
