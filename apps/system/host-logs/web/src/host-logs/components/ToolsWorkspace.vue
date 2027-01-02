<script setup lang="ts">
import {
  AppLoadingState,
  EmptyState,
  type AppFeedbackController,
  type DesktopHostToolchainSnapshot,
} from "@mistyberry/desktop-sdk";
import { CircleCheck, Cpu, Layers, Monitor } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, shallowRef, watch } from "vue";
import type { LogsApi } from "../api";
import type { InstallTarget } from "../definitions/types";
import { t } from "../i18n";
import { copyPath, registrySummary, toolGroups } from "../tools";
import RegistryGrid from "./RegistryGrid.vue";

const props = defineProps<{
  api: LogsApi;
  feedback: AppFeedbackController;
}>();
const emit = defineEmits<{
  stateChange: [state: { loading: boolean; capturedAt: string }];
}>();

const snapshot = shallowRef<DesktopHostToolchainSnapshot>();
const loading = ref(false);

const groups = computed(() => toolGroups(snapshot.value?.toolchains ?? []));
const registries = computed(() => snapshot.value?.registries.map(registrySummary) ?? []);
const metrics = computed(() => {
  const data = snapshot.value;
  if (!data) return [];
  return [
    { icon: Monitor, title: t("metricOs"), value: data.osDescription },
    { icon: Layers, title: t("metricKernel"), value: data.kernelVersion },
    { icon: Cpu, title: t("metricArch"), value: data.architecture },
    {
      icon: CircleCheck,
      title: t("metricReadyTools"),
      value: `${data.installedCount} / ${data.totalProbed}`,
    },
  ];
});

watch(
  () => ({
    loading: loading.value,
    capturedAt: snapshot.value?.capturedAt ?? "",
  }),
  (state) => emit("stateChange", state),
  { immediate: true },
);

let disposed = false;
onBeforeUnmount(() => {
  disposed = true;
});

async function refresh() {
  loading.value = true;
  try {
    const next = await props.api.logs.toolchains();
    if (!disposed) snapshot.value = next;
  } catch (cause) {
    if (!disposed) {
      snapshot.value = undefined;
      await props.feedback.notifyError(cause, t("toolchainInspectFailed"));
    }
  } finally {
    if (!disposed) loading.value = false;
  }
}

async function copy(path: string) {
  try {
    await copyPath(path);
    await props.feedback.tip.success(t("copiedExecutablePath"));
  } catch {
    await props.feedback.tip.error(t("clipboardUnavailable"));
  }
}

async function open(target: InstallTarget) {
  try {
    await props.api.open(target);
  } catch (cause) {
    await props.feedback.notifyError(cause, t("openAppFailed"));
  }
}

onMounted(() => {
  void refresh();
});

defineExpose({
  refresh,
});
</script>

<template>
  <section class="tools" :aria-label="t('toolsAriaLabel')" :aria-busy="loading">
    <AppLoadingState v-if="loading && !snapshot" :text="t('probingEnv')" />
    <div v-else-if="!snapshot" class="empty">
      <EmptyState icon="lucide:blocks" :title="t('toolchainEmptyTitle')" />
    </div>
    <template v-else>
      <div class="metrics">
        <article v-for="metric in metrics" :key="metric.title">
          <span><component :is="metric.icon" :size="16" />{{ metric.title }}</span>
          <strong>{{ metric.value }}</strong>
        </article>
      </div>
      <section v-for="[category, tools] in groups" :key="category">
        <h2>
          {{ category }} <small>{{ tools.length }}</small>
        </h2>
        <div class="tool-cards">
          <article v-for="tool in tools" :key="tool.id">
            <header>
              <strong>{{ tool.name }}</strong>
              <span v-if="tool.installed" class="badge success">{{ t("installedBadge") }}</span>
              <span v-else class="badge warning">{{ t("missingBadge") }}</span>
            </header>
            <template v-if="tool.installed">
              <code>{{ tool.version || t("unknownVersion") }}</code>
              <code>{{ tool.executablePath || t("noExecutablePath") }}</code>
            </template>
            <p v-if="tool.hint">{{ tool.hint }}</p>
            <div class="table-row-actions">
              <button
                v-if="tool.installed && tool.executablePath"
                type="button"
                class="table-row-action"
                @click="copy(tool.executablePath)"
              >
                {{ t("copyPathBtn") }}
              </button>
              <template v-if="!tool.installed">
                <button type="button" class="table-row-action" @click="open('host-packages')">
                  {{ t("openPackagesBtn") }}
                </button>
                <button type="button" class="table-row-action" @click="open('host-terminal')">
                  {{ t("openTerminalBtn") }}
                </button>
              </template>
            </div>
          </article>
        </div>
      </section>
      <h2>
        {{ t("registriesHeading") }} <small>{{ t("registriesSub") }}</small>
      </h2>
      <RegistryGrid :registries="registries" />
    </template>
  </section>
</template>
